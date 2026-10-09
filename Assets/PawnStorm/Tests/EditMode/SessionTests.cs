using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace PawnStorm.Core.Tests
{
    /// <summary>Scripted duel UI: returns queued verdicts and records what the session asked.</summary>
    sealed class FakeDuels : IDuelInteraction
    {
        public readonly Queue<DuelVerdict> Verdicts = new Queue<DuelVerdict>();
        public readonly List<DuelRequest> Requests = new List<DuelRequest>();
        public PieceType Promotion = PieceType.Knight;
        public int PromotionAsks;
        public Action<DuelRequest> During;
        public TaskCompletionSource<DuelVerdict?> Pending;
        /// <summary>Next duel: the attacker withdraws instead of playing.</summary>
        public bool Withdraw;

        public Task<DuelVerdict?> ResolveDuelAsync(DuelRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            During?.Invoke(request);
            if (Pending != null) return Pending.Task;
            if (Withdraw) { Withdraw = false; return Task.FromResult<DuelVerdict?>(null); }
            return Task.FromResult<DuelVerdict?>(Verdicts.Count > 0 ? Verdicts.Dequeue() : DuelVerdict.Success);
        }

        public Task<PieceType> ChooseDefenderPromotionAsync(Side owner, int square, CancellationToken ct)
        {
            PromotionAsks++;
            return Task.FromResult(Promotion);
        }
    }

    public class SessionTests
    {
        SynchronizationContext _savedContext;

        // Run continuations inline so completed/fake tasks resume immediately inside the test.
        [SetUp] public void SetUp() { _savedContext = SynchronizationContext.Current; SynchronizationContext.SetSynchronizationContext(null); }
        [TearDown] public void TearDown() => SynchronizationContext.SetSynchronizationContext(_savedContext);

        const string KnightPawn = "4k3/8/8/3p4/8/4N3/8/4K3 w - - 0 1";

        static LocalHotSeatSession New(out FakeDuels duels, out ManualTimeSource time, string fen = null, RuleSet r = null,
                                       TimeControl? tc = null)
        {
            duels = new FakeDuels();
            time = new ManualTimeSource();
            return new LocalHotSeatSession(r ?? new RuleSet(), tc ?? TimeControl.Minutes(5, 2), time, new SeededRandom(1), duels,
                                           start: fen != null ? Fen.Parse(fen) : null);
        }

        static bool Play(IGameSession s, string uci) =>
            s.SubmitMove(s.Match.LegalMoves.Single(m => m.ToUci() == uci)).Result;

        [Test]
        public void Clock_StartsAfterBothFirstMoves_ThenIncrements()
        {
            var s = New(out _, out var time);
            int changes = 0;
            s.Changed += () => changes++;
            Assert.IsTrue(Play(s, "e2e4"));
            Assert.IsNull(s.Clock.Running);
            time.AdvanceSeconds(30);
            Assert.IsTrue(Play(s, "e7e5"));
            Assert.AreEqual(TimeSpan.FromMinutes(5), s.Clock.Remaining(Side.Black), "no time used or increment before clocks start");
            Assert.AreEqual(Side.White, s.Clock.Running);
            time.AdvanceSeconds(10);
            Play(s, "g1f3");
            Assert.AreEqual(TimeSpan.FromSeconds(292), s.Clock.Remaining(Side.White));
            Assert.Greater(changes, 0);
        }

        [Test]
        public void CanMove_OnlySideToMove()
        {
            var s = New(out _, out _);
            Assert.IsTrue(s.CanMove(Side.White));
            Assert.IsFalse(s.CanMove(Side.Black));
            Assert.IsFalse(s.SubmitMove(new Move(Squares.Parse("e7"), Squares.Parse("e5"), MoveFlags.DoublePush)).Result);
        }

        [Test]
        public void Duel_RequestCarriesBreakdownAndKinds_VerdictApplied()
        {
            var s = New(out var duels, out _, KnightPawn);
            duels.Verdicts.Enqueue(DuelVerdict.Fail);
            SessionPhase phaseDuring = SessionPhase.AwaitingMove;
            duels.During = _ => phaseDuring = s.Phase;

            Assert.IsTrue(Play(s, "e3d5"));
            DuelRequest req = duels.Requests.Single();
            Assert.AreEqual(SessionPhase.Dueling, phaseDuring);
            // Knight: best of two d4 vs pawn d2 would leave the pawn 3%: its die grows to d3 (minimum chance 5%).
            Assert.AreEqual(34f / 48f, req.EffectiveChance, 1e-4f);
            Assert.AreEqual(9f / 48f, req.Odds.Draw, 1e-4f);
            CollectionAssert.AreEqual(new[] { 4, 3 }, new[] { InstantResolver.Dice(req.Breakdown).attack, InstantResolver.Dice(req.Breakdown).defense });
            Assert.AreEqual(PlayerKind.Human, req.AttackerKind);
            Assert.AreEqual(PlayerKind.Human, req.DefenderKind);
            Assert.IsTrue(req.SameDevice);
            Assert.AreEqual(InstantResolver.IdValue, req.Resolver.Id);
            Assert.AreEqual(DuelVerdict.Fail, s.LastDuel.Turn.Verdict);
            Assert.IsTrue(s.Match.Position[Squares.Parse("e3")].Is(Side.Black, PieceType.Pawn));
            Assert.AreEqual(SessionPhase.AwaitingMove, s.Phase);
        }

        const string AfterOpening = "4k3/p7/8/3p4/8/4N3/P7/4K3 w - - 0 1"; // pawns: no dead draw after Nxd5

        static LocalHotSeatSession StartedClock(out FakeDuels duels, out ManualTimeSource time, RuleSet r)
        {
            var s = New(out duels, out time, AfterOpening, r);
            Play(s, "e1d1"); Play(s, "e8e7"); // clocks now running, white to move
            return s;
        }

        [Test]
        public void ClockPausedDuringDuel_ByDefault()
        {
            var s = StartedClock(out var duels, out var time, new RuleSet());
            Side? running = Side.White;
            duels.During = _ => { running = s.Clock.Running; time.AdvanceSeconds(50); };
            TimeSpan before = s.Clock.Remaining(Side.White);
            Play(s, "e3d5");
            Assert.IsNull(running);
            Assert.AreEqual(before + TimeSpan.FromSeconds(2), s.Clock.Remaining(Side.White), "only the increment changed");
        }

        [Test]
        public void ActorPays_ChargesWhoeverIsChoosing()
        {
            var s = StartedClock(out var duels, out var time, new RuleSet { ClockDuringDuel = ClockDuringDuel.ActorPays });
            TimeSpan black0 = s.Clock.Remaining(Side.Black);
            duels.During = req =>
            {
                Assert.AreEqual(Side.White, s.Clock.Running, "attacker acts first");
                req.SetActor(Side.Black);
                time.AdvanceSeconds(7);
                req.SetActor(null);
                time.AdvanceSeconds(100);
            };
            Play(s, "e3d5");
            Assert.AreEqual(black0 - TimeSpan.FromSeconds(7), s.Clock.Remaining(Side.Black));
        }

        [Test]
        public void DefenderPromotion_AskedFromHumanOwner_ClockPaused()
        {
            var s = New(out var duels, out _, "4k3/8/8/8/8/6K1/p7/R7 w - - 0 1");
            duels.Verdicts.Enqueue(DuelVerdict.Fail);
            Play(s, "a1a2");
            Assert.AreEqual(1, duels.PromotionAsks);
            Assert.IsTrue(s.Match.Position[Squares.A1].Is(Side.Black, PieceType.Knight));
        }

        [Test]
        public void ReplayRecorded_SameCaptureAfterTakeback_NoNewDuel()
        {
            var s = New(out var duels, out _, KnightPawn);
            duels.Verdicts.Enqueue(DuelVerdict.Fail);
            Play(s, "e3d5");
            s.RequestTakeback(Side.White);
            Assert.AreEqual(Side.Black, s.PendingTakebackTo);
            s.RespondTakeback(true);
            Assert.IsTrue(s.Match.Position[Squares.Parse("e3")].Is(Side.White, PieceType.Knight));

            duels.Verdicts.Enqueue(DuelVerdict.Success); // would win if a new duel were fought
            Play(s, "e3d5");
            Assert.AreEqual(1, duels.Requests.Count);
            Assert.IsTrue(s.Match.Position[Squares.Parse("e3")].Is(Side.Black, PieceType.Pawn));
        }

        [Test]
        public void Reroll_FightsAgainAfterTakeback()
        {
            var s = New(out var duels, out _, KnightPawn, new RuleSet { TakebackDuelPolicy = TakebackDuelPolicy.Reroll });
            duels.Verdicts.Enqueue(DuelVerdict.Fail);
            Play(s, "e3d5");
            s.RequestTakeback(Side.White);
            s.RespondTakeback(true);
            duels.Verdicts.Enqueue(DuelVerdict.Success);
            Play(s, "e3d5");
            Assert.AreEqual(2, duels.Requests.Count);
            Assert.IsTrue(s.Match.Position[Squares.Parse("d5")].Is(Side.White, PieceType.Knight));
        }

        [Test]
        public void ForbidAfterDuel_BlocksTakeback()
        {
            var s = New(out _, out _, KnightPawn, new RuleSet { TakebackDuelPolicy = TakebackDuelPolicy.ForbidAfterDuel });
            Play(s, "e3d5");
            Assert.IsFalse(s.CanRequestTakeback(Side.White));
        }

        [Test]
        public void Takeback_DeclinedBlocksUntilOpponentMoves_AcceptedRestoresClock()
        {
            var s = New(out _, out var time);
            Play(s, "e2e4"); Play(s, "e7e5");
            time.AdvanceSeconds(20);
            Play(s, "g1f3");
            TimeSpan whiteAfter = s.Clock.Remaining(Side.White);

            s.RequestTakeback(Side.White);
            s.RespondTakeback(false);
            Assert.IsFalse(s.CanRequestTakeback(Side.White));
            Play(s, "b8c6");
            Assert.IsTrue(s.CanRequestTakeback(Side.White), "unblocked by the opponent's move");

            s.RequestTakeback(Side.White);
            s.RespondTakeback(true);
            Assert.AreEqual(2, s.Record.Turns.Count, "white's Nf3 and black's reply undone");
            Assert.AreEqual(Side.White, s.Match.Position.SideToMove);
            Assert.AreEqual(TimeSpan.FromSeconds(280), s.Clock.Remaining(Side.White), "clock back to the moment Nf3 was played");
            Assert.AreNotEqual(whiteAfter, s.Clock.Remaining(Side.White));
        }

        [Test]
        public void DrawOffer_AcceptDecline_Cooldown()
        {
            var s = New(out _, out _);
            s.OfferDraw(Side.White);
            Assert.AreEqual(Side.Black, s.PendingDrawOfferTo);
            s.RespondDraw(false);
            Assert.IsNull(s.PendingDrawOfferTo);
            Assert.IsFalse(s.CanOfferDraw(Side.White), "must wait 3 moves");
            Play(s, "e2e4"); Play(s, "e7e5"); Play(s, "g1f3"); Play(s, "b8c6"); Play(s, "f1c4");
            Assert.IsFalse(s.CanOfferDraw(Side.White));
            Play(s, "g8f6");
            Assert.IsTrue(s.CanOfferDraw(Side.White));
            s.OfferDraw(Side.White);
            s.RespondDraw(true);
            Assert.AreEqual(GameEndReason.DrawAgreement, s.Match.Status.Reason);
            Assert.AreEqual(SessionPhase.GameOver, s.Phase);
        }

        [Test]
        public void Abort_OnlyBeforeBothMoved()
        {
            var s = New(out _, out _);
            Play(s, "e2e4");
            Assert.IsTrue(s.CanAbort);
            Play(s, "e7e5");
            Assert.IsFalse(s.CanAbort);

            var t = New(out _, out _);
            t.Abort();
            Assert.AreEqual(GameEndReason.Aborted, t.Match.Status.Reason);
        }

        [Test]
        public void Resign()
        {
            var s = New(out _, out _);
            s.Resign(Side.White);
            Assert.AreEqual(GameResult.BlackWins, s.Match.Status.Result);
            Assert.IsFalse(s.CanMove(Side.White));
        }

        [Test]
        public void Timeout_Loses_OrDrawsAgainstLoneKing()
        {
            var s = New(out _, out var time, "4k3/8/8/8/8/8/4P3/4K3 w - - 0 1", tc: TimeControl.Minutes(1));
            Play(s, "e1d1"); Play(s, "e8d8");
            time.AdvanceSeconds(61);
            s.Tick();
            Assert.AreEqual(GameResult.Draw, s.Match.Status.Result, "black has only a king");
            Assert.AreEqual(GameEndReason.TimeoutVsLoneKing, s.Match.Status.Reason);

            var t = New(out _, out var time2, "4k3/4p3/8/8/8/8/4P3/4K3 w - - 0 1", tc: TimeControl.Minutes(1));
            Play(t, "e1d1"); Play(t, "e8d8");
            time2.AdvanceSeconds(61);
            t.Tick();
            Assert.AreEqual(GameResult.BlackWins, t.Match.Status.Result);
        }

        [Test]
        public void MoveAfterFlagFell_IsRejected_TimeoutJudgedOnOldPosition()
        {
            var s = New(out _, out var time, tc: TimeControl.Minutes(1));
            Play(s, "f2f3"); Play(s, "e7e5"); Play(s, "g2g4");
            time.AdvanceSeconds(61); // black's flag falls before Qh4# arrives, no Tick in between
            Assert.IsFalse(Play(s, "d8h4"));
            Assert.AreEqual(GameResult.WhiteWins, s.Match.Status.Result);
            Assert.AreEqual(GameEndReason.Timeout, s.Match.Status.Reason);
        }

        [Test]
        public void AcceptingTakebackOrDraw_AfterFlagFell_KeepsTimeout()
        {
            var s = New(out _, out var time, tc: TimeControl.Minutes(1));
            Play(s, "e2e4"); Play(s, "e7e5"); Play(s, "g1f3");
            s.RequestTakeback(Side.White);
            time.AdvanceSeconds(61); // black (to move) runs out before answering
            s.RespondTakeback(true);
            Assert.AreEqual(GameEndReason.Timeout, s.Match.Status.Reason);
            Assert.AreEqual(3, s.Record.Turns.Count, "nothing taken back");

            var d = New(out _, out var time2, tc: TimeControl.Minutes(1));
            Play(d, "e2e4"); Play(d, "e7e5");
            d.OfferDraw(Side.White);
            time2.AdvanceSeconds(61);
            d.RespondDraw(true);
            Assert.AreEqual(GameEndReason.Timeout, d.Match.Status.Reason);
        }

        [Test]
        public void FlagFallsDuringActorPaysDuel_VerdictDiscarded()
        {
            var s = StartedClock(out var duels, out var time, new RuleSet { ClockDuringDuel = ClockDuringDuel.ActorPays });
            duels.During = _ => time.AdvanceSeconds(400);
            Assert.IsFalse(Play(s, "e3d5"));
            Assert.AreEqual(GameEndReason.Timeout, s.Match.Status.Reason);
            Assert.IsTrue(s.Match.Position[Squares.Parse("e3")].Is(Side.White, PieceType.Knight));
        }

        [Test]
        public void LateSetActorFromFinishedDuel_IsIgnored()
        {
            var s = StartedClock(out var duels, out _, new RuleSet { ClockDuringDuel = ClockDuringDuel.ActorPays });
            Play(s, "e3d5");
            Assert.AreEqual(Side.Black, s.Clock.Running);
            duels.Requests.Single().SetActor(Side.White);
            Assert.AreEqual(Side.Black, s.Clock.Running);
            duels.Requests.Single().SetActor(null);
            Assert.AreEqual(Side.Black, s.Clock.Running);
        }

        [Test]
        public void DrawOffer_SurvivesOfferersMove_DeclinedByRecipientsMove()
        {
            var s = New(out _, out _);
            s.OfferDraw(Side.White);
            Play(s, "e2e4");
            Assert.AreEqual(Side.Black, s.PendingDrawOfferTo);
            Play(s, "e7e5");
            Assert.IsNull(s.PendingDrawOfferTo);
            Assert.IsFalse(s.Match.Status.IsOver);
        }

        [Test]
        public void ResignDuringDuel_LateVerdictIsDiscarded()
        {
            var s = New(out var duels, out _, KnightPawn);
            duels.Pending = new TaskCompletionSource<DuelVerdict?>();
            Task<bool> move = s.SubmitMove(s.Match.LegalMoves.Single(m => m.ToUci() == "e3d5"));
            Assert.AreEqual(SessionPhase.Dueling, s.Phase);
            Assert.IsFalse(s.CanMove(Side.White));

            s.Resign(Side.Black);
            duels.Pending.SetResult(DuelVerdict.Success);
            Assert.IsFalse(move.Result);
            Assert.IsTrue(s.Match.Position[Squares.Parse("e3")].Is(Side.White, PieceType.Knight), "board untouched");
            Assert.AreEqual(GameResult.WhiteWins, s.Match.Status.Result);
        }

        [Test]
        public void MustMoveAgain_RetryKeepsSameSide()
        {
            var r = new RuleSet { CheckEscapeRule = CheckEscapeRule.MustMoveAgain, FailedAttackOutcome = FailedAttackOutcome.Bounce };
            var s = New(out var duels, out _, "k7/8/8/8/8/8/4r3/4K1N1 w - - 0 1", r);
            duels.Verdicts.Enqueue(DuelVerdict.Fail);
            Play(s, "g1e2");
            Assert.IsTrue(s.CanMove(Side.White));
            Play(s, "e1d1");
            Assert.IsTrue(s.CanMove(Side.Black));
            StringAssert.IsMatch(@"^Nxe2 ✗\d+% ↩, Kd1$", s.Record.Turns[0].Notation);
        }

        [Test]
        public void RandomMiniGameMode_PicksAmongResolvers()
        {
            var resolvers = new IDuelResolver[] { new InstantResolver(), new FixedResolver("a"), new FixedResolver("b") };
            var duels = new FakeDuels();
            var s = new LocalHotSeatSession(new RuleSet { MiniGameMode = MiniGameMode.RandomEachDuel }, TimeControl.Unlimited,
                                            new ManualTimeSource(), new SeededRandom(3), duels, resolvers,
                                            start: Fen.Parse("4k3/8/2p1p3/3p4/4P3/4N3/8/4K3 w - - 0 1"));
            var seen = new HashSet<string>();
            for (int i = 0; i < 30; i++)
            {
                duels.Verdicts.Enqueue(DuelVerdict.Fail);
                Play(s, "e3d5");
                seen.Add(duels.Requests.Last().Resolver.Id);
                s.RequestTakeback(Side.White);
                s.RespondTakeback(true);
                s.Record.Ledger.Clear();
            }
            Assert.AreEqual(3, seen.Count);
        }

        [Test]
        public void RandomMiniGame_WithdrawAndRetry_KeepsTheSameGame()
        {
            var resolvers = new IDuelResolver[] { new InstantResolver(), new FixedResolver("a"), new FixedResolver("b"), new FixedResolver("c") };
            var duels = new FakeDuels();
            var s = new LocalHotSeatSession(new RuleSet { MiniGameMode = MiniGameMode.RandomEachDuel }, TimeControl.Unlimited,
                                            new ManualTimeSource(), new SeededRandom(7), duels, resolvers,
                                            start: Fen.Parse("4k3/p7/8/3p4/8/4N3/P7/4K3 w - - 0 1"));
            for (int i = 0; i < 10; i++)
            {
                duels.Withdraw = true;
                Assert.IsFalse(Play(s, "e3d5"));
            }
            Assert.IsTrue(Play(s, "e3d5"));
            Assert.AreEqual(1, duels.Requests.Select(r => r.Resolver.Id).Distinct().Count(), "withdrawing must not reroll the mini-game");
        }

        [Test]
        public void UnknownSpecificMiniGame_FallsBackAndRulesNameIt()
        {
            var s = new LocalHotSeatSession(new RuleSet { MiniGameId = "gone" }, TimeControl.Unlimited, new ManualTimeSource(),
                                            new SeededRandom(1), new FakeDuels(), new IDuelResolver[] { new InstantResolver() });
            Assert.AreEqual(InstantResolver.IdValue, s.Rules.MiniGameId);
            Assert.IsTrue(s.Rules.DrawsPossible);
        }

        sealed class FixedResolver : IDuelResolver
        {
            public FixedResolver(string id) { Id = id; }
            public string Id { get; }
            public string NameKey => Id;
            public DuelOdds Odds(DuelBreakdown b) => DuelOdds.Binary(b.Chance);
        }

        [Test]
        public void InstantResolver_MonteCarlo_MatchesOdds()
        {
            var rng = new SeededRandom(12345);
            var r = new RuleSet();
            foreach (var (a, d, type) in new[] { (1f, 1f, PieceType.Pawn), (3f, 9f, PieceType.Knight), (9f, 9f, PieceType.Queen), (6f, 3f, PieceType.King) })
            {
                DuelBreakdown b = DuelMath.FromValues(a, d, 0, 0, r);
                b.AttackerType = type;
                DuelOdds odds = new InstantResolver().Odds(b);
                int wins = 0, ties = 0;
                const int runs = 100000;
                for (int i = 0; i < runs; i++)
                {
                    DuelVerdict v = InstantResolver.Roll(b, rng);
                    if (v == DuelVerdict.Success) wins++;
                    else if (v == DuelVerdict.Draw) ties++;
                }
                Assert.AreEqual(odds.Success, wins / (double)runs, 0.005, $"{a} vs {d} win");
                Assert.AreEqual(odds.Draw, ties / (double)runs, 0.005, $"{a} vs {d} tie");
            }
        }

        [Test]
        public void InstantDice_MinChance_GrowsTheWeakerDie()
        {
            var r = new RuleSet { DefenderUnderdogK = 0f }; // MinChance 0.05
            foreach (var (a, d) in new[] { (1f, 100f), (1f, 30f), (9f, 1f), (100f, 0f), (2f, 2f) })
            {
                DuelBreakdown b = DuelMath.FromValues(a, d, 0, 0, r);
                b.AttackerType = PieceType.Bishop;
                DuelOdds o = new InstantResolver().Odds(b);
                Assert.GreaterOrEqual(o.Success, 0.05f - 1e-6f, $"{a} vs {d}");
                Assert.GreaterOrEqual(o.Fail, 0.05f - 1e-6f, $"{a} vs {d}");
            }
            DuelBreakdown even = DuelMath.FromValues(9, 9, 0, 0, r);
            even.AttackerType = PieceType.Queen;
            Assert.AreEqual((10, 10), InstantResolver.Dice(even), "no floor needed: dice untouched");
            var none = new RuleSet { MinChance = 0f, UnderdogK = 0f, DefenderUnderdogK = 0f };
            DuelBreakdown lopsided = DuelMath.FromValues(1, 100, 0, 0, none);
            lopsided.AttackerType = PieceType.Pawn;
            Assert.AreEqual((2, 101), InstantResolver.Dice(lopsided), "MinChance 0: no floor");
        }

        [Test]
        public void DuelTrace_KeptWhenLedgerReplaysAfterTakeback()
        {
            var s = New(out var duels, out _, AfterOpening);
            duels.During = req => req.Trace.Rolls = new[] { 4, 2, 6 };
            duels.Verdicts.Enqueue(DuelVerdict.Fail);
            Play(s, "e3d5");
            s.RequestTakeback(Side.White);
            s.RespondTakeback(true);
            duels.During = null;
            Play(s, "e3d5");
            Assert.AreEqual(1, duels.Requests.Count, "replayed from the ledger, no new mini-game");
            Assert.IsTrue(s.LastDuel.Trace.Replayed);
            CollectionAssert.AreEqual(new[] { 4, 2, 6 }, s.LastDuel.Trace.Rolls);
        }

        [Test]
        public void DuelTrace_StoredInHistory()
        {
            var s = New(out var duels, out _, KnightPawn);
            duels.During = req => { req.Trace.Detail = "🎲 1 and 2 → 2 vs 3"; req.Trace.Rolls = new[] { 1, 2, 3 }; };
            duels.Verdicts.Enqueue(DuelVerdict.Fail);
            Play(s, "e3d5");
            DuelTrace t = s.LastDuel.Trace;
            Assert.AreEqual(InstantResolver.IdValue, t.ResolverId);
            Assert.AreEqual("🎲 1 and 2 → 2 vs 3", t.Detail);
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, t.Rolls);
        }

        [Test]
        public void InstantDice_SidesFromFinalPower_TiesKillBothExceptKing()
        {
            Assert.AreEqual(2, InstantResolver.DiceSides(0f));
            Assert.AreEqual(2, InstantResolver.DiceSides(1f));
            Assert.AreEqual(10, InstantResolver.DiceSides(9f));
            Assert.AreEqual(10, InstantResolver.DiceSides(9.00001f), "float noise adds no side");
            Assert.AreEqual(15, InstantResolver.DiceSides(13.5f));

            var (win, tie, lose) = InstantResolver.Probabilities(9f, 9f); // best of two d10 vs d10
            Assert.AreEqual(0.615, win, 1e-9);
            Assert.AreEqual(0.100, tie, 1e-9);
            Assert.AreEqual(0.285, lose, 1e-9);
            Assert.AreEqual(7, InstantResolver.AttackValue(7, 2));
            Assert.AreEqual(5, InstantResolver.AttackValue(1, 5));

            var b = DuelMath.FromValues(9, 9, 0, 0, new RuleSet { DefenderUnderdogK = 0f });
            b.AttackerType = PieceType.Queen;
            Assert.AreEqual(0.10f, new InstantResolver().Odds(b).Draw, 1e-6f);
            b.AttackerType = PieceType.King;
            DuelOdds king = new InstantResolver().Odds(b);
            Assert.AreEqual(0f, king.Draw);
            Assert.AreEqual(0.615f / 0.9f, king.Success, 1e-6f, "a king rerolls ties");

            Assert.AreEqual(DuelVerdict.Success, InstantResolver.Resolve(7, 3));
            Assert.AreEqual(DuelVerdict.Fail, InstantResolver.Resolve(1, 2));
            Assert.IsNull(InstantResolver.Resolve(4, 4));
        }

        [Test]
        public void AttackerWithdraws_NoMove_SameSideToMove_ClockResumes()
        {
            var s = StartedClock(out var duels, out var time, new RuleSet());
            string fen = Fen.Write(s.Match.Position);
            duels.Withdraw = true;
            Assert.IsFalse(Play(s, "e3d5"));
            Assert.AreEqual(fen, Fen.Write(s.Match.Position));
            Assert.AreEqual(SessionPhase.AwaitingMove, s.Phase);
            Assert.AreEqual(Side.White, s.Clock.Running);
            Assert.IsTrue(s.CanMove(Side.White));
            Assert.IsTrue(Play(s, "e3d5"), "may attack again or choose another move");
        }
    }

    public class LegalityExplainerTests
    {
        static string Why(string fen, string uci, RuleSet r = null, IReadOnlyCollection<Move> excluded = null)
        {
            var pos = Fen.Parse(fen);
            var pseudo = new List<Move>();
            MoveGenerator.GeneratePseudoLegal(pos, pseudo);
            Msg m = LegalityExplainer.WhyIllegal(pos, pseudo.Single(x => x.ToUci() == uci), r ?? new RuleSet(), excluded);
            return m == null ? null : MsgTestUtil.Flat(m);
        }

        const string Screenshot5 = "1r6/p2k2pN/2p5/3pp2P/3PpP2/1PN1K3/r4P2/2B4R w - - 0 1";

        [TestCase("d4e5", "d4")]
        [TestCase("f4e5", "f4")]
        public void RelocatedDefenderWouldCheck(string uci, string square)
        {
            string why = Why(Screenshot5, uci, new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.ForbidCheck });
            StringAssert.Contains(square, why);
            StringAssert.Contains("check", why);
            StringAssert.Contains("risky", why);
            Assert.IsNull(Why(Screenshot5, uci), "default LoseOnCheck: allowed, the failure would lose the game");
            Assert.IsNull(Why(Screenshot5, uci, new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.WarnMate }), "WarnMate: a check after a failed duel is allowed");
            Assert.IsNull(Why(Screenshot5, uci, new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.Allow }));
        }

        [Test]
        public void WarnMate_MateRiskIsLegal_WithWarningText()
        {
            const string fen = "k4r2/8/8/8/8/8/6PP/5R1K w - - 0 1";
            var warnMate = new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.WarnMate };
            Assert.IsNull(Why(fen, "f1f8", warnMate), "legal under WarnMate");
            Assert.IsNotNull(Why(fen, "f1f8", new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.ForbidCheck }), "forbidden by the strict rule");
            var pos = Fen.Parse(fen);
            Move rxf8 = LegalMoves.Generate(pos, warnMate).Single(m => m.ToUci() == "f1f8");
            Msg warningMsg = LegalityExplainer.MateWarning(pos, rxf8, warnMate);
            string warning = MsgTestUtil.Flat(warningMsg);
            StringAssert.Contains("f1", warning);
            StringAssert.Contains("mate", warning);
        }

        [Test]
        public void AttackerDeathWouldExposeKing()
        {
            StringAssert.Contains("attacker_died", Why("k3r3/8/8/8/8/8/4R3/4K3 w - - 0 1", "e2e8", new RuleSet { FailedAttackOutcome = FailedAttackOutcome.AttackerDies, RiskyCapturePolicy = RiskyCapturePolicy.ForbidCheck }));
        }

        [Test]
        public void DefenderPromotionWouldCheck()
        {
            StringAssert.Contains("promote", Why("7k/8/8/8/8/1K6/p7/R7 w - - 0 1", "a1a2", new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.ForbidCheck }));
        }

        [Test]
        public void ClassicReasons()
        {
            StringAssert.Contains("king_takes_defended", Why("4k3/8/8/8/8/3p4/4n3/4K3 w - - 0 1", "e1e2"));
            StringAssert.Contains("pinned", Why("4k3/4r3/8/8/8/2n5/4B3/4K3 w - - 0 1", "e2c4"));
            StringAssert.Contains("check_not_escaped", Why("4k3/8/8/8/8/p7/8/r3K2N w - - 0 1", "h1g3"));
        }

        [Test]
        public void ExcludedRetry()
        {
            var excluded = new[] { new Move(Squares.Parse("g1"), Squares.Parse("e2"), MoveFlags.Capture) };
            StringAssert.Contains("failed_this_turn", Why("k7/8/8/8/8/8/4r3/4K1N1 w - - 0 1", "g1e2", null, excluded));
        }

        [Test]
        public void LegalMove_HasNoReason()
        {
            Assert.IsNull(Why(Fen.StartPosition, "e2e4"));
            Assert.IsNull(Why("4k3/8/8/3p4/8/4N3/8/4K3 w - - 0 1", "e3d5"));
        }
    }
}
