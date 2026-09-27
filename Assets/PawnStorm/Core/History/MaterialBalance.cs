using System.Collections.Generic;
using System.Globalization;

namespace PawnStorm.Core
{
    /// <summary>Material balance (+N) and captured-piece lists for the player panels.</summary>
    public static class MaterialBalance
    {
        static readonly PieceType[] DisplayOrder = { PieceType.Pawn, PieceType.Knight, PieceType.Bishop, PieceType.Rook, PieceType.Queen };

        /// <summary>Sum of piece powers of <paramref name="side"/>, king = 0. Wounds count only with MaterialCountsWounds.</summary>
        public static float Sum(Position pos, Side side, RuleSet r)
        {
            float sum = 0f;
            for (int sq = 0; sq < 64; sq++)
            {
                Piece p = pos[sq];
                if (p.IsNone || p.Side != side || p.Type == PieceType.King) continue;
                sum += r.MaterialCountsWounds ? r.Power(p) : r.BasePower(p.Type);
            }
            return sum;
        }

        public static float Advantage(Position pos, Side side, RuleSet r) => Sum(pos, side, r) - Sum(pos, side.Opponent(), r);

        /// <summary>"+3" for a positive advantage, "" otherwise.</summary>
        public static string FormatAdvantage(float advantage) =>
            advantage > 0.001f ? "+" + advantage.ToString("0.##", CultureInfo.InvariantCulture) : "";

        /// <summary>
        /// Enemy pieces <paramref name="side"/> has taken: victims of its successful attacks, plus attackers that died
        /// attacking its pieces (WinnerTakesSquare, AttackerDies), and both pieces of a tie.
        /// </summary>
        public static List<PieceType> CapturedBy(IEnumerable<TurnRecord> turns, Side side)
        {
            var list = new List<PieceType>();
            foreach (TurnRecord turn in turns)
                foreach (PlyRecord ply in turn.Attempts)
                {
                    TurnResult t = ply.Turn;
                    if (t.Victim.IsNone) continue;
                    if (t.Verdict == DuelVerdict.Success)
                    {
                        if (t.MoverSide == side) list.Add(t.Victim.Type);
                    }
                    else if (t.Verdict == DuelVerdict.Draw)
                    {
                        list.Add(t.MoverSide == side ? t.Victim.Type : t.Mover.Type); // both died
                    }
                    else if (t.MoverSide != side && AttackerDied(t.Failure.Result))
                    {
                        list.Add(t.Mover.Type);
                    }
                }
            return list;
        }

        static bool AttackerDied(FailResult r) =>
            r == FailResult.DefenderTookSquare || r == FailResult.DefenderPinnedStayed || r == FailResult.AttackerDied;

        /// <summary>Captured pieces grouped by type, pawns first.</summary>
        public static List<(PieceType type, int count)> Grouped(IEnumerable<PieceType> captured)
        {
            var counts = new Dictionary<PieceType, int>();
            foreach (PieceType t in captured) counts[t] = counts.TryGetValue(t, out int n) ? n + 1 : 1;
            var result = new List<(PieceType, int)>();
            foreach (PieceType t in DisplayOrder)
                if (counts.TryGetValue(t, out int n)) result.Add((t, n));
            return result;
        }
    }
}
