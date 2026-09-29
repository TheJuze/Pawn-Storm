using System.Linq;
using NUnit.Framework;

namespace PawnStorm.Core.Tests
{
    /// <summary>Failed-attack outcomes and every special case of WinnerTakesSquare (spec "WinnerTakesSquare special cases").</summary>
    public class DuelOutcomeTests
    {
        static Match NewMatch(string fen, RuleSet r = null) => new Match(r ?? new RuleSet(), Fen.Parse(fen));

        static Move M(Match match, string uci) => match.LegalMoves.Single(m => m.ToUci() == uci);

        static Piece At(Match match, string sq) => match.Position[Squares.Parse(sq)];

        static RuleSet With(FailedAttackOutcome o) => new RuleSet { FailedAttackOutcome = o };

        const string KnightPawn = "4k3/8/8/3p4/8/4N3/8/4K3 w - - 30 40";

        [Test]
        public void Success_AttackerTakesSquare()
        {
            var m = NewMatch(KnightPawn);
            var t = m.Play(M(m, "e3d5"), DuelVerdict.Success);
            Assert.IsTrue(t.HadDuel);
            Assert.IsTrue(At(m, "d5").Is(Side.White, PieceType.Knight));
            Assert.IsTrue(At(m, "e3").IsNone);
        }

        [Test]
        public void WinnerTakesSquare_DefenderMovesToAttackerSquare()
        {
            var m = NewMatch(KnightPawn);
            var t = m.Play(M(m, "e3d5"), DuelVerdict.Fail);
            Assert.AreEqual(FailResult.DefenderTookSquare, t.Failure.Result);
            Assert.AreEqual(Squares.Parse("e3"), t.Failure.DefenderTo);
            Assert.IsTrue(At(m, "e3").Is(Side.Black, PieceType.Pawn));
            Assert.IsTrue(At(m, "d5").IsNone);
            Assert.AreEqual(Side.Black, m.Position.SideToMove);
        }

        [Test]
        public void Bounce_NothingMovesTurnSpent()
        {
            var m = NewMatch(KnightPawn, With(FailedAttackOutcome.Bounce));
            var t = m.Play(M(m, "e3d5"), DuelVerdict.Fail);
            Assert.AreEqual(FailResult.Bounced, t.Failure.Result);
            Assert.IsTrue(At(m, "e3").Is(Side.White, PieceType.Knight));
            Assert.IsTrue(At(m, "d5").Is(Side.Black, PieceType.Pawn));
            Assert.AreEqual(Side.Black, m.Position.SideToMove);
        }

        [Test]
        public void AttackerDies_DefenderStays()
        {
            var m = NewMatch(KnightPawn, With(FailedAttackOutcome.AttackerDies));
            var t = m.Play(M(m, "e3d5"), DuelVerdict.Fail);
            Assert.AreEqual(FailResult.AttackerDied, t.Failure.Result);
            Assert.IsTrue(At(m, "e3").IsNone);
            Assert.IsTrue(At(m, "d5").Is(Side.Black, PieceType.Pawn));
        }

        [Test]
        public void Wounded_LosesOnePower_DownToOne()
        {
            var r = With(FailedAttackOutcome.Wounded);
            var pos = Fen.Parse(KnightPawn);
            var move = new Move(Squares.Parse("e3"), Squares.Parse("d5"), MoveFlags.Capture);

            Assert.IsTrue(DuelApplier.ApplyFailure(pos, move, r, PieceType.Queen, false).WoundApplied);
            Assert.AreEqual(2f, r.Power(pos[Squares.Parse("e3")]));
            Assert.IsTrue(DuelApplier.ApplyFailure(pos, move, r, PieceType.Queen, false).WoundApplied);
            Assert.AreEqual(1f, r.Power(pos[Squares.Parse("e3")]));
            var third = DuelApplier.ApplyFailure(pos, move, r, PieceType.Queen, false);
            Assert.AreEqual(FailResult.AttackerWounded, third.Result);
            Assert.IsFalse(third.WoundApplied);
            Assert.AreEqual(1f, r.Power(pos[Squares.Parse("e3")]));
            Assert.IsTrue(pos[Squares.Parse("d5")].Is(Side.Black, PieceType.Pawn));
        }

        [Test]
        public void Wounded_PawnStaysAtPowerOne()
        {
            var r = With(FailedAttackOutcome.Wounded);
            var pos = Fen.Parse("4k3/8/8/3p4/4P3/8/8/4K3 w - - 0 1");
            var rep = DuelApplier.ApplyFailure(pos, new Move(Squares.Parse("e4"), Squares.Parse("d5"), MoveFlags.Capture), r, PieceType.Queen, true);
            Assert.IsFalse(rep.WoundApplied);
            Assert.AreEqual(0, pos[Squares.Parse("e4")].Wounds);
        }

        [Test]
        public void Case1_PinnedDefenderStays_AttackerStillDies()
        {
            // Black Be7 is pinned to Ke8 by Re1; moving it to c6 would open the e-file.
            var m = NewMatch("4k3/4b3/2N5/8/8/8/8/K3R3 w - - 0 1");
            var t = m.Play(M(m, "c6e7"), DuelVerdict.Fail);
            Assert.AreEqual(FailResult.DefenderPinnedStayed, t.Failure.Result);
            Assert.IsTrue(At(m, "e7").Is(Side.Black, PieceType.Bishop));
            Assert.IsTrue(At(m, "c6").IsNone);
        }

        [Test]
        public void Case1_PinnedDefender_OneLineClosesAnotherOpens_StillStays()
        {
            // After Na4 dies, Ra1 checks Ka7. Rc5 -> a4 would block that but open Be3's diagonal: a new attacker, so it stays.
            var m = NewMatch("8/k7/8/2r5/N7/4B3/8/R6K w - - 0 1");
            var t = m.Play(M(m, "a4c5"), DuelVerdict.Fail);
            Assert.AreEqual(FailResult.DefenderPinnedStayed, t.Failure.Result);
            Assert.IsTrue(At(m, "c5").Is(Side.Black, PieceType.Rook));
            Assert.IsTrue(At(m, "a4").IsNone);
        }

        [Test]
        public void Case2_DefenderPawnPromotes_OwnerChooses()
        {
            var m = NewMatch("4k3/8/8/8/8/6K1/p7/R7 w - - 0 1");
            Move rxa2 = M(m, "a1a2");
            Assert.IsTrue(m.DefenderWouldPromote(rxa2));
            var t = m.Play(rxa2, DuelVerdict.Fail, PieceType.Knight);
            Assert.AreEqual(PieceType.Knight, t.Failure.DefenderPromotion);
            Assert.IsTrue(At(m, "a1").Is(Side.Black, PieceType.Knight));
            Assert.IsTrue(At(m, "a2").IsNone);
        }

        [Test]
        public void Case2_NoPromotionChoice_DefaultsToQueen()
        {
            var m = NewMatch("4k3/8/8/8/8/6K1/p7/R7 w - - 0 1");
            m.Play(M(m, "a1a2"), DuelVerdict.Fail, PieceType.None);
            Assert.IsTrue(At(m, "a1").Is(Side.Black, PieceType.Queen));
        }

        [Test]
        public void Case3_PawnPushedToOwnFirstRank_MovesOneSquare()
        {
            var m = NewMatch("4k3/8/8/8/8/7K/3P4/3r4 b - - 0 1");
            m.Play(M(m, "d1d2"), DuelVerdict.Fail);
            Assert.IsTrue(At(m, "d1").Is(Side.White, PieceType.Pawn));
            var pawnMoves = m.LegalMoves.Where(x => x.From == Squares.D1).Select(x => x.ToUci()).ToList();
            CollectionAssert.AreEquivalent(new[] { "d1d2" }, pawnMoves);
        }

        const string CastleFen = "r3k2r/8/8/n7/8/8/1B6/R3K2R w KQkq - 0 1";

        [Test]
        public void Case4_DisplacedRookLosesCastling()
        {
            var m = NewMatch(CastleFen);
            m.Play(M(m, "b2h8"), DuelVerdict.Fail);
            Assert.IsTrue(At(m, "b2").Is(Side.Black, PieceType.Rook));
            Assert.AreEqual(CastlingRights.WhiteKing | CastlingRights.WhiteQueen | CastlingRights.BlackQueen, m.Position.Castling);
        }

        [Test]
        public void Case4_DeadRookLosesCastling()
        {
            var m = NewMatch(CastleFen);
            m.Play(M(m, "a1a5"), DuelVerdict.Fail);
            Assert.IsTrue(At(m, "a1").Is(Side.Black, PieceType.Knight));
            Assert.AreEqual(CastlingRights.WhiteKing | CastlingRights.BlackKing | CastlingRights.BlackQueen, m.Position.Castling);
        }

        [TestCase(FailedAttackOutcome.WinnerTakesSquare)]
        [TestCase(FailedAttackOutcome.AttackerDies)]
        [TestCase(FailedAttackOutcome.Wounded)]
        [TestCase(FailedAttackOutcome.Bounce)]
        public void Case5_KingFailedAttack_AlwaysBounces(FailedAttackOutcome o)
        {
            var m = NewMatch("4k3/p7/8/8/8/8/4n3/4K3 w - - 0 1", With(o)); // pawn: K+N v K would be a dead draw
            var t = m.Play(M(m, "e1e2"), DuelVerdict.Fail);
            Assert.AreEqual(FailResult.KingBounced, t.Failure.Result);
            Assert.IsTrue(At(m, "e1").Is(Side.White, PieceType.King));
            Assert.AreEqual(0, At(m, "e1").Wounds);
            Assert.IsTrue(At(m, "e2").Is(Side.Black, PieceType.Knight));
            Assert.AreEqual(Side.Black, m.Position.SideToMove);
        }

        [Test]
        public void King_CannotCaptureDefendedPiece()
        {
            var m = NewMatch("4k3/8/8/8/8/3p4/4n3/4K3 w - - 0 1");
            Assert.IsFalse(m.LegalMoves.Any(x => x.ToUci() == "e1e2"));
        }

        [Test]
        public void Case6_EnPassantFail_DefenderTakesCapturerStartSquare()
        {
            var m = NewMatch("4k3/8/8/3pP3/8/8/8/4K3 w - d6 0 2");
            var t = m.Play(M(m, "e5d6"), DuelVerdict.Fail);
            Assert.AreEqual(Squares.Parse("e5"), t.Failure.DefenderTo);
            Assert.IsTrue(At(m, "e5").Is(Side.Black, PieceType.Pawn));
            Assert.IsTrue(At(m, "d5").IsNone);
            Assert.IsTrue(At(m, "d6").IsNone);
        }

        [TestCase(FailedAttackOutcome.WinnerTakesSquare)]
        [TestCase(FailedAttackOutcome.Bounce)]
        [TestCase(FailedAttackOutcome.AttackerDies)]
        [TestCase(FailedAttackOutcome.Wounded)]
        public void Case7_AnyCaptureAttemptResetsFiftyMoveCounter(FailedAttackOutcome o)
        {
            var m = NewMatch(KnightPawn, With(o));
            m.Play(M(m, "e3d5"), DuelVerdict.Fail);
            Assert.AreEqual(0, m.Position.HalfmoveClock);
        }

        [Test]
        public void QuietMove_IncrementsFiftyMoveCounter()
        {
            var m = NewMatch(KnightPawn);
            m.Play(M(m, "e1d1"));
            Assert.AreEqual(31, m.Position.HalfmoveClock);
        }

        const string KnightPawnMore = "4k3/p7/8/3p4/8/4N3/P7/4K3 w - - 0 1";

        [Test]
        public void Draw_BothPiecesDie_TurnPasses()
        {
            var m = NewMatch(KnightPawnMore);
            var t = m.Play(M(m, "e3d5"), DuelVerdict.Draw);
            Assert.AreEqual(DuelVerdict.Draw, t.Verdict);
            Assert.AreEqual(FailResult.BothDestroyed, t.Failure.Result);
            Assert.IsTrue(At(m, "e3").IsNone);
            Assert.IsTrue(At(m, "d5").IsNone);
            Assert.IsTrue(t.TurnPassed);
            Assert.AreEqual(Side.Black, m.Position.SideToMove);
            Assert.AreEqual(0, m.Position.HalfmoveClock);
        }

        [Test]
        public void Draw_KingNeverDies_TreatedAsFailedAttack()
        {
            var m = NewMatch("4k3/p7/8/8/8/8/4p3/4K3 w - - 0 1"); // e2 pawn gives no check: a real duel
            var t = m.Play(M(m, "e1e2"), DuelVerdict.Draw);
            Assert.AreEqual(DuelVerdict.Fail, t.Verdict);
            Assert.AreEqual(FailResult.KingBounced, t.Failure.Result);
            Assert.IsTrue(At(m, "e1").Is(Side.White, PieceType.King));
        }

        [Test]
        public void Draw_NotationMaterialAndPgn()
        {
            var g = new GameRecord(new RuleSet(), Fen.Parse(KnightPawnMore));
            PlyRecord p = g.Play(g.Match.LegalMoves.Single(x => x.ToUci() == "e3d5"), DuelVerdict.Draw, PieceType.Queen, 0.75f, null, 1f / 6f);
            Assert.AreEqual("Nxd5 ½75% ††", p.Notation);
            CollectionAssert.AreEquivalent(new[] { PieceType.Pawn }, MaterialBalance.CapturedBy(g.Turns, Side.White));
            CollectionAssert.AreEquivalent(new[] { PieceType.Knight }, MaterialBalance.CapturedBy(g.Turns, Side.Black));
            StringAssert.Contains("tie, both-die", Pgn.DuelComment(p));
            Assert.AreEqual(1f / 6f, p.Odds.Draw, 1e-6f);
        }

        // Rook e4 shields its king from the e8 rook; a tie removes it together with the knight.
        const string TieOpensFile = "k3r3/4n3/8/8/4R3/8/8/4K3 w - - 0 1";

        [Test]
        public void ForbidCheck_TieThatExposesKing_IllegalOnlyWhenTiesPossible()
        {
            var dice = new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.ForbidCheck };
            var wheel = new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.ForbidCheck, MiniGameId = WheelResolver.IdValue };
            Assert.IsFalse(NewMatch(TieOpensFile, dice).LegalMoves.Any(x => x.ToUci() == "e4e7"));
            Assert.IsTrue(NewMatch(TieOpensFile, wheel).LegalMoves.Any(x => x.ToUci() == "e4e7"));
            StringAssert.Contains("tie_destroyed", MsgTestUtil.Flat(LegalityExplainer.WhyIllegal(Fen.Parse(TieOpensFile),
                new Move(Squares.Parse("e4"), Squares.Parse("e7"), MoveFlags.Capture), dice)));
        }
    }
}
