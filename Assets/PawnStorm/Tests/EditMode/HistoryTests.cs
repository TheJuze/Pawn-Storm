using System.Linq;
using NUnit.Framework;

namespace PawnStorm.Core.Tests
{
    /// <summary>SAN with duel marks, PGN export, material, takeback and the duel ledger.</summary>
    public class HistoryTests
    {
        static GameRecord New(string fen = null, RuleSet r = null) =>
            new GameRecord(r ?? new RuleSet(), fen != null ? Fen.Parse(fen) : null);

        static Move M(GameRecord g, string uci) => g.Match.LegalMoves.Single(m => m.ToUci() == uci);

        static PlyRecord Play(GameRecord g, string uci, DuelVerdict v = DuelVerdict.Success, float? chance = null) =>
            g.Play(M(g, uci), v, PieceType.Queen, chance);

        [Test]
        public void San_Basics()
        {
            var g = New();
            Assert.AreEqual("e4", Play(g, "e2e4").San);
            Assert.AreEqual("d5", Play(g, "d7d5").San);
            Assert.AreEqual("exd5", Play(g, "e4d5").San);
            Assert.AreEqual("Nf6", Play(g, "g8f6").San);
            Assert.AreEqual("Bb5+", Play(g, "f1b5").San);
        }

        [Test]
        public void San_Checkmate()
        {
            var g = New();
            Play(g, "f2f3"); Play(g, "e7e5"); Play(g, "g2g4");
            Assert.AreEqual("Qh4#", Play(g, "d8h4").San);
        }

        [Test]
        public void San_CastlingAndPromotion()
        {
            var g = New("4k3/1P6/8/8/8/8/8/R3K2R w KQ - 0 1");
            Assert.AreEqual("O-O-O", Play(g, "e1c1").San);
            Play(g, "e8f7"); // d7 is covered by the castled rook
            Assert.AreEqual("b8=Q", g.Play(g.Match.LegalMoves.Single(m => m.ToUci() == "b7b8q")).San);
        }

        [Test]
        public void San_Disambiguation()
        {
            var files = New("4k3/8/8/8/8/5N2/8/1N2K3 w - - 0 1");
            Assert.AreEqual("Nbd2", Play(files, "b1d2").San);

            var ranks = New("4k3/8/8/R7/8/8/8/R3K3 w - - 0 1");
            Assert.AreEqual("R1a3", Play(ranks, "a1a3").San);
        }

        const string KnightPawn = "4k3/8/8/3p4/8/4N3/8/4K3 w - - 0 1";

        [TestCase(FailedAttackOutcome.WinnerTakesSquare, "Nxd5 ✗43% ⇄e3")]
        [TestCase(FailedAttackOutcome.Bounce, "Nxd5 ✗43% ↩")]
        [TestCase(FailedAttackOutcome.AttackerDies, "Nxd5 ✗43% †")]
        [TestCase(FailedAttackOutcome.Wounded, "Nxd5 ✗43% ⚕")]
        public void Notation_FailMarks(FailedAttackOutcome o, string expected)
        {
            var g = New(KnightPawn, new RuleSet { FailedAttackOutcome = o });
            Assert.AreEqual(expected, Play(g, "e3d5", DuelVerdict.Fail, 0.43f).Notation);
        }

        [Test]
        public void Notation_SuccessMark_UsesBreakdownChanceByDefault()
        {
            var g = New(KnightPawn);
            Assert.AreEqual("Nxd5 ✓57%", Play(g, "e3d5").Notation);
        }

        [Test]
        public void Notation_DefenderPromotion()
        {
            var g = New("4k3/8/8/8/8/6K1/p7/R7 w - - 0 1");
            var ply = g.Play(M(g, "a1a2"), DuelVerdict.Fail, PieceType.Knight, 0.5f);
            Assert.AreEqual("Rxa2 ✗50% ⇄a1=N", ply.Notation);
        }

        [Test]
        public void Notation_RetryTurnIsOneHalfMove()
        {
            var r = new RuleSet { CheckEscapeRule = CheckEscapeRule.MustMoveAgain, FailedAttackOutcome = FailedAttackOutcome.Bounce };
            var g = New("k7/8/8/8/8/8/4r3/4K1N1 w - - 0 1", r);
            Play(g, "g1e2", DuelVerdict.Fail, 0.4f);
            Play(g, "e1d1");
            Assert.AreEqual(1, g.Turns.Count);
            Assert.IsTrue(g.Turns[0].Completed);
            Assert.AreEqual("Nxe2 ✗40% ↩, Kd1", g.Turns[0].Notation);
        }

        [Test]
        public void Pgn_HeadersRulesAndDuelComments()
        {
            var g = New(KnightPawn);
            Play(g, "e3d5", DuelVerdict.Fail, 0.43f);
            Play(g, "e8d7");
            string pgn = Pgn.Write(g, new PgnInfo { White = "Alice", Black = "Bob", TimeControl = TimeControl.Minutes(5, 2) });

            StringAssert.Contains("[Variant \"Chanchess\"]", pgn);
            StringAssert.Contains("[White \"Alice\"]", pgn);
            StringAssert.Contains("[TimeControl \"300+2\"]", pgn);
            StringAssert.Contains("[SetUp \"1\"]", pgn);
            StringAssert.Contains("[FEN \"" + KnightPawn + "\"]", pgn);
            StringAssert.Contains("[PS_FailedAttackOutcome \"WinnerTakesSquare\"]", pgn);
            StringAssert.Contains("[PS_UnderdogK \"0.5\"]", pgn);
            StringAssert.Contains("[Result \"*\"]", pgn);
            StringAssert.Contains("1. Nxd5 {duel: 43% fail, winner-takes e3 [%odds 0.43,0] [%fen 4k3/8/8/8/8/4p3/8/4K3 b - - 0 1]} 1... Kd7 *", pgn.Replace("\n", " "));
        }

        [Test]
        public void Pgn_StandardStart_NoFenTag_ResultAndTermination()
        {
            var g = New();
            Play(g, "f2f3"); Play(g, "e7e5"); Play(g, "g2g4"); Play(g, "d8h4");
            string pgn = Pgn.Write(g);
            StringAssert.DoesNotContain("[FEN", pgn);
            StringAssert.Contains("[Result \"0-1\"]", pgn);
            StringAssert.Contains("[Termination \"normal\"]", pgn);
            StringAssert.Contains("1. f3 e5 2. g4 Qh4# 0-1", pgn);
        }

        [Test]
        public void Pgn_AbortedGame_HasNoScore()
        {
            var g = New();
            Play(g, "e2e4");
            g.Finish(GameStatus.Draw(GameEndReason.Aborted));
            string pgn = Pgn.Write(g);
            StringAssert.Contains("[Result \"*\"]", pgn);
            StringAssert.Contains("[Termination \"abandoned\"]", pgn);
            StringAssert.Contains("1. e4 *", pgn);
        }

        [Test]
        public void Material_StartIsEqual_CaptureShowsAdvantage()
        {
            var r = new RuleSet();
            var g = New(KnightPawn);
            Assert.AreEqual(3f, MaterialBalance.Sum(g.Match.Position, Side.White, r));
            Assert.AreEqual(2f, MaterialBalance.Advantage(g.Match.Position, Side.White, r));
            Play(g, "e3d5");
            Assert.AreEqual("+3", MaterialBalance.FormatAdvantage(MaterialBalance.Advantage(g.Match.Position, Side.White, r)));
            CollectionAssert.AreEqual(new[] { PieceType.Pawn }, MaterialBalance.CapturedBy(g.Turns, Side.White));
            Assert.AreEqual("", MaterialBalance.FormatAdvantage(MaterialBalance.Advantage(g.Match.Position, Side.Black, r)));
        }

        [Test]
        public void Material_FailedAttackerIsCreditedToDefender()
        {
            var g = New(KnightPawn);
            Play(g, "e3d5", DuelVerdict.Fail);
            CollectionAssert.AreEqual(new[] { PieceType.Knight }, MaterialBalance.CapturedBy(g.Turns, Side.Black));
            Assert.IsEmpty(MaterialBalance.CapturedBy(g.Turns, Side.White));
        }

        [Test]
        public void Material_WoundsCountOnlyWhenEnabled()
        {
            var pos = Fen.Parse("4k3/8/8/8/8/4N3/8/4K3 w - - 0 1 e3:1");
            Assert.AreEqual(3f, MaterialBalance.Sum(pos, Side.White, new RuleSet()));
            Assert.AreEqual(2f, MaterialBalance.Sum(pos, Side.White, new RuleSet { MaterialCountsWounds = true }));
        }

        [Test]
        public void Material_PromotionRecounts()
        {
            var g = New("4k3/1P6/8/8/8/8/8/4K3 w - - 0 1");
            g.Play(g.Match.LegalMoves.Single(m => m.ToUci() == "b7b8q"));
            Assert.AreEqual(9f, MaterialBalance.Sum(g.Match.Position, Side.White, g.Rules));
        }

        [Test]
        public void Material_GroupedPawnsFirst()
        {
            var grouped = MaterialBalance.Grouped(new[] { PieceType.Queen, PieceType.Pawn, PieceType.Knight, PieceType.Pawn });
            CollectionAssert.AreEqual(new[] { (PieceType.Pawn, 2), (PieceType.Knight, 1), (PieceType.Queen, 1) }, grouped);
        }

        [Test]
        public void TakeBack_RestoresPositionAndClocks()
        {
            var g = New();
            var snap = new ClockSnapshot { White = System.TimeSpan.FromSeconds(100), Black = System.TimeSpan.FromSeconds(90), Running = 0 };
            Play(g, "e2e4");
            g.Play(M(g, "e7e5"), clockBefore: snap);
            Play(g, "g1f3");
            string fenAfterE5 = Fen.Write(g.PositionAfter(1));

            Assert.AreEqual(3, g.Turns.Count);
            g.TakeBack(1);
            Assert.AreEqual(fenAfterE5, Fen.Write(g.Match.Position));
            ClockSnapshot? back = g.TakeBack(1);
            Assert.AreEqual(snap.White, back.Value.White);
            Assert.AreEqual(1, g.Turns.Count);
            Assert.AreEqual(Side.Black, g.Match.Position.SideToMove);
        }

        [Test]
        public void TakeBack_ReplaysDuelResults()
        {
            var g = New(KnightPawn);
            Play(g, "e3d5", DuelVerdict.Fail);
            Play(g, "e8d7");
            g.TakeBack(1);
            Assert.IsTrue(g.Match.Position[Squares.Parse("e3")].Is(Side.Black, PieceType.Pawn), "the failed duel is replayed, not rerolled");
        }

        [Test]
        public void Ledger_RemembersDuelForSamePositionAndMove()
        {
            var g = New(KnightPawn);
            ulong hash = g.Match.Position.Hash;
            Move nxd5 = M(g, "e3d5");
            g.Play(nxd5, DuelVerdict.Fail, PieceType.Queen, 0.43f);
            g.TakeBack(1);
            Assert.AreEqual(hash, g.Match.Position.Hash);
            Assert.IsTrue(g.Ledger.TryGet(hash, nxd5, out DuelLedger.Entry e));
            Assert.AreEqual(DuelVerdict.Fail, e.Verdict);
            Assert.AreEqual(0.43f, e.Chance);
        }

        [Test]
        public void TakeBack_ForbidAfterDuelPolicy()
        {
            var g = New(KnightPawn);
            Play(g, "e1d1");
            Assert.IsTrue(g.CanTakeBack(1, TakebackDuelPolicy.ForbidAfterDuel));
            Play(g, "e8e7");
            Play(g, "e3d5", DuelVerdict.Fail);
            Assert.IsFalse(g.CanTakeBack(1, TakebackDuelPolicy.ForbidAfterDuel));
            Assert.IsTrue(g.CanTakeBack(1, TakebackDuelPolicy.ReplayRecorded));
            Assert.IsFalse(g.CanTakeBack(4, TakebackDuelPolicy.ReplayRecorded));
        }

        [Test]
        public void TakeBack_UnfinishedRetryTurn()
        {
            var r = new RuleSet { CheckEscapeRule = CheckEscapeRule.MustMoveAgain, FailedAttackOutcome = FailedAttackOutcome.Bounce };
            var g = New("k7/8/8/8/8/8/4r3/4K1N1 w - - 0 1", r);
            Play(g, "g1e2", DuelVerdict.Fail);
            Assert.IsFalse(g.Turns[0].Completed);
            g.TakeBack(1);
            Assert.AreEqual(0, g.Turns.Count);
            Assert.IsFalse(g.Match.IsRetry);
            Assert.IsTrue(g.Match.LegalMoves.Any(m => m.ToUci() == "g1e2"));
        }

        [Test]
        public void BothSidesMoved_ForAbort()
        {
            var g = New();
            Assert.IsFalse(g.BothSidesMoved);
            Play(g, "e2e4");
            Assert.IsFalse(g.BothSidesMoved);
            Play(g, "e7e5");
            Assert.IsTrue(g.BothSidesMoved);
        }
    }
}
