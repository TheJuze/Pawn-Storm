using System.Collections.Generic;

namespace PawnStorm.Core
{
    /// <summary>
    /// Static evaluation in pawns from one side's point of view: material (with wounds), mobility,
    /// king safety and a little centre control. Positive = good for <c>side</c>.
    /// </summary>
    public static class Evaluator
    {
        public const float MobilityWeight = 0.04f;
        public const float KingZoneAttackWeight = 0.12f;
        public const float PawnShieldWeight = 0.1f;
        public const float InCheckPenalty = 0.3f;
        public const float CentreWeight = 0.08f;

        public static float Evaluate(Position pos, Side side, RuleSet r)
        {
            return Score(pos, side, r) - Score(pos, side.Opponent(), r);
        }

        static float Score(Position pos, Side side, RuleSet r)
        {
            float s = 0f;
            for (int sq = 0; sq < 64; sq++)
            {
                Piece p = pos[sq];
                if (p.IsNone || p.Side != side) continue;
                if (p.Type != PieceType.King) s += r.Power(p); // wounds always count for the AI's judgement
                if (p.Type != PieceType.King && IsCentre(sq)) s += CentreWeight;
            }
            s += MobilityWeight * Mobility(pos, side);
            s -= KingDanger(pos, side);
            return s;
        }

        static bool IsCentre(int sq)
        {
            int f = Squares.File(sq), rank = Squares.Rank(sq);
            return f >= 2 && f <= 5 && rank >= 2 && rank <= 5;
        }

        [System.ThreadStatic] static List<Move> _scratch;

        /// <summary>Pseudo-legal move count for <paramref name="side"/> (as if it were to move).</summary>
        static int Mobility(Position pos, Side side)
        {
            Position view = pos;
            if (pos.SideToMove != side)
            {
                view = pos.Clone();
                view.SideToMove = side;
                view.EpSquare = Squares.None;
            }
            var list = _scratch ??= new List<Move>(64);
            list.Clear();
            MoveGenerator.GeneratePseudoLegal(view, list);
            return list.Count;
        }

        static float KingDanger(Position pos, Side side)
        {
            int k = pos.KingSquare(side);
            if (k < 0) return 0f;
            Side enemy = side.Opponent();
            float danger = 0f;
            foreach (int sq in Attacks.KingTargets[k])
                danger += KingZoneAttackWeight * Attacks.CountAttackers(pos, sq, enemy);
            if (Attacks.IsAttacked(pos, k, enemy)) danger += InCheckPenalty;

            // Pawns directly in front of the king (towards the enemy) shield it.
            int shieldRank = Squares.Rank(k) + side.Forward();
            if ((uint)shieldRank < 8)
                for (int df = -1; df <= 1; df++)
                {
                    int f = Squares.File(k) + df;
                    if ((uint)f < 8 && pos[Squares.Make(f, shieldRank)].Is(side, PieceType.Pawn)) danger -= PawnShieldWeight;
                }
            return danger;
        }
    }
}
