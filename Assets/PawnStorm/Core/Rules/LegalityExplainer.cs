using System.Collections.Generic;

namespace PawnStorm.Core
{
    /// <summary>
    /// Human-readable reason why a pseudo-legal move is not legal under Pawn Storm rules (null = legal).
    /// Mirrors <see cref="LegalMoves"/> step by step, so the UI can tell the player exactly which rule blocks a capture.
    /// </summary>
    public static class LegalityExplainer
    {
        static readonly PieceType[] PromotionChoices = { PieceType.Queen, PieceType.Rook, PieceType.Bishop, PieceType.Knight };

        public static Msg WhyIllegal(Position pos, Move m, RuleSet r, IReadOnlyCollection<Move> excluded = null)
        {
            Side us = pos.SideToMove;
            Piece attacker = pos[m.From];
            Piece victim = m.IsCapture ? pos[m.VictimSquare] : Piece.None;

            if (excluded != null)
                foreach (Move x in excluded)
                    if (x.From == m.From && x.To == m.To)
                        return new Msg("illegal.failed_this_turn");

            if (!MoveGenerator.IsSafeAfterSuccess(pos, m))
            {
                if (attacker.Type == PieceType.King)
                    return m.IsCapture
                        ? new Msg("illegal.king_takes_defended", Lower(victim), Squares.Name(m.VictimSquare))
                        : new Msg("illegal.king_into_check");
                if (Attacks.InCheck(pos, us)) return new Msg("illegal.check_not_escaped");
                return new Msg("illegal.pinned", PieceNames.Name(attacker.Type), Squares.Name(m.From));
            }

            if (!m.IsCapture || !r.DuelsEnabled || DuelMath.IsAutoSuccess(pos, m, r)) return null;
            if (Attacks.InCheck(pos, us) && r.CheckEscapeRule == CheckEscapeRule.MustMoveAgain) return null;
            if (r.RiskyCapturePolicy != RiskyCapturePolicy.ForbidCheck) return null; // only the strict rule forbids

            Msg reason = FirstFailure(pos, m, r, after => Attacks.InCheck(after, us), strict: true);
            return reason != null ? new Msg("illegal.risky", reason) : null;
        }

        /// <summary>
        /// Warning text if a failure of this (legal) capture could checkmate the mover, e.g.
        /// "If the duel fails, the pawn from e5 takes d4 and mates your king." — null if it cannot.
        /// </summary>
        /// <param name="excluded">This turn's failed MustMoveAgain captures.</param>
        public static Msg MateWarning(Position pos, Move m, RuleSet r, IReadOnlyCollection<Move> excluded = null)
        {
            if (!LegalMoves.FailureCanMate(pos, m, r, excluded)) return null;
            Side us = pos.SideToMove;
            List<Move> retry = LegalMoves.RetryExclusions(pos, m, r, excluded);
            return FirstFailure(pos, m, r, after => Attacks.InCheck(after, us) && !LegalMoves.HasClassicEscape(after, retry), strict: false)
                   ?? new Msg("fail.generic.mate");
        }

        /// <summary>
        /// LoseOnCheck: warning text if a failure of this (legal) capture could leave the mover's king in check and so
        /// lose the game, e.g. "If the duel fails you lose the game: the pawn from e5 will take d4 and check your king."
        /// </summary>
        public static Msg LossWarning(Position pos, Move m, RuleSet r)
        {
            if (!LegalMoves.FailureCanLose(pos, m, r)) return null;
            Side us = pos.SideToMove;
            Msg reason = FirstFailure(pos, m, r, after => Attacks.InCheck(after, us), strict: true);
            return reason != null ? new Msg("warn.lose_on_check", reason) : new Msg("warn.lose_on_check.generic");
        }

        static Msg FirstFailure(Position pos, Move m, RuleSet r, System.Func<Position, bool> test, bool strict)
        {
            Piece attacker = pos[m.From];
            Piece victim = pos[m.VictimSquare];
            if (r.DrawsPossible && attacker.Type != PieceType.King)
            {
                Position tie = pos.Clone();
                FailureReport rep = DuelApplier.ApplyDraw(tie, m, false);
                if (test(tie)) return DescribeFailure(rep, attacker, victim, m, strict);
            }
            foreach (PieceType promo in PromotionChoices)
            {
                Position after = pos.Clone();
                FailureReport rep = DuelApplier.ApplyFailure(after, m, r, promo, false);
                if (test(after)) return DescribeFailure(rep, attacker, victim, m, strict);
                if (rep.DefenderPromotion == PieceType.None) break; // no promotion: one failure outcome only
            }
            return null;
        }

        static Msg DescribeFailure(FailureReport rep, Piece attacker, Piece victim, Move m, bool strict)
        {
            string tail = strict ? ".check" : ".mate";
            switch (rep.Result)
            {
                case FailResult.DefenderTookSquare:
                    return rep.DefenderPromotion != PieceType.None
                        ? new Msg("fail.take_square.promote" + tail, Lower(victim), Squares.Name(m.VictimSquare), Squares.Name(rep.DefenderTo), PieceNames.Accusative(rep.DefenderPromotion))
                        : new Msg("fail.take_square" + tail, Lower(victim), Squares.Name(m.VictimSquare), Squares.Name(rep.DefenderTo));
                case FailResult.BothDestroyed:
                    return new Msg("fail.tie_destroyed" + tail, Lower(attacker), Squares.Name(m.From));
                case FailResult.AttackerDied:
                case FailResult.DefenderPinnedStayed:
                    return new Msg("fail.attacker_died" + tail, Lower(attacker), Squares.Name(m.From));
                default:
                    return new Msg("fail.generic" + tail);
            }
        }

        static Msg Lower(Piece p) => PieceNames.Lower(p.Type);
    }
}
