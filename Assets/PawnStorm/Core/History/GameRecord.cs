using System;
using System.Collections.Generic;
using System.Linq;

namespace PawnStorm.Core
{
    /// <summary>One <see cref="Match.Play"/> call: a move or one capture attempt.</summary>
    public sealed class PlyRecord
    {
        public TurnResult Turn;
        /// <summary>SAN with check suffix, without duel mark.</summary>
        public string San;
        /// <summary>Attack chance the players saw (the mini-game's effective chance).</summary>
        public float Chance;
        /// <summary>Defender promotion the owner chose (input to replay).</summary>
        public PieceType DefenderPromotionChoice;
        public string FenAfter;

        public string DuelMark => Core.San.DuelMark(Turn, Chance);
        /// <summary>"Nxe5 ✗43% ⇄f3".</summary>
        public string Notation => DuelMark.Length > 0 ? San + " " + DuelMark : San;
    }

    /// <summary>One half-move. Usually one attempt; several when failed captures under MustMoveAgain gave another go.</summary>
    public sealed class TurnRecord
    {
        public Side Side;
        public int MoveNumber;
        public readonly List<PlyRecord> Attempts = new List<PlyRecord>();
        /// <summary>Clocks when this turn began; restored when the turn is taken back.</summary>
        public ClockSnapshot? ClockBefore;
        /// <summary>Position after the last attempt (for read-only history browsing).</summary>
        public Position After;

        public bool Completed => Attempts.Count > 0 && Attempts[Attempts.Count - 1].Turn.TurnPassed;
        public bool HadDuel => Attempts.Any(a => a.Turn.HadDuel);
        /// <summary>"Nxe5 ✗43% ↩, Kf1".</summary>
        public string Notation => string.Join(", ", Attempts.Select(a => a.Notation));
    }

    /// <summary>
    /// A game with its full history: plays moves through a <see cref="Match"/>, records SAN, duel results and clocks,
    /// supports takeback (by replaying from the start) and history browsing.
    /// </summary>
    public sealed class GameRecord
    {
        readonly Position _start;
        readonly List<TurnRecord> _turns = new List<TurnRecord>();

        public RuleSet Rules { get; }
        public Match Match { get; private set; }
        public DuelLedger Ledger { get; } = new DuelLedger();
        public IReadOnlyList<TurnRecord> Turns => _turns;
        public Position StartPosition => _start.Clone();

        public GameRecord(RuleSet rules, Position start = null)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            _start = start != null ? start.Clone() : Position.Start();
            Match = new Match(Rules, _start);
        }

        public PlyRecord Play(Move m, DuelVerdict verdict = DuelVerdict.Success, PieceType defenderPromotion = PieceType.Queen,
                              float? effectiveChance = null, ClockSnapshot? clockBefore = null)
        {
            Position before = Match.Position.Clone();
            string core = San.Core(before, m, Match.LegalMoves);

            TurnResult t = Match.Play(m, verdict, defenderPromotion);

            var ply = new PlyRecord
            {
                Turn = t,
                San = core + San.CheckSuffix(Match.Position, t.MoverSide, t.StatusAfter),
                Chance = effectiveChance ?? (t.Duel?.Chance ?? 1f),
                DefenderPromotionChoice = defenderPromotion,
                FenAfter = Fen.Write(Match.Position),
            };

            if (t.HadDuel) Ledger.Record(before.Hash, m, t.Verdict, defenderPromotion, ply.Chance);

            TurnRecord turn = _turns.Count > 0 && !_turns[_turns.Count - 1].Completed ? _turns[_turns.Count - 1] : null;
            if (turn == null)
            {
                turn = new TurnRecord { Side = t.MoverSide, MoveNumber = before.FullmoveNumber, ClockBefore = clockBefore };
                _turns.Add(turn);
            }
            turn.Attempts.Add(ply);
            turn.After = Match.Position.Clone();
            return ply;
        }

        public void Finish(GameStatus status) => Match.Finish(status);

        /// <summary>Can the last <paramref name="turns"/> turns be taken back under <paramref name="policy"/>?</summary>
        public bool CanTakeBack(int turns, TakebackDuelPolicy policy)
        {
            if (turns <= 0 || turns > _turns.Count) return false;
            if (policy != TakebackDuelPolicy.ForbidAfterDuel) return true;
            for (int i = _turns.Count - turns; i < _turns.Count; i++)
                if (_turns[i].HadDuel) return false;
            return true;
        }

        /// <summary>
        /// Removes the last <paramref name="turns"/> turns (an unfinished MustMoveAgain turn counts as one) and rebuilds
        /// the match by replaying the rest. Returns the clocks from the start of the earliest removed turn, if recorded.
        /// </summary>
        public ClockSnapshot? TakeBack(int turns)
        {
            if (turns <= 0 || turns > _turns.Count) throw new ArgumentOutOfRangeException(nameof(turns));
            ClockSnapshot? clocks = _turns[_turns.Count - turns].ClockBefore;
            _turns.RemoveRange(_turns.Count - turns, turns);

            var match = new Match(Rules, _start);
            foreach (TurnRecord turn in _turns)
                foreach (PlyRecord p in turn.Attempts)
                    match.Play(p.Turn.Move, p.Turn.Verdict, p.DefenderPromotionChoice);
            Match = match;
            return clocks;
        }

        /// <summary>Position after turn <paramref name="index"/>; -1 = start position. Returns a copy.</summary>
        public Position PositionAfter(int index) => index < 0 ? _start.Clone() : _turns[index].After.Clone();

        /// <summary>First turn of the game has been completed by both sides (abort no longer possible).</summary>
        public bool BothSidesMoved => _turns.Count(t => t.Completed) >= 2;
    }

    /// <summary>
    /// Remembers duel results by (position, move) so a capture repeated after a takeback gets the same result
    /// without a new mini-game (TakebackDuelPolicy.ReplayRecorded).
    /// </summary>
    public sealed class DuelLedger
    {
        public struct Entry
        {
            public DuelVerdict Verdict;
            public PieceType DefenderPromotion;
            public float Chance;
        }

        readonly Dictionary<(ulong, int, int, PieceType), Entry> _entries = new Dictionary<(ulong, int, int, PieceType), Entry>();

        public int Count => _entries.Count;

        public void Record(ulong positionHash, Move m, DuelVerdict verdict, PieceType defenderPromotion, float chance) =>
            _entries[(positionHash, m.From, m.To, m.Promotion)] = new Entry { Verdict = verdict, DefenderPromotion = defenderPromotion, Chance = chance };

        public bool TryGet(ulong positionHash, Move m, out Entry entry) =>
            _entries.TryGetValue((positionHash, m.From, m.To, m.Promotion), out entry);

        public void Clear() => _entries.Clear();

        /// <summary>Independent copy (e.g. for a background AI search).</summary>
        public DuelLedger Clone()
        {
            var c = new DuelLedger();
            foreach (var kv in _entries) c._entries[kv.Key] = kv.Value;
            return c;
        }
    }
}
