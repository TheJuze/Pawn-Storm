using System;
using System.Linq;
using NUnit.Framework;

namespace PawnStorm.Core.Tests
{
    public class ClockTests
    {
        static (ChessClock clock, ManualTimeSource time) New(int minutes, int inc)
        {
            var time = new ManualTimeSource();
            return (new ChessClock(TimeControl.Minutes(minutes, inc), time), time);
        }

        [Test]
        public void RunsOnlyTheActiveSide_AndAddsIncrementOnCompletedTurn()
        {
            var (c, t) = New(5, 2);
            Assert.AreEqual(TimeSpan.FromMinutes(5), c.Remaining(Side.White));
            c.Run(Side.White);
            t.AdvanceSeconds(10);
            Assert.AreEqual(TimeSpan.FromSeconds(290), c.Remaining(Side.White));
            Assert.AreEqual(TimeSpan.FromMinutes(5), c.Remaining(Side.Black));

            c.CompleteTurn(Side.White);
            Assert.AreEqual(TimeSpan.FromSeconds(292), c.Remaining(Side.White));
            Assert.AreEqual(Side.Black, c.Running);
            t.AdvanceSeconds(5);
            Assert.AreEqual(TimeSpan.FromSeconds(295), c.Remaining(Side.Black));
        }

        [Test]
        public void Pause_StopsTime_RunResumes()
        {
            var (c, t) = New(5, 0);
            c.Run(Side.White);
            t.AdvanceSeconds(3);
            c.Pause();
            Assert.IsNull(c.Running);
            t.AdvanceSeconds(100);
            Assert.AreEqual(TimeSpan.FromSeconds(297), c.Remaining(Side.White));
            c.Run(Side.Black); // ActorPays: the defender is choosing in a mini-game
            t.AdvanceSeconds(4);
            Assert.AreEqual(TimeSpan.FromSeconds(296), c.Remaining(Side.Black));
            Assert.AreEqual(TimeSpan.FromSeconds(297), c.Remaining(Side.White));
        }

        [Test]
        public void Flag_WhenTimeRunsOut_NoIncrementAfterFlag()
        {
            var (c, t) = New(1, 5);
            c.Run(Side.White);
            t.AdvanceSeconds(61);
            Assert.IsTrue(c.IsFlagged(Side.White));
            Assert.AreEqual(Side.White, c.Flagged);
            Assert.AreEqual(TimeSpan.Zero, c.Remaining(Side.White));
            c.CompleteTurn(Side.White);
            Assert.AreEqual(TimeSpan.Zero, c.Remaining(Side.White));
        }

        [Test]
        public void Unlimited_NeverFlags()
        {
            var time = new ManualTimeSource();
            var c = new ChessClock(TimeControl.Unlimited, time);
            c.Run(Side.White);
            time.AdvanceSeconds(100000);
            Assert.IsNull(c.Flagged);
        }

        [Test]
        public void SnapshotRestore_RollsBack()
        {
            var (c, t) = New(5, 0);
            c.Run(Side.White);
            t.AdvanceSeconds(20);
            ClockSnapshot snap = c.Snapshot();
            c.CompleteTurn(Side.White);
            t.AdvanceSeconds(30);
            c.Restore(snap);
            Assert.AreEqual(TimeSpan.FromSeconds(280), c.Remaining(Side.White));
            Assert.AreEqual(TimeSpan.FromMinutes(5), c.Remaining(Side.Black));
            Assert.AreEqual(Side.White, c.Running);
        }

        [TestCase(300.0, "05:00")]
        [TestCase(65.9, "01:05")]
        [TestCase(1800.0, "30:00")]
        [TestCase(10.0, "00:10")]
        [TestCase(9.47, "00:09.4")]
        [TestCase(0.05, "00:00.0")]
        [TestCase(0.0, "00:00.0")]
        public void Format(double seconds, string expected)
        {
            Assert.AreEqual(expected, ClockFormat.Format(TimeSpan.FromSeconds(seconds)));
        }

        [Test]
        public void LowTime_Under10Seconds()
        {
            Assert.IsTrue(ClockFormat.IsLow(TimeSpan.FromSeconds(9.9)));
            Assert.IsFalse(ClockFormat.IsLow(TimeSpan.FromSeconds(10)));
        }

        [Test]
        public void Presets()
        {
            CollectionAssert.AreEqual(new[] { "1+0", "3+2", "5+0", "10+0", "15+10", "30+0", "∞" },
                TimeControl.Presets.Select(p => p.Name).ToArray());
        }

        [Test]
        public void Timeout_LosesUnlessOpponentHasOnlyKing()
        {
            var pos = Fen.Parse("4k3/8/8/8/8/8/8/R3K3 w - - 0 1");
            Assert.AreEqual(GameResult.WhiteWins, ChessClock.TimeoutStatus(pos, Side.Black).Result);
            var draw = ChessClock.TimeoutStatus(pos, Side.White);
            Assert.AreEqual(GameResult.Draw, draw.Result);
            Assert.AreEqual(GameEndReason.TimeoutVsLoneKing, draw.Reason);
        }
    }
}
