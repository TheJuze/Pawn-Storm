using System.Collections.Generic;
using NUnit.Framework;

namespace PawnStorm.Core.Tests
{
    public class StatusTests
    {
        static GameStatus Eval(string fen, int repetitions = 1)
        {
            var pos = Fen.Parse(fen);
            var moves = new List<Move>();
            MoveGenerator.GenerateLegalClassic(pos, moves);
            return StatusEvaluator.Evaluate(pos, moves.Count, repetitions);
        }

        [Test]
        public void FoolsMate_IsCheckmate()
        {
            var s = Eval("rnb1kbnr/pppp1ppp/8/4p3/6Pq/5P2/PPPPP2P/RNBQKBNR w KQkq - 1 3");
            Assert.AreEqual(GameResult.BlackWins, s.Result);
            Assert.AreEqual(GameEndReason.Checkmate, s.Reason);
        }

        [Test]
        public void Stalemate()
        {
            var s = Eval("7k/5Q2/6K1/8/8/8/8/8 b - - 0 1");
            Assert.AreEqual(GameResult.Draw, s.Result);
            Assert.AreEqual(GameEndReason.Stalemate, s.Reason);
        }

        [Test]
        public void Check_IsReported()
        {
            var c =Eval("4k3/8/8/8/8/8/8/4R1K1 b - - 0 1");
            Assert.IsTrue(c.InCheck);
            Assert.IsFalse(c.IsOver);
        }

        [TestCase("4k3/8/8/8/8/8/8/4K3 w - - 0 1", true)]
        [TestCase("4k3/8/8/8/8/8/8/4KN2 w - - 0 1", true)]
        [TestCase("4k3/8/8/8/8/8/8/4KB2 w - - 0 1", true)]
        [TestCase("4kb2/8/8/8/8/8/8/2B1K3 w - - 0 1", true)]   // f8 dark, c1 dark
        [TestCase("4k1b1/8/8/8/8/8/8/2B1K3 w - - 0 1", false)] // g8 light, c1 dark
        [TestCase("4k3/8/8/8/8/8/8/3NKN2 w - - 0 1", false)]
        [TestCase("4k3/8/8/8/8/8/8/4KP2 w - - 0 1", false)]
        [TestCase("4kn2/8/8/8/8/8/8/4KB2 w - - 0 1", false)]
        public void InsufficientMaterial(string fen, bool expected)
        {
            Assert.AreEqual(expected, StatusEvaluator.IsInsufficientMaterial(Fen.Parse(fen)));
        }

        [Test]
        public void FiftyMoveRule_At100Halfmoves()
        {
            Assert.IsFalse(Eval("4k3/8/8/8/8/8/8/R3K3 w - - 99 80").IsOver);
            var s = Eval("4k3/8/8/8/8/8/8/R3K3 w - - 100 80");
            Assert.AreEqual(GameEndReason.FiftyMoveRule, s.Reason);
        }

        [Test]
        public void Checkmate_BeatsFiftyMoveRule()
        {
            var s = Eval("R3k3/8/4K3/8/8/8/8/8 b - - 100 80");
            Assert.AreEqual(GameEndReason.Checkmate, s.Reason);
        }

        [Test]
        public void ThreefoldRepetition_FromCount()
        {
            Assert.AreEqual(GameEndReason.ThreefoldRepetition, Eval("4k3/8/8/8/8/8/8/R3K3 w - - 4 10", 3).Reason);
            Assert.IsFalse(Eval("4k3/8/8/8/8/8/8/R3K3 w - - 4 10", 2).IsOver);
        }

        [Test]
        public void HasOnlyKing()
        {
            var pos = Fen.Parse("4k3/8/8/8/8/8/8/R3K3 w - - 0 1");
            Assert.IsTrue(StatusEvaluator.HasOnlyKing(pos, Side.Black));
            Assert.IsFalse(StatusEvaluator.HasOnlyKing(pos, Side.White));
        }
    }
}
