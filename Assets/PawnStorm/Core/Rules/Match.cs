using System;
using System.Collections.Generic;

namespace PawnStorm.Core
{
    /// <summary>Everything that happened in one <see cref="Match.Play"/> call.</summary>
    public sealed class TurnResult
    {
        public Move Move;
        public Side MoverSide;
        public Piece Mover;
        /// <summary>Captured/attacked piece, <see cref="Piece.None"/> for quiet moves.</summary>
        public Piece Victim;
        /// <summary>Null for non-captures.</summary>
        public DuelBreakdown Duel;
        /// <summary>A mini-game actually decided this capture (false for quiet moves and automatic successes).</summary>
        public bool HadDuel;
        public DuelVerdict Verdict;
        public FailureReport Failure;
        /// <summary>False when a failed capture under MustMoveAgain gave the same side another go.</summary>
        public bool TurnPassed;
        public ulong HashAfter;
        public GameStatus StatusAfter;
    }

    /// <summary>
    /// Rules engine for one game: current position, legal moves, repetition bookkeeping,
    /// MustMoveAgain retries and end-of-game status. Knows nothing about clocks, UI or who is human.
    /// </summary>
    public sealed class Match
    {
        readonly Position _pos;
        readonly Dictionary<ulong, int> _repetitions = new Dictionary<ulong, int>();
        readonly List<Move> _excluded = new List<Move>();
        List<Move> _legal = new List<Move>();

        public RuleSet Rules { get; }
        public GameStatus Status { get; private set; }

        /// <summary>Live position. Treat as read-only; clone before experimenting.</summary>
        public Position Position => _pos;
        public IReadOnlyList<Move> LegalMoves => _legal;
        /// <summary>Captures already failed this turn under MustMoveAgain; they cannot be retried.</summary>
        public IReadOnlyList<Move> ExcludedThisTurn => _excluded;
        public bool IsRetry => _excluded.Count > 0;
        public int RepetitionCount => _repetitions.TryGetValue(_pos.Hash, out int n) ? n : 0;
        /// <summary>How often each position (hash) has occurred at a turn boundary so far.</summary>
        public IReadOnlyDictionary<ulong, int> Repetitions => _repetitions;

        public Match(RuleSet rules, Position start = null)
        {
            Rules = rules ?? throw new ArgumentNullException(nameof(rules));
            _pos = start != null ? start.Clone() : Position.Start();
            Refresh(turnPassed: true);
        }

        public bool IsLegal(Move m) => _legal.Contains(m);

        /// <summary>Finds the legal move from/to (promotion piece needed only for promoting pawn moves).</summary>
        public bool TryFindMove(int from, int to, PieceType promotion, out Move move)
        {
            foreach (Move m in _legal)
                if (m.From == from && m.To == to && (m.Promotion == promotion || (promotion == PieceType.None && m.Promotion == PieceType.Queen)))
                {
                    move = m;
                    return true;
                }
            move = default;
            return false;
        }

        /// <summary>Does this capture need a mini-game?</summary>
        public bool NeedsDuel(Move m) => m.IsCapture && !DuelMath.IsAutoSuccess(_pos, m, Rules);

        /// <summary>Breakdown for a capture by the side to move (also for hover previews of pseudo-legal captures).</summary>
        public DuelBreakdown Preview(Move m) => DuelMath.Compute(_pos, m, Rules);

        /// <summary>
        /// Text for the "are you sure?" warning before a risky capture, else null: under RiskyCapturePolicy.WarnMate
        /// "you would be mated if this fails", under LoseOnCheck "you would lose the game if this fails".
        /// </summary>
        public Msg RiskWarning(Move m)
        {
            if (!IsLegal(m)) return null;
            return Rules.RiskyCapturePolicy switch
            {
                RiskyCapturePolicy.WarnMate => LegalityExplainer.MateWarning(_pos, m, Rules, _excluded),
                RiskyCapturePolicy.LoseOnCheck => LegalityExplainer.LossWarning(_pos, m, Rules),
                _ => null
            };
        }

        public bool DefenderWouldPromote(Move m) => NeedsDuel(m) && DuelApplier.DefenderWouldPromote(_pos, m, Rules);

        /// <summary>
        /// Plays a legal move. For captures that need a duel, <paramref name="verdict"/> is the mini-game result (Draw: both pieces die);
        /// otherwise it is ignored. <paramref name="defenderPromotion"/> is the defender owner's choice when a failed
        /// attack promotes their pawn (special case 2).
        /// </summary>
        public TurnResult Play(Move m, DuelVerdict verdict = DuelVerdict.Success, PieceType defenderPromotion = PieceType.Queen)
        {
            if (Status.IsOver) throw new InvalidOperationException("Game is over");
            if (!IsLegal(m)) throw new InvalidOperationException($"Illegal move {m} in {Fen.Write(_pos)}");

            var t = new TurnResult
            {
                Move = m,
                MoverSide = _pos.SideToMove,
                Mover = _pos[m.From],
                Victim = m.IsCapture ? _pos[m.VictimSquare] : Piece.None,
                Failure = new FailureReport { DefenderTo = Squares.None },
            };

            if (m.IsCapture)
            {
                t.Duel = DuelMath.Compute(_pos, m, Rules);
                t.HadDuel = !t.Duel.IsAutoSuccess;
            }
            t.Verdict = t.HadDuel ? verdict : DuelVerdict.Success;
            if (t.Verdict == DuelVerdict.Draw && t.Mover.Type == PieceType.King) t.Verdict = DuelVerdict.Fail; // a king never dies

            if (t.Verdict == DuelVerdict.Success)
            {
                _pos.MakeMove(m);
                t.TurnPassed = true;
            }
            else if (t.Verdict == DuelVerdict.Draw)
            {
                // Both pieces die. Still in check under MustMoveAgain: the same side tries again.
                t.Failure = DuelApplier.ApplyDraw(_pos, m, passTurn: false);
                bool retry = Status.InCheck && Rules.CheckEscapeRule == CheckEscapeRule.MustMoveAgain && Attacks.InCheck(_pos, t.MoverSide);
                if (!retry) _pos.PassTurn();
                t.TurnPassed = !retry;
            }
            else
            {
                bool retry = Status.InCheck && Rules.CheckEscapeRule == CheckEscapeRule.MustMoveAgain;
                t.Failure = DuelApplier.ApplyFailure(_pos, m, Rules, defenderPromotion, passTurn: !retry);
                t.TurnPassed = !retry;
                if (retry) _excluded.Add(m);
            }

            Refresh(t.TurnPassed);
            // LoseOnCheck: a capture that failed and handed the move over with the attacker's king in check loses.
            if (t.Verdict != DuelVerdict.Success && t.TurnPassed && Rules.RiskyCapturePolicy == RiskyCapturePolicy.LoseOnCheck
                && Attacks.InCheck(_pos, t.MoverSide))
                Finish(GameStatus.Win(t.MoverSide.Opponent(), GameEndReason.FailedCaptureCheck));
            t.HashAfter = _pos.Hash;
            t.StatusAfter = Status;
            return t;
        }

        /// <summary>Ends the game for reasons outside the board (timeout, resignation, agreement, abort).</summary>
        public void Finish(GameStatus status)
        {
            if (!status.IsOver) throw new ArgumentException("Status must be final", nameof(status));
            Status = status;
            _legal = new List<Move>();
        }

        /// <summary>
        /// Recomputes legal moves and status. On a turn boundary also clears retry exclusions and counts the
        /// position for repetition (positions inside a MustMoveAgain sequence are not counted, PLAN R4).
        /// </summary>
        void Refresh(bool turnPassed)
        {
            if (turnPassed) _excluded.Clear();
            _legal = PawnStorm.Core.LegalMoves.Generate(_pos, Rules, _excluded);

            // The position only "has" an en passant square if Pawn Storm rules allow that capture
            // (e.g. Forbid can reject it); otherwise repetitions would be missed.
            if (_pos.EpSquare >= 0 && !_legal.Exists(x => x.IsEnPassant)) _pos.EpSquare = Squares.None;

            if (turnPassed)
            {
                _repetitions.TryGetValue(_pos.Hash, out int n);
                _repetitions[_pos.Hash] = n + 1;
            }

            Status = StatusEvaluator.Evaluate(_pos, _legal.Count, RepetitionCount);
            if (Status.IsOver) _legal = new List<Move>();
        }
    }
}
