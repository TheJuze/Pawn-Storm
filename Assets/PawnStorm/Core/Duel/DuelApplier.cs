namespace PawnStorm.Core
{
    /// <summary>Draw = a tie that kills both the attacker and the defender (mini-games that can tie).</summary>
    public enum DuelVerdict : byte { Success, Fail, Draw }

    /// <summary>What actually happened on a failed attack, after special cases.</summary>
    public enum FailResult : byte
    {
        None,
        /// <summary>WinnerTakesSquare: attacker died, defender moved to the attacker's square.</summary>
        DefenderTookSquare,
        /// <summary>WinnerTakesSquare, special case 1: moving would expose the defender's king, so it stays; attacker still dies.</summary>
        DefenderPinnedStayed,
        Bounced,
        /// <summary>Special case 5: a king's failed attack is always a bounce.</summary>
        KingBounced,
        AttackerDied,
        /// <summary>Wounded outcome. <see cref="FailureReport.WoundApplied"/> is false if the attacker was already at power 1.</summary>
        AttackerWounded,
        /// <summary>Tie (DuelVerdict.Draw): attacker and defender both died.</summary>
        BothDestroyed,
    }

    public struct FailureReport
    {
        public FailResult Result;
        /// <summary>Where the defender went (DefenderTookSquare), else -1.</summary>
        public int DefenderTo;
        /// <summary>Piece a relocated defender pawn promoted to (special case 2), else None.</summary>
        public PieceType DefenderPromotion;
        public bool WoundApplied;
    }

    /// <summary>Applies the "attack failed" branch of a duel to a position.</summary>
    public static class DuelApplier
    {
        /// <summary>
        /// Mutates <paramref name="pos"/> into the position after capture <paramref name="m"/> failed.
        /// Any capture attempt resets the 50-move counter and clears en passant.
        /// With <paramref name="passTurn"/> false the same side stays to move (CheckEscapeRule.MustMoveAgain).
        /// </summary>
        public static FailureReport ApplyFailure(Position pos, Move m, RuleSet r, PieceType defenderPromotion, bool passTurn)
        {
            int from = m.From;
            int victimSq = m.VictimSquare;
            Piece attacker = pos[from];
            Piece defender = pos[victimSq];
            var report = new FailureReport { DefenderTo = Squares.None };

            if (attacker.Type == PieceType.King)
                report.Result = FailResult.KingBounced;
            else
                switch (r.FailedAttackOutcome)
                {
                    case FailedAttackOutcome.Bounce:
                        report.Result = FailResult.Bounced;
                        break;

                    case FailedAttackOutcome.AttackerDies:
                        pos.Remove(from);
                        report.Result = FailResult.AttackerDied;
                        break;

                    case FailedAttackOutcome.Wounded:
                        report.Result = FailResult.AttackerWounded;
                        if (r.CanWound(attacker))
                        {
                            pos.Set(from, attacker.WithWounds(attacker.Wounds + 1));
                            report.WoundApplied = true;
                        }
                        break;

                    default:
                        pos.Remove(from);
                        if (MoveWouldExposeKing(pos, victimSq, from, defender.Side))
                        {
                            report.Result = FailResult.DefenderPinnedStayed;
                        }
                        else
                        {
                            pos.Relocate(victimSq, from);
                            report.Result = FailResult.DefenderTookSquare;
                            report.DefenderTo = from;
                            if (defender.Type == PieceType.Pawn && Squares.Rank(from) == defender.Side.PromotionRank())
                            {
                                PieceType promo = IsPromotionChoice(defenderPromotion) ? defenderPromotion : PieceType.Queen;
                                pos.Set(from, new Piece(promo, defender.Side));
                                report.DefenderPromotion = promo;
                            }
                        }
                        break;
                }

            pos.HalfmoveClock = 0;
            pos.EpSquare = Squares.None;
            if (passTurn) pos.PassTurn();
            return report;
        }

        /// <summary>
        /// Mutates <paramref name="pos"/> into the position after capture <paramref name="m"/> ended in a tie: both pieces
        /// are removed. Resets the 50-move counter and en passant like any capture attempt.
        /// </summary>
        public static FailureReport ApplyDraw(Position pos, Move m, bool passTurn)
        {
            pos.Remove(m.VictimSquare);
            pos.Remove(m.From);
            pos.HalfmoveClock = 0;
            pos.EpSquare = Squares.None;
            if (passTurn) pos.PassTurn();
            return new FailureReport { Result = FailResult.BothDestroyed, DefenderTo = Squares.None };
        }

        /// <summary>Would a failure of <paramref name="m"/> promote the defending pawn (so its owner must choose a piece)?</summary>
        public static bool DefenderWouldPromote(Position pos, Move m, RuleSet r)
        {
            if (pos[m.VictimSquare].Type != PieceType.Pawn) return false;
            return ApplyFailure(pos.Clone(), m, r, PieceType.Queen, false).DefenderPromotion != PieceType.None;
        }

        public static bool IsPromotionChoice(PieceType t) =>
            t == PieceType.Queen || t == PieceType.Rook || t == PieceType.Bishop || t == PieceType.Knight;

        /// <summary>Special case 1: a relocation that opens any new attack on the defender's own king is not made.</summary>
        static bool MoveWouldExposeKing(Position pos, int from, int to, Side side)
        {
            Position trial = pos.Clone();
            trial.Relocate(from, to);
            return Attacks.AddsKingAttacker(pos, trial, side);
        }
    }
}
