using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace PawnStorm.Core.Tests
{
    public class AiTests
    {
        SynchronizationContext _saved;
        [SetUp] public void SetUp() { _saved = SynchronizationContext.Current; SynchronizationContext.SetSynchronizationContext(null); }
        [TearDown] public void TearDown() => SynchronizationContext.SetSynchronizationContext(_saved);

        static Move Choose(string fen, int depth, RuleSet r = null)
        {
            r ??= new RuleSet();
            var pos = Fen.Parse(fen);
            var ai = new AiPlayer(r, depth, new SeededRandom(1));
            return ai.ChooseMove(pos, LegalMoves.Generate(pos, r));
        }

        [Test]
        public void Evaluation_StartIsBalanced_MaterialCounts()
        {
            var r = new RuleSet();
            Assert.AreEqual(0f, Evaluator.Evaluate(Position.Start(), Side.White, r), 1e-4f);
            var upQueen = Fen.Parse("rnb1kbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1");
            Assert.Greater(Evaluator.Evaluate(upQueen, Side.White, r), 8f);
            Assert.Less(Evaluator.Evaluate(upQueen, Side.Black, r), -8f);
        }

        [Test]
        public void Evaluation_WoundsLowerMaterial()
        {
            var r = new RuleSet();
            var healthy = Fen.Parse("4k3/8/8/8/8/4N3/8/4K3 w - - 0 1");
            var wounded = Fen.Parse("4k3/8/8/8/8/4N3/8/4K3 w - - 0 1 e3:1");
            Assert.AreEqual(1f, Evaluator.Evaluate(healthy, Side.White, r) - Evaluator.Evaluate(wounded, Side.White, r), 1e-4f);
        }

        [TestCase(1)]
        [TestCase(2)]
        public void FindsMateInOne(int depth)
        {
            // Fool's mate: black plays Qh4#.
            Move m = Choose("rnbqkbnr/pppp1ppp/8/4p3/6P1/5P2/PPPPP2P/RNBQKBNR b KQkq - 0 2", depth);
            Assert.AreEqual("d8h4", m.ToUci());
        }

        [Test]
        public void TakesHangingQueenDespiteDuelRisk()
        {
            // A knight takes an undefended queen: A=3+0.5*6=6, D=9 → 7/17 ≈ 41%. (King on a1: a failed capture
            // puts the queen on e3, which must not check the king, or Forbid would make the capture illegal.)
            // Expected gain ≈ 0.41*9 − 0.59*3 > 0, so the capture is worth trying.
            Move m = Choose("4k3/8/8/3q4/8/4N3/8/K7 w - - 0 1", 1);
            Assert.AreEqual("e3d5", m.ToUci());
        }

        [Test]
        public void ChanceNode_IsProbabilityWeightedAverage()
        {
            var r = new RuleSet();
            var pos = Fen.Parse("4k3/p7/8/3p4/8/4N3/P7/4K3 w - - 0 1");
            Move nxd5 = LegalMoves.Generate(pos, r).Single(m => m.ToUci() == "e3d5");
            var ai = new AiPlayer(r, 1, new SeededRandom(1));

            float p = DuelMath.Compute(pos, nxd5, r).Chance;
            var win = pos.Clone(); win.MakeMove(nxd5);
            var lose = pos.Clone(); DuelApplier.ApplyFailure(lose, nxd5, r, PieceType.Queen, true);
            float expected = p * -Evaluator.Evaluate(win, Side.Black, r) + (1 - p) * -Evaluator.Evaluate(lose, Side.Black, r);
            Assert.AreEqual(expected, ai.MoveValue(pos, nxd5, 1), 1e-4f);
        }

        [Test]
        public void Depth1_PrefersMateOverWinningTheQueen()
        {
            // Re8# versus a duel for the queen (Bxc3): the horizon must still recognise mate.
            Move m = Choose("6k1/5ppp/8/8/8/2q5/3B4/4R1K1 w - - 0 1", 1);
            Assert.AreEqual("e1e8", m.ToUci());
        }

        [Test]
        public void Horizon_RecognisesStalemate()
        {
            var r = new RuleSet();
            var pos = Fen.Parse("k7/2K5/8/8/8/8/8/1Q6 w - - 0 1");
            Move qb6 = LegalMoves.Generate(pos, r).Single(x => x.ToUci() == "b1b6");
            Assert.AreEqual(0f, new AiPlayer(r, 1, new SeededRandom(1)).MoveValue(pos, qb6, 1), 1e-4f);
        }

        [Test]
        public void MustMoveAgain_FailedEscapeCannotBeRepeatedInSearch()
        {
            // Only escape is Nxe1; with Bounce + MustMoveAgain a failure leaves no legal move → mate.
            var r = new RuleSet { CheckEscapeRule = CheckEscapeRule.MustMoveAgain, FailedAttackOutcome = FailedAttackOutcome.Bounce };
            var pos = Fen.Parse("k7/8/8/8/8/3N4/6PP/4r2K w - - 0 1");
            Move nxe1 = LegalMoves.Generate(pos, r).Single();
            float p = DuelMath.Compute(pos, nxe1, r).Chance;
            float v = new AiPlayer(r, 1, new SeededRandom(1)).MoveValue(pos, nxe1, 1);
            Assert.Less(v, -(1 - p) * AiPlayer.MateScore + 50f, "failure branch must be scored as mate");
        }

        [Test]
        public void Repetition_FromGameHistory_IsADraw()
        {
            // White is a queen down; Kf1 repeats a position already seen twice → draw (0) beats any other move.
            var r = new RuleSet();
            var pos = Fen.Parse("3qk3/8/8/8/8/8/8/4K3 w - - 0 1");
            var moves = LegalMoves.Generate(pos, r);
            var afterKf1 = pos.Clone();
            afterKf1.MakeMove(moves.Single(x => x.ToUci() == "e1f1"));
            var history = new System.Collections.Generic.Dictionary<ulong, int> { [afterKf1.Hash] = 2 };
            Move m = new AiPlayer(r, 1, new SeededRandom(1)).ChooseMove(pos, moves, default, null, history);
            Assert.AreEqual("e1f1", m.ToUci());
        }

        [Test]
        public void FiftyMoveRule_QuietMoveAt99_IsADraw()
        {
            var r = new RuleSet();
            var pos = Fen.Parse("3qk3/8/8/8/8/8/8/4K3 w - - 99 80");
            Move kf1 = LegalMoves.Generate(pos, r).Single(x => x.ToUci() == "e1f1");
            Assert.AreEqual(0f, new AiPlayer(r, 2, new SeededRandom(1)).MoveValue(pos, kf1, 2), 1e-4f);
        }

        [Test]
        public void RecordedFailedDuel_IsNotRetriedAsAGamble()
        {
            var r = new RuleSet();
            var pos = Fen.Parse("4k3/8/8/3q4/8/4N3/8/K7 w - - 0 1");
            var moves = LegalMoves.Generate(pos, r);
            Move nxd5 = moves.Single(x => x.ToUci() == "e3d5");
            var ledger = new DuelLedger();
            ledger.Record(pos.Hash, nxd5, DuelVerdict.Fail, PieceType.Queen, 0.41f);

            Move withLedger = new AiPlayer(r, 1, new SeededRandom(1)).ChooseMove(pos, moves, default, null, null, ledger);
            Assert.AreNotEqual("e3d5", withLedger.ToUci(), "the recorded failure would replay: knight lost for nothing");

            var reroll = new RuleSet { TakebackDuelPolicy = TakebackDuelPolicy.Reroll };
            Move rerolled = new AiPlayer(reroll, 1, new SeededRandom(1)).ChooseMove(pos, LegalMoves.Generate(pos, reroll), default, null, null, ledger);
            Assert.AreEqual("e3d5", rerolled.ToUci(), "without ReplayRecorded the ledger is ignored");
        }

        [Test]
        public void Odds_FollowMiniGame()
        {
            var resolvers = new IDuelResolver[] { new InstantResolver(), new CardsResolver() };
            var b = DuelMath.FromValues(9, 9, 0, 0, new RuleSet { DefenderUnderdogK = 0f }); // chance 0.5, dice 2×d10 vs d10
            b.AttackerType = PieceType.Queen;
            var cards = VsAISession.OddsFor(new RuleSet { MiniGameId = CardsResolver.IdValue }, resolvers)(b);
            Assert.AreEqual(0.5f, cards.Success, 1e-6f);
            Assert.AreEqual(0f, cards.Draw);
            var instant = VsAISession.OddsFor(new RuleSet(), resolvers)(b);
            Assert.AreEqual(0.615f, instant.Success, 1e-6f); // best of two d10 vs d10
            Assert.AreEqual(0.10f, instant.Draw, 1e-6f);
            var random = VsAISession.OddsFor(new RuleSet { MiniGameMode = MiniGameMode.RandomEachDuel }, resolvers)(b);
            Assert.AreEqual((0.615f + 0.5f) / 2f, random.Success, 1e-6f);
            Assert.AreEqual(0.05f, random.Draw, 1e-6f);
        }

        [Test]
        public void ChoosesOnlyFromCandidates_RespectsExclusions()
        {
            var r = new RuleSet();
            var pos = Position.Start();
            var only = LegalMoves.Generate(pos, r).Where(m => m.ToUci() == "a2a3" || m.ToUci() == "h2h3").ToList();
            Move m = new AiPlayer(r, 2, new SeededRandom(5)).ChooseMove(pos, only);
            CollectionAssert.Contains(only, m);
        }

        [Test]
        public void Cancellation_StopsSearch()
        {
            var cts = new CancellationTokenSource();
            cts.Cancel();
            var pos = Position.Start();
            var ai = new AiPlayer(new RuleSet(), 3, new SeededRandom(1));
            Assert.Throws<OperationCanceledException>(() => ai.ChooseMove(pos, LegalMoves.Generate(pos, new RuleSet()), cts.Token));
        }

        [Test]
        public void Depth3_MiddlegameSearch_IsFastEnough()
        {
            var r = new RuleSet();
            var pos = Fen.Parse("r1bqkbnr/pppp1ppp/2n5/4p3/4P3/5N2/PPPP1PPP/RNBQKB1R w KQkq - 2 3");
            var ai = new AiPlayer(r, 3, new SeededRandom(1));
            var sw = Stopwatch.StartNew();
            ai.ChooseMove(pos, LegalMoves.Generate(pos, r));
            sw.Stop();
            TestContext.WriteLine($"depth 3: {ai.Nodes} nodes in {sw.ElapsedMilliseconds} ms");
            Assert.Less(sw.ElapsedMilliseconds, 15000);
        }

        // ---- VsAISession ----

        static VsAISession NewVsAi(Side human, out FakeDuels duels, RuleSet r = null, string fen = null, int level = 1)
        {
            duels = new FakeDuels();
            return new VsAISession(r ?? new RuleSet(), TimeControl.Unlimited, new ManualTimeSource(), new SeededRandom(9), duels,
                                   human, level, start: fen != null ? Fen.Parse(fen) : null, minThinkMs: 0);
        }

        static void Settle(VsAISession s)
        {
            Assert.IsTrue(s.AiTask.Wait(TimeSpan.FromSeconds(30)), "AI did not finish");
        }

        static void Play(VsAISession s, string uci) =>
            Assert.IsTrue(s.SubmitMove(s.Match.LegalMoves.Single(m => m.ToUci() == uci)).Result, uci);

        [Test]
        public void Ai_RepliesToHumanMove()
        {
            var s = NewVsAi(Side.White, out _);
            s.Start();
            Assert.IsFalse(s.CanMove(Side.Black));
            Play(s, "e2e4");
            Settle(s);
            Assert.AreEqual(2, s.Record.Turns.Count);
            Assert.AreEqual(Side.White, s.Match.Position.SideToMove);
            Assert.AreEqual(SessionPhase.AwaitingMove, s.Phase);
        }

        [Test]
        public void Ai_PlaysFirstWhenWhite()
        {
            var s = NewVsAi(Side.Black, out _);
            s.Start();
            Settle(s);
            Assert.AreEqual(1, s.Record.Turns.Count);
            Assert.IsTrue(s.CanMove(Side.Black));
        }

        [Test]
        public void Takeback_Immediate_UndoesBothMoves_RespectsLimit()
        {
            var s = NewVsAi(Side.White, out _, new RuleSet { TakebackLimitVsAI = 1 });
            s.Start();
            Play(s, "e2e4");
            Settle(s);
            Assert.IsTrue(s.CanRequestTakeback(Side.White));
            Assert.IsFalse(s.CanRequestTakeback(Side.Black));
            s.RequestTakeback(Side.White);
            Assert.AreEqual(0, s.Record.Turns.Count);
            Assert.IsNull(s.PendingTakebackTo, "no dialog against the AI");
            Play(s, "d2d4");
            Settle(s);
            Assert.IsFalse(s.CanRequestTakeback(Side.White), "limit of 1 reached");
        }

        [Test]
        public void Draw_AcceptedWhenAiIsLosing_DeclinedOtherwise()
        {
            // AI (black) is a queen down → accepts.
            var losing = NewVsAi(Side.White, out _, fen: "4k3/8/8/8/8/8/8/3QK3 w - - 0 1");
            losing.Start();
            losing.OfferDraw(Side.White);
            Assert.AreEqual(GameEndReason.DrawAgreement, losing.Match.Status.Reason);

            // AI is a queen up → declines with a notice.
            var winning = NewVsAi(Side.White, out _, fen: "3qk3/8/8/8/8/8/8/4K3 w - - 0 1");
            string notice = null;
            winning.Notice += n => notice = n;
            winning.Start();
            winning.OfferDraw(Side.White);
            Assert.IsFalse(winning.Match.Status.IsOver);
            Assert.IsNotNull(notice);
        }

        [Test]
        public void Takeback_AfterFlagFell_KeepsTimeout()
        {
            var duels = new FakeDuels();
            var time = new ManualTimeSource();
            var s = new VsAISession(new RuleSet(), TimeControl.Minutes(1), time, new SeededRandom(9), duels, Side.White, 1, minThinkMs: 0);
            s.Start();
            Play(s, "e2e4");
            Settle(s);
            Play(s, "d2d4");
            Settle(s);
            time.AdvanceSeconds(61); // white's clock runs out before the next tick
            s.RequestTakeback(Side.White);
            Assert.AreEqual(GameEndReason.Timeout, s.Match.Status.Reason);
            Assert.AreEqual(4, s.Record.Turns.Count);
        }

        [Test]
        public void AiCapture_GoesThroughDuelWithAiKind()
        {
            // Black AI to move with a free queen capture available.
            var s = NewVsAi(Side.White, out var duels, fen: "4k3/8/8/3Q4/8/4n3/8/4K3 b - - 0 1");
            s.Start();
            Settle(s);
            if (duels.Requests.Count > 0)
                Assert.AreEqual(PlayerKind.AI, duels.Requests[0].AttackerKind);
            Assert.AreEqual(Side.White, s.Match.Position.SideToMove);
        }
    }
}
