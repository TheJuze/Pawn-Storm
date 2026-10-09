using System.Linq;
using NUnit.Framework;

namespace PawnStorm.Core.Tests
{
    /// <summary>Legality with duels (spec "Move legality and check", PLAN R1, R2, R4) and repetition with Bounce.</summary>
    public class LegalityTests
    {
        static Match NewMatch(string fen, RuleSet r) => new Match(r, Fen.Parse(fen));
        static bool Has(Match m, string uci) => m.LegalMoves.Any(x => x.ToUci() == uci);
        static Move M(Match match, string uci) => match.LegalMoves.Single(m => m.ToUci() == uci);

        // White Re2 is pinned by Re8 to Ke1; Rxe8 is fine on success, but a failure puts a black rook next to / in line with the king.
        const string PinnedAttacker = "k3r3/8/8/8/8/8/4R3/4K3 w - - 0 1";
        // Failed Nxd4 under WinnerTakesSquare puts the queen on f3, checking Kh1 via g2.
        const string RelocationChecks = "k7/8/8/8/3q4/5N2/8/7K w - - 0 1";
        // The same with a pawn each, so a successful capture is no dead draw.
        const string RelocationChecksWithPawns = "k7/7p/8/8/3q4/5N2/P7/7K w - - 0 1";

        [TestCase(FailedAttackOutcome.WinnerTakesSquare, false)]
        [TestCase(FailedAttackOutcome.AttackerDies, false)]
        [TestCase(FailedAttackOutcome.Bounce, true)]
        [TestCase(FailedAttackOutcome.Wounded, true)]
        public void ForbidCheck_PinnedAttackerWhoseFailureExposesKing(FailedAttackOutcome o, bool legal)
        {
            var m = NewMatch(PinnedAttacker, new RuleSet { FailedAttackOutcome = o, RiskyCapturePolicy = RiskyCapturePolicy.ForbidCheck });
            Assert.AreEqual(legal, Has(m, "e2e8"));
        }

        [TestCase(FailedAttackOutcome.WinnerTakesSquare, false)]
        [TestCase(FailedAttackOutcome.AttackerDies, true)]
        public void ForbidCheck_RelocatedDefenderGivesCheck(FailedAttackOutcome o, bool legal)
        {
            var m = NewMatch(RelocationChecks, new RuleSet { FailedAttackOutcome = o, RiskyCapturePolicy = RiskyCapturePolicy.ForbidCheck });
            Assert.AreEqual(legal, Has(m, "f3d4"));
        }

        static RuleSet WarnMate => new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.WarnMate };

        static RuleSet Strict => new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.ForbidCheck };

        [Test]
        public void ForbidCheck_ForbidsCaptureWhoseFailureChecks()
        {
            // A lost duel must never leave the attacker's king attacked on the opponent's move.
            Assert.IsFalse(Has(NewMatch(RelocationChecks, Strict), "f3d4"));
            Assert.IsFalse(Has(NewMatch(PinnedAttacker, Strict), "e2e8"));
        }

        [Test]
        public void Default_LoseOnCheck_RiskyCaptureAllowedWithWarning_FailureLosesTheGame()
        {
            Assert.AreEqual(RiskyCapturePolicy.LoseOnCheck, new RuleSet().RiskyCapturePolicy);
            var m = NewMatch(RelocationChecksWithPawns, new RuleSet());
            Assert.IsTrue(Has(m, "f3d4"));
            Assert.AreEqual("warn.lose_on_check", m.RiskWarning(M(m, "f3d4")).Key);
            Assert.IsNull(m.RiskWarning(M(NewMatch(RelocationChecksWithPawns, new RuleSet()), "h1h2")), "a quiet move is no risk");

            m.Play(M(m, "f3d4"), DuelVerdict.Fail);
            Assert.AreEqual(GameResult.BlackWins, m.Status.Result);
            Assert.AreEqual(GameEndReason.FailedCaptureCheck, m.Status.Reason);
            Assert.AreEqual(0, m.LegalMoves.Count);
        }

        [Test]
        public void LoseOnCheck_SuccessOrSafeFailure_GameGoesOn()
        {
            var won = NewMatch(RelocationChecksWithPawns, new RuleSet());
            won.Play(M(won, "f3d4"), DuelVerdict.Success);
            Assert.IsFalse(won.Status.IsOver);

            // Bounce: the knight stays on f3 and the queen on d4, so a failure checks nothing: no warning, no loss.
            var bounce = NewMatch(RelocationChecksWithPawns, new RuleSet { FailedAttackOutcome = FailedAttackOutcome.Bounce });
            Assert.IsNull(bounce.RiskWarning(M(bounce, "f3d4")));
            bounce.Play(M(bounce, "f3d4"), DuelVerdict.Fail);
            Assert.IsFalse(bounce.Status.IsOver);
        }

        [Test]
        public void LoseOnCheck_AiCountsTheLoss()
        {
            Position pos = Fen.Parse(RelocationChecks);
            Move nxd4 = M(NewMatch(RelocationChecks, new RuleSet()), "f3d4");
            float lose = new AiPlayer(new RuleSet(), 1, new SeededRandom(1)).MoveValue(pos, nxd4, 1);
            float allow = new AiPlayer(new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.Allow }, 1, new SeededRandom(1)).MoveValue(pos, nxd4, 1);
            Assert.Less(lose, allow - 10f);
        }

        [Test]
        public void WarnMate_EverythingLegal_WarningOnlyForMate()
        {
            // Failed Nxd4 puts the queen on f3 with check, but Kg1 escapes: legal, no warning.
            var check = NewMatch(RelocationChecks, WarnMate);
            Assert.IsTrue(Has(check, "f3d4"));
            Assert.IsNull(check.RiskWarning(M(check, "f3d4")));
            // Pinned rook: failed Rxe8 puts the black rook on e2 with check; the king escapes: legal, no warning.
            var pinned = NewMatch(PinnedAttacker, WarnMate);
            Assert.IsNull(pinned.RiskWarning(M(pinned, "e2e8")));
            // Failed Rxf8 relocates the rook to f1: back-rank mate — still legal, but the player is warned.
            var mate = NewMatch("k4r2/8/8/8/8/8/6PP/5R1K w - - 0 1", WarnMate);
            Assert.IsTrue(Has(mate, "f1f8"));
            StringAssert.Contains("mate", MsgTestUtil.Flat(mate.RiskWarning(M(mate, "f1f8"))));
            // No warnings under Allow.
            var allow = NewMatch("k4r2/8/8/8/8/8/6PP/5R1K w - - 0 1", new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.Allow });
            Assert.IsNull(allow.RiskWarning(M(allow, "f1f8")));
        }

        [Test]
        public void WarnMate_CoversMustMoveAgainRetry()
        {
            // In check from Nf2; Rxf2 removes the checker. If it fails (attacker dies) the knight still checks and
            // rook g8 + bishop f4 cover every flight square: mate. Codex's scenario for the old Forbid rule.
            var r = new RuleSet { CheckEscapeRule = CheckEscapeRule.MustMoveAgain, FailedAttackOutcome = FailedAttackOutcome.AttackerDies, RiskyCapturePolicy = RiskyCapturePolicy.WarnMate };
            var m = NewMatch("k5r1/8/8/8/5b2/8/5n2/5R1K w - - 0 1", r);
            Assert.IsNotNull(m.RiskWarning(M(m, "f1f2")));
        }

        [Test]
        public void WarnMate_AfterCheckingFailure_OpponentMovesThenAttackerEscapes()
        {
            var m = NewMatch(RelocationChecks, WarnMate);
            m.Play(M(m, "f3d4"), DuelVerdict.Fail);
            Assert.AreEqual(Side.Black, m.Position.SideToMove);
            Assert.IsFalse(m.LegalMoves.Any(x => x.To == Squares.H1), "the king is never captured");
            m.Play(M(m, "a8b8"));
            Assert.IsTrue(m.Status.InCheck);
            Assert.IsFalse(m.Status.IsOver);
            Assert.IsTrue(Has(m, "h1g1"));
        }

        [Test]
        public void WarnMate_WorstCasePromotionMate()
        {
            // Failed Rxa2: the pawn promotes on a1. Kb3 could escape a check, so under WarnMate this is allowed.
            Assert.IsTrue(Has(NewMatch("7k/8/8/8/8/1K6/p7/R7 w - - 0 1", WarnMate), "a1a2"));
        }

        [Test]
        public void Allow_RiskyCaptureIsLegal_OpponentMovesThenAttackerMustEscape()
        {
            var m = NewMatch(RelocationChecks, new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.Allow });
            Assert.IsTrue(Has(m, "f3d4"));
            m.Play(M(m, "f3d4"), DuelVerdict.Fail);

            // Black to move while the white king is attacked: black makes an ordinary move, king capture is impossible.
            Assert.AreEqual(Side.Black, m.Position.SideToMove);
            Assert.IsFalse(m.Status.IsOver);
            Assert.IsFalse(m.LegalMoves.Any(x => x.To == Squares.H1));
            m.Play(M(m, "a8b8"));

            // White must now get out of check.
            Assert.IsTrue(m.Status.InCheck);
            foreach (Move x in m.LegalMoves)
            {
                var after = m.Position.Clone();
                after.MakeMove(x);
                Assert.IsFalse(Attacks.InCheck(after, Side.White), x.ToUci());
            }
        }

        [Test]
        public void Allow_NoEscapeAfterOpponentMove_IsCheckmate()
        {
            // Failed Rf1xf8 relocates the black rook to f1: back-rank check on Kh1. Forbid rejects the capture,
            // Allow permits it; after any black move white cannot escape.
            const string fen = "k4r2/8/8/8/8/8/6PP/5R1K w - - 0 1";
            Assert.IsFalse(Has(NewMatch(fen, new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.ForbidCheck }), "f1f8"));

            var m = NewMatch(fen, new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.Allow });
            m.Play(M(m, "f1f8"), DuelVerdict.Fail);
            Assert.IsFalse(m.Status.IsOver);
            m.Play(M(m, "a8a7"));
            Assert.AreEqual(GameEndReason.Checkmate, m.Status.Reason);
            Assert.AreEqual(GameResult.BlackWins, m.Status.Result);
        }

        [Test]
        public void R1_AutoSuccess_KingTakesChecker_EvenThoughFailureWouldBeUnsafe()
        {
            // Ke1 in check from Re2. A king bounce would leave the check in place, but AutoSuccess means no duel.
            var m = NewMatch("k7/8/8/8/8/8/4r3/4K3 w - - 0 1", new RuleSet());
            Assert.IsTrue(Has(m, "e1e2"));
            Assert.IsFalse(m.NeedsDuel(M(m, "e1e2")));
        }

        [Test]
        public void R1_AutoSuccess_PlayIgnoresFailVerdict()
        {
            var m = NewMatch("k7/8/8/8/8/8/4r3/4K1N1 w - - 0 1", new RuleSet());
            var t = m.Play(M(m, "g1e2"), DuelVerdict.Fail);
            Assert.IsFalse(t.HadDuel);
            Assert.AreEqual(DuelVerdict.Success, t.Verdict);
            Assert.IsTrue(m.Position[Squares.Parse("e2")].Is(Side.White, PieceType.Knight));
        }

        [Test]
        public void R1_MustMoveAgain_FailRetries_ExclusionsAccumulate()
        {
            var r = new RuleSet { CheckEscapeRule = CheckEscapeRule.MustMoveAgain, FailedAttackOutcome = FailedAttackOutcome.Bounce };
            var m = NewMatch("k7/8/8/8/8/8/4r3/4K1N1 w - - 0 1", r);
            Assert.IsTrue(m.NeedsDuel(M(m, "g1e2")));

            var t1 = m.Play(M(m, "g1e2"), DuelVerdict.Fail);
            Assert.IsFalse(t1.TurnPassed);
            Assert.AreEqual(Side.White, m.Position.SideToMove);
            Assert.IsTrue(m.IsRetry);
            Assert.IsFalse(Has(m, "g1e2"));
            Assert.IsTrue(Has(m, "e1e2"));

            m.Play(M(m, "e1e2"), DuelVerdict.Fail);
            Assert.AreEqual(Side.White, m.Position.SideToMove);
            Assert.IsFalse(Has(m, "g1e2"));
            Assert.IsFalse(Has(m, "e1e2"));

            var t3 = m.Play(M(m, "e1d1"));
            Assert.IsTrue(t3.TurnPassed);
            Assert.AreEqual(Side.Black, m.Position.SideToMove);
            Assert.IsFalse(m.IsRetry);
        }

        [Test]
        public void R1_MustMoveAgain_NoMovesLeft_IsCheckmate()
        {
            // Only legal move is Nd3xe1; it bounces and cannot be repeated.
            var r = new RuleSet { CheckEscapeRule = CheckEscapeRule.MustMoveAgain, FailedAttackOutcome = FailedAttackOutcome.Bounce };
            var m = NewMatch("k7/8/8/8/8/3N4/6PP/4r2K w - - 0 1", r);
            CollectionAssert.AreEqual(new[] { "d3e1" }, m.LegalMoves.Select(x => x.ToUci()).ToArray());
            m.Play(M(m, "d3e1"), DuelVerdict.Fail);
            Assert.AreEqual(GameEndReason.Checkmate, m.Status.Reason);
            Assert.AreEqual(GameResult.BlackWins, m.Status.Result);
        }

        [Test]
        public void R4_FailedPromotionCapture_CannotBeRetriedWithAnotherPiece()
        {
            var r = new RuleSet { CheckEscapeRule = CheckEscapeRule.MustMoveAgain, FailedAttackOutcome = FailedAttackOutcome.Bounce };
            var m = NewMatch("k6r/6P1/8/8/8/8/8/7K w - - 0 1", r);
            Assert.AreEqual(4, m.LegalMoves.Count(x => x.From == Squares.Parse("g7") && x.To == Squares.H8));
            m.Play(M(m, "g7h8q"), DuelVerdict.Fail);
            Assert.IsFalse(m.LegalMoves.Any(x => x.From == Squares.Parse("g7") && x.To == Squares.H8));
        }

        [Test]
        public void EpForbiddenByDuelRules_NotPartOfRepetitionKey()
        {
            // exd6 e.p. is classically legal, but a failure puts the black pawn on e5, checking Kd4: Forbid rejects it.
            var m = NewMatch("k7/8/8/3pP3/3K4/8/8/8 w - d6 0 1", new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.ForbidCheck });
            Assert.IsFalse(m.LegalMoves.Any(x => x.IsEnPassant));
            Assert.AreEqual(Squares.None, m.Position.EpSquare);
            for (int i = 0; i < 2; i++)
            {
                m.Play(M(m, "d4c3"));
                m.Play(M(m, "a8b8"));
                m.Play(M(m, "c3d4"));
                m.Play(M(m, "b8a8"));
            }
            Assert.AreEqual(GameEndReason.ThreefoldRepetition, m.Status.Reason);
        }

        [Test]
        public void R1_MustMoveAgain_IgnoresForbidInCheck()
        {
            // Ke1 in check from Re2; a king bounce would leave the check. Under MustMoveAgain it is still legal (a retry follows).
            var r = new RuleSet { CheckEscapeRule = CheckEscapeRule.MustMoveAgain };
            var m = NewMatch("k7/8/8/8/8/8/4r3/4K3 w - - 0 1", r);
            Assert.IsTrue(Has(m, "e1e2"));
            Assert.IsTrue(m.NeedsDuel(M(m, "e1e2")));
        }

        [Test]
        public void R2_ForbidCheck_WorstCaseOverDefenderPromotionChoices()
        {
            // Failed Rxa2 lets the pawn promote on a1. Queen/rook/bishop there don't check Kb3, but a knight does.
            const string fen = "7k/8/8/8/8/1K6/p7/R7 w - - 0 1";
            Assert.IsFalse(Has(NewMatch(fen, new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.ForbidCheck }), "a1a2"));
            Assert.IsTrue(Has(NewMatch(fen, new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.Allow }), "a1a2"));
            Assert.IsTrue(Has(NewMatch(fen, new RuleSet { FailedAttackOutcome = FailedAttackOutcome.Bounce }), "a1a2"));
        }

        [Test]
        public void Bounce_RepeatedAttempts_ReachThreefold()
        {
            var r = new RuleSet { FailedAttackOutcome = FailedAttackOutcome.Bounce };
            var m = NewMatch("k7/8/8/8/3n4/8/4N3/K7 w - - 0 1", r);
            for (int i = 0; i < 2; i++)
            {
                m.Play(M(m, "e2d4"), DuelVerdict.Fail);
                m.Play(M(m, "d4e2"), DuelVerdict.Fail);
            }
            Assert.AreEqual(3, m.RepetitionCount);
            Assert.AreEqual(GameEndReason.ThreefoldRepetition, m.Status.Reason);
        }

        [Test]
        public void Bounce_SamePlacementOtherSideToMove_IsADifferentPosition()
        {
            var r = new RuleSet { FailedAttackOutcome = FailedAttackOutcome.Bounce };
            var m = NewMatch("k7/8/8/8/3n4/8/4N3/K7 w - - 0 1", r);
            ulong start = m.Position.Hash;
            var t = m.Play(M(m, "e2d4"), DuelVerdict.Fail);
            Assert.AreNotEqual(start, t.HashAfter);
            Assert.AreEqual(1, m.RepetitionCount);
        }

        [TestCase("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1", 3, 8902)]
        [TestCase("r3k2r/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R3K2R w KQkq - 0 1", 3, 97862)]
        public void Perft_WithDuelsDisabled_MatchesReference(string fen, int depth, long expected)
        {
            Assert.AreEqual(expected, Perft.Count(Fen.Parse(fen), depth, new RuleSet { DuelsEnabled = false }));
        }

        [Test]
        public void MateWarning_MustMoveAgain_FailedOnlyEscapeIsExcluded()
        {
            // Rxf2 is the only way out of the knight's check; a bounce excludes it and leaves white mated.
            var r = new RuleSet { CheckEscapeRule = CheckEscapeRule.MustMoveAgain, FailedAttackOutcome = FailedAttackOutcome.Bounce, MiniGameId = WheelResolver.IdValue, RiskyCapturePolicy = RiskyCapturePolicy.WarnMate };
            var m = new Match(r, Fen.Parse("k5r1/8/8/8/5b2/8/5n2/5R1K w - - 0 1"));
            Move rxf2 = m.LegalMoves.Single(x => x.ToUci() == "f1f2");
            Assert.IsNotNull(m.RiskWarning(rxf2));
        }
    }
}
