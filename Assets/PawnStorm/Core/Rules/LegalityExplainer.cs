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

        public const string RiskySuffix = " Рискованные взятия запрещены (Настройки → «Рискованное взятие»).";

        public static string WhyIllegal(Position pos, Move m, RuleSet r, IReadOnlyCollection<Move> excluded = null)
        {
            Side us = pos.SideToMove;
            Piece attacker = pos[m.From];
            Piece victim = m.IsCapture ? pos[m.VictimSquare] : Piece.None;

            if (excluded != null)
                foreach (Move x in excluded)
                    if (x.From == m.From && x.To == m.To)
                        return "Это взятие уже провалилось в этом ходу — повторить его нельзя.";

            if (!MoveGenerator.IsSafeAfterSuccess(pos, m))
            {
                if (attacker.Type == PieceType.King)
                    return m.IsCapture
                        ? $"Король не может бить защищённую фигуру: {Lower(victim)} на {Squares.Name(m.VictimSquare)} под защитой."
                        : "Король не может встать под бой.";
                if (Attacks.InCheck(pos, us)) return "Ваш король под шахом, а этот ход шах не снимает.";
                return $"{PieceNames.Ru(attacker.Type)} на {Squares.Name(m.From)} связан(а): после хода ваш король окажется под шахом.";
            }

            if (!m.IsCapture || !r.DuelsEnabled || DuelMath.IsAutoSuccess(pos, m, r)) return null;
            if (Attacks.InCheck(pos, us) && r.CheckEscapeRule == CheckEscapeRule.MustMoveAgain) return null;
            if (r.RiskyCapturePolicy != RiskyCapturePolicy.ForbidCheck) return null; // only the strict rule forbids

            string reason = FirstFailure(pos, m, r, after => Attacks.InCheck(after, us), strict: true);
            return reason != null ? reason + RiskySuffix : null;
        }

        /// <summary>
        /// Warning text if a failure of this (legal) capture could checkmate the mover, e.g.
        /// "При провале дуэли пешка с e5 займёт d4 и поставит мат вашему королю." — null if it cannot.
        /// </summary>
        /// <param name="excluded">This turn's failed MustMoveAgain captures.</param>
        public static string MateWarning(Position pos, Move m, RuleSet r, IReadOnlyCollection<Move> excluded = null)
        {
            if (!LegalMoves.FailureCanMate(pos, m, r, excluded)) return null;
            Side us = pos.SideToMove;
            List<Move> retry = LegalMoves.RetryExclusions(pos, m, r, excluded);
            return FirstFailure(pos, m, r, after => Attacks.InCheck(after, us) && !LegalMoves.HasClassicEscape(after, retry), strict: false)
                   ?? "При провале дуэли вашему королю будет мат.";
        }

        static string FirstFailure(Position pos, Move m, RuleSet r, System.Func<Position, bool> test, bool strict)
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

        static string DescribeFailure(FailureReport rep, Piece attacker, Piece victim, Move m, bool strict)
        {
            string def = $"{Lower(victim)} с {Squares.Name(m.VictimSquare)}";
            string result = strict ? "объявит шах вашему королю" : "поставит мат вашему королю";
            switch (rep.Result)
            {
                case FailResult.DefenderTookSquare:
                    return rep.DefenderPromotion != PieceType.None
                        ? $"При провале дуэли {def} займёт {Squares.Name(rep.DefenderTo)}, превратится в {PieceNames.RuAccusative(rep.DefenderPromotion)} и {result}."
                        : $"При провале дуэли {def} займёт {Squares.Name(rep.DefenderTo)} и {result}.";
                case FailResult.BothDestroyed:
                    return strict
                        ? $"При ничьей в дуэли {Lower(attacker)} с {Squares.Name(m.From)} погибнет вместе с противником и откроет вашего короля для шаха."
                        : $"При ничьей в дуэли {Lower(attacker)} с {Squares.Name(m.From)} погибнет вместе с противником, и вашему королю будет мат.";
                case FailResult.AttackerDied:
                case FailResult.DefenderPinnedStayed:
                    return strict
                        ? $"При провале дуэли {Lower(attacker)} с {Squares.Name(m.From)} погибнет и откроет вашего короля для шаха."
                        : $"При провале дуэли {Lower(attacker)} с {Squares.Name(m.From)} погибнет, и вашему королю будет мат.";
                default:
                    return strict ? "При провале дуэли ваш король окажется под шахом." : "При провале дуэли вашему королю будет мат.";
            }
        }

        static string Lower(Piece p) => PieceNames.Ru(p.Type).ToLowerInvariant();
    }
}
