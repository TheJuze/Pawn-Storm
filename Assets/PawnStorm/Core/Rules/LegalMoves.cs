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
            if (r.RiskyCapturePolicy != RiskyCapturePolicy.ForbidCheck) return true; // WarnMate/Allow/LoseOnCheck: the player decides
            return FailureIsSafe(pos, m, r);
        }

        /// <summary>
        /// ForbidCheck: true if no way capture <paramref name="m"/> can fail leaves the mover's king in check
        /// (worst case over the defender's promotion choices).
        /// </summary>
        public static bool FailureIsSafe(Position pos, Move m, RuleSet r) =>
            !AnyFailure(pos, m, r, after => Attacks.InCheck(after, pos.SideToMove));

        /// <summary>
        /// WarnMate: could a failure of <paramref name="m"/> checkmate the mover — its king in check with no move that
        /// escapes (worst case over defender promotions)? Covers MustMoveAgain retries too. Only meaningful for duels.
        /// </summary>
        public static bool FailureCanMate(Position pos, Move m, RuleSet r, IReadOnlyCollection<Move> excluded = null)
        {
            if (!m.IsCapture || !r.DuelsEnabled || DuelMath.IsAutoSuccess(pos, m, r)) return false;
            List<Move> retry = RetryExclusions(pos, m, r, excluded);
            return AnyFailure(pos, m, r, after => Attacks.InCheck(after, pos.SideToMove) && !HasClassicEscape(after, retry));
        }

        /// <summary>
        /// LoseOnCheck: could a failure of <paramref name="m"/> pass the turn with the mover's king in check (and so lose
        /// the game)? Never in check under MustMoveAgain: a failure there gives another go instead.
        /// </summary>
        public static bool FailureCanLose(Position pos, Move m, RuleSet r)
        {
            if (!m.IsCapture || !r.DuelsEnabled || DuelMath.IsAutoSuccess(pos, m, r)) return false;
            if (r.CheckEscapeRule == CheckEscapeRule.MustMoveAgain && Attacks.InCheck(pos, pos.SideToMove)) return false;
            return !FailureIsSafe(pos, m, r);
        }

        /// <summary>
        /// In check under MustMoveAgain a failed capture gives another go, but that capture (and this turn's earlier
        /// failures) can no longer be tried: the escapes to look for exclude them. Null when the turn simply passes.
        /// </summary>
        public static List<Move> RetryExclusions(Position pos, Move m, RuleSet r, IReadOnlyCollection<Move> excluded)
        {
            if (r.CheckEscapeRule != CheckEscapeRule.MustMoveAgain || !Attacks.InCheck(pos, pos.SideToMove)) return null;
            var list = excluded != null ? new List<Move>(excluded) : new List<Move>();
            list.Add(m);
            return list;
        }

        /// <summary>True if some failure outcome (one per defender promotion choice, plus a tie when draws are possible) satisfies <paramref name="test"/>.
        /// The failure is applied with the attacker still to move, so an escape can be looked for directly.</summary>
        static bool AnyFailure(Position pos, Move m, RuleSet r, System.Func<Position, bool> test)
        {
            if (r.DrawsPossible && pos[m.From].Type != PieceType.King)
            {
                Position tie = pos.Clone();
                DuelApplier.ApplyDraw(tie, m, false);
                if (test(tie)) return true;
            }
            Position after = pos.Clone();
            FailureReport rep = DuelApplier.ApplyFailure(after, m, r, PieceType.Queen, false);
            if (test(after)) return true;
            if (rep.DefenderPromotion == PieceType.None) return false;
            for (int i = 1; i < PromotionChoices.Length; i++)
            {
                Position alt = pos.Clone();
                DuelApplier.ApplyFailure(alt, m, r, PromotionChoices[i], false);
                if (test(alt)) return true;
            }
            return false;
        }

        /// <summary>Any move that gets the side to move out of check (classic legality; early exit).</summary>
        public static bool HasClassicEscape(Position pos, IReadOnlyCollection<Move> excluded = null)
        {
            var pseudo = new List<Move>(64);
            MoveGenerator.GeneratePseudoLegal(pos, pseudo);
            foreach (Move m in pseudo)
                if ((excluded == null || !Contains(excluded, m)) && MoveGenerator.IsSafeAfterSuccess(pos, m)) return true;
            return false;
        }

        /// <summary>Same capture attempt = same piece square and target; the intended promotion piece does not matter.</summary>
        static bool Contains(IReadOnlyCollection<Move> set, Move m)
        {
            foreach (Move x in set) if (x.From == m.From && x.To == m.To) return true;
            return false;
        }
    }
}
