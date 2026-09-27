using System.Collections.Generic;

namespace PawnStorm.Core
{
    /// <summary>
    /// Legal moves under Pawn Storm rules (docs/PLAN.md R1, R2):
    /// 1. the success outcome must be legal as in classic chess;
    /// 2. an automatic success (checker captured under AutoSuccess) needs nothing more;
    /// 3. in check under MustMoveAgain a failure just gives the turn back, so Forbid does not apply;
    /// 4. otherwise under Forbid every possible failure (all defender promotion choices) must leave the mover's king safe.
    /// </summary>
    public static class LegalMoves
    {
        static readonly PieceType[] PromotionChoices = { PieceType.Queen, PieceType.Rook, PieceType.Bishop, PieceType.Knight };

        public static void GenerateInto(Position pos, RuleSet r, List<Move> into, IReadOnlyCollection<Move> excluded = null)
        {
            var pseudo = new List<Move>(64);
            MoveGenerator.GeneratePseudoLegal(pos, pseudo);
            bool inCheck = Attacks.InCheck(pos, pos.SideToMove);
            foreach (Move m in pseudo)
            {
                if (excluded != null && Contains(excluded, m)) continue;
                if (IsLegalPseudo(pos, m, r, inCheck)) into.Add(m);
            }
        }

        public static List<Move> Generate(Position pos, RuleSet r, IReadOnlyCollection<Move> excluded = null)
        {
            var list = new List<Move>(64);
            GenerateInto(pos, r, list, excluded);
            return list;
        }

        /// <summary>True as soon as one legal move is found (cheap terminal test for search leaves).</summary>
        public static bool HasAny(Position pos, RuleSet r, IReadOnlyCollection<Move> excluded = null)
        {
            var pseudo = new List<Move>(64);
            MoveGenerator.GeneratePseudoLegal(pos, pseudo);
            bool inCheck = Attacks.InCheck(pos, pos.SideToMove);
            foreach (Move m in pseudo)
            {
                if (excluded != null && Contains(excluded, m)) continue;
                if (IsLegalPseudo(pos, m, r, inCheck)) return true;
            }
            return false;
        }

        static bool IsLegalPseudo(Position pos, Move m, RuleSet r, bool inCheck)
        {
            if (!MoveGenerator.IsSafeAfterSuccess(pos, m)) return false;
            if (!m.IsCapture || !r.DuelsEnabled) return true;
            if (DuelMath.IsAutoSuccess(pos, m, r)) return true;
            if (inCheck && r.CheckEscapeRule == CheckEscapeRule.MustMoveAgain) return true;
            if (r.RiskyCapturePolicy == RiskyCapturePolicy.Allow) return true;
            return FailureIsSafe(pos, m, r);
        }

        /// <summary>True if every way capture <paramref name="m"/> can fail leaves the mover's king out of check.</summary>
        public static bool FailureIsSafe(Position pos, Move m, RuleSet r)
        {
            Side us = pos.SideToMove;
            Position after = pos.Clone();
            FailureReport rep = DuelApplier.ApplyFailure(after, m, r, PieceType.Queen, false);
            if (Attacks.InCheck(after, us)) return false;
            if (rep.DefenderPromotion == PieceType.None) return true;

            for (int i = 1; i < PromotionChoices.Length; i++)
            {
                Position alt = pos.Clone();
                DuelApplier.ApplyFailure(alt, m, r, PromotionChoices[i], false);
                if (Attacks.InCheck(alt, us)) return false;
            }
            return true;
        }

        /// <summary>Same capture attempt = same piece square and target; the intended promotion piece does not matter.</summary>
        static bool Contains(IReadOnlyCollection<Move> set, Move m)
        {
            foreach (Move x in set) if (x.From == m.From && x.To == m.To) return true;
            return false;
        }
    }
}
