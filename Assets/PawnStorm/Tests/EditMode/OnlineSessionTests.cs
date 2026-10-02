using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

namespace PawnStorm.Core.Tests
{
    /// <summary>One end of an in-memory connection. Messages wait until <see cref="Flush"/> (as on a real network).</summary>
    sealed class TestLink : IOnlineLink
    {
        readonly Queue<NetEvent> _out = new Queue<NetEvent>();
        public TestLink Other;
        public bool Connected = true;
        /// <summary>This device's own connection (false = it is the one offline).</summary>
        public bool SelfOnline = true;
        public int Sent;

        public bool PeerConnected => Connected;
        public bool Online => SelfOnline;
        public event Action<NetEvent> Received;

        public void Send(NetEvent e)
        {
            Sent++;
            if (Connected) _out.Enqueue(JsonUtility.FromJson<NetEvent>(JsonUtility.ToJson(e))); // the wire format
        }

        /// <summary>Loses everything still in flight (the sending device went down).</summary>
        public void Drop() => _out.Clear();

        public bool Flush()
        {
            bool any = _out.Count > 0;
            while (_out.Count > 0) Other.Received?.Invoke(_out.Dequeue());
            return any;
        }

        public void Deliver(NetEvent e) => Received?.Invoke(e);
    }

    /// <summary>
    /// Stand-in for the mini-games: the attacker starts (1) or withdraws (-1), the defender picks a number, then the
    /// verdict is rolled from the duel's random. Decisions of this device's side come from <see cref="Choose"/>.
    /// </summary>
    sealed class OnlineFakeDuels : IDuelInteraction
    {
        public Func<Side, int, Task<int>> Choose = (side, step) => Task.FromResult(1);
        public PieceType Promotion = PieceType.Knight;
        public int Asked;
        public DuelVerdict? Force;
        /// <summary>Holds this device's duel after both decisions (a slow device), until completed.</summary>
        public Task Gate;

        public async Task<DuelVerdict?> ResolveDuelAsync(DuelRequest r, CancellationToken ct)
        {
            Side attacker = r.AttackerSide, defender = attacker.Opponent();
            int go = await r.Inputs.Decide(attacker, t => { Asked++; return Choose(attacker, 0); }, v => v == 1 || v == -1, ct);
            if (go < 0) return null;
            int pick = await r.Inputs.Decide(defender, t => { Asked++; return Choose(defender, 1); }, v => v >= 0 && v < 10, ct);
            if (Gate != null) await Gate;
            DuelVerdict rolled = InstantResolver.Roll(r.Breakdown, r.Random);
            r.Trace.Detail = $"pick {pick}";
            return Force ?? rolled;
        }

        public Task<PieceType> ChooseDefenderPromotionAsync(Side owner, int square, CancellationToken ct)
        {
            Asked++;
            return Task.FromResult(Promotion);
        }
    }

    public class OnlineSessionTests
    {
        SynchronizationContext _savedContext;

        [SetUp] public void SetUp() { _savedContext = SynchronizationContext.Current; SynchronizationContext.SetSynchronizationContext(null); }
        [TearDown] public void TearDown() => SynchronizationContext.SetSynchronizationContext(_savedContext);

        const string KnightPawn = "4k3/p7/8/3p4/8/4N3/P7/4K3 w - - 0 1";
        const string BlackKnight = "4k3/p7/8/3n4/8/4P3/P7/4K3 b - - 0 1";

        sealed class Pair
        {
            public OnlineSession Host, Guest;
            public OnlineFakeDuels HostDuels, GuestDuels;
            public TestLink HostLink, GuestLink;
            public ManualTimeSource HostTime, GuestTime;

            /// <summary>Delivers messages both ways until nothing is left in flight.</summary>
            public void Settle()
            {
                for (int i = 0; i < 1000; i++)
                    if (!HostLink.Flush() & !GuestLink.Flush()) return;
                Assert.Fail("messages kept flowing");
            }

            public void AssertInSync()
            {
                Assert.AreEqual(Fen.Write(Host.Match.Position), Fen.Write(Guest.Match.Position));
                Assert.AreEqual(Host.Record.Turns.Count, Guest.Record.Turns.Count);
                Assert.AreEqual(Host.Phase, Guest.Phase);
                Assert.AreEqual(Host.Match.Status.Result, Guest.Match.Status.Result);
            }
        }

        /// <param name="hostSide">The host's colour; the guest plays the other one.</param>
        static Pair New(string fen = null, Side hostSide = Side.White, ulong seed = 7, RuleSet rules = null, TimeControl? tc = null)
        {
            var p = new Pair
            {
                HostDuels = new OnlineFakeDuels(), GuestDuels = new OnlineFakeDuels(),
                HostLink = new TestLink(), GuestLink = new TestLink(),
                HostTime = new ManualTimeSource(), GuestTime = new ManualTimeSource(),
            };
            p.HostLink.Other = p.GuestLink;
            p.GuestLink.Other = p.HostLink;
            Position start = fen != null ? Fen.Parse(fen) : null;
            rules ??= new RuleSet();
            TimeControl time = tc ?? TimeControl.Minutes(5, 2);
            p.Host = new OnlineSession(rules, time, p.HostTime, p.HostDuels, null, p.HostLink, true, hostSide, "W", "B", seed, start: start);
            p.Guest = new OnlineSession(rules.Clone(), time, p.GuestTime, p.GuestDuels, null, p.GuestLink, false, hostSide.Opponent(), "W", "B", start: start);
            p.Host.Problem += m => Assert.Fail("host: " + m);
            p.Guest.Problem += m => Assert.Fail("guest: " + m);
            p.Host.Start();
            p.Guest.Start();
            return p;
        }

        static Move M(IGameSession s, string uci) => s.Match.LegalMoves.Single(m => m.ToUci() == uci);

        // Never .Result on a move: a duel waiting for the other device would block the test (and the Editor) forever.
        static void Play(Pair p, OnlineSession s, string uci)
        {
            Task<bool> move = s.SubmitMove(M(s, uci));
            p.Settle();
            Assert.IsTrue(move.IsCompleted, uci + " is still running");
            Assert.IsTrue(move.Result, uci);
        }

        /// <summary>Starts a move that stops at a decision the test answers later.</summary>
        static void Begin(Pair p, OnlineSession s, Move m)
        {
            Assert.IsFalse(s.SubmitMove(m).IsFaulted);
            p.Settle();
        }

        [Test]
        public void QuietMoves_BothWays_StayInSync()
        {
            var p = New();
            Play(p, p.Host, "e2e4");
            Assert.IsFalse(p.Guest.CanMove(Side.White));
            Play(p, p.Guest, "e7e5");
            Play(p, p.Host, "g1f3");
            p.AssertInSync();
            Assert.AreEqual(3, p.Guest.Record.Turns.Count);
        }

        [Test]
        public void GuestIntent_NotAppliedUntilEchoed()
        {
            var p = New(hostSide: Side.Black);
            Assert.IsTrue(p.Guest.SubmitMove(M(p.Guest, "e2e4")).Result); // a guest's move returns at once
            Assert.AreEqual(0, p.Guest.Record.Turns.Count, "nothing happens before the host says so");
            Assert.IsFalse(p.Guest.CanMove(Side.White), "no second move while the first is on its way");
            p.Settle();
            Assert.AreEqual(1, p.Guest.Record.Turns.Count);
            p.AssertInSync();
        }

        [Test]
        public void Duels_InputsFromBothDevices_SameOutcome([Values(1UL, 2UL, 3UL, 4UL, 5UL, 6UL)] ulong seed)
        {
            var p = New(KnightPawn, seed: seed);
            p.HostDuels.Choose = (side, step) => Task.FromResult(1);
            p.GuestDuels.Choose = (side, step) => Task.FromResult(4); // the defender's pick
            Play(p, p.Host, "e3d5");
            p.AssertInSync();
            Assert.AreEqual(1, p.HostDuels.Asked, "host decided the attack");
            Assert.AreEqual(1, p.GuestDuels.Asked, "guest decided the defence");
            PlyRecord h = p.Host.LastDuel, g = p.Guest.LastDuel;
            Assert.AreEqual(h.Turn.Verdict, g.Turn.Verdict);
            Assert.AreEqual("pick 4", g.Trace.Detail);
            Assert.AreEqual(p.Host.Clock.Snapshot().Running, p.Guest.Clock.Snapshot().Running);
        }

        [Test]
        public void GuestAttacks_HostDefends_InSync([Values(11UL, 12UL, 13UL)] ulong seed)
        {
            var p = New(BlackKnight, seed: seed);
            Play(p, p.Guest, "d5e3");
            p.AssertInSync();
            Assert.AreEqual(p.Host.LastDuel.Turn.Verdict, p.Guest.LastDuel.Turn.Verdict);
        }

        [Test]
        public void GuestWithdraws_NoMove_ThenPlaysAnother()
        {
            var p = New(BlackKnight);
            p.GuestDuels.Choose = (side, step) => Task.FromResult(-1);
            Play(p, p.Guest, "d5e3");
            Assert.AreEqual(0, p.Host.Record.Turns.Count);
            Assert.AreEqual(SessionPhase.AwaitingMove, p.Guest.Phase);
            Assert.IsTrue(p.Guest.CanMove(Side.Black));
            Play(p, p.Guest, "d5c3");
            p.AssertInSync();
            Assert.AreEqual(1, p.Host.Record.Turns.Count);
        }

        [Test]
        public void DefenderPromotion_ChosenByRemoteOwner()
        {
            var p = New("4k3/8/8/8/8/6K1/p7/R7 w - - 0 1");
            p.HostDuels.Force = p.GuestDuels.Force = DuelVerdict.Fail;
            p.GuestDuels.Promotion = PieceType.Rook;
            Play(p, p.Host, "a1a2");
            p.AssertInSync();
            Assert.IsTrue(p.Host.Match.Position[Squares.A1].Is(Side.Black, PieceType.Rook), "host took the guest's choice");
        }

        [Test]
        public void GuestAhead_DecisionBeforeHostAsks_IsKept()
        {
            var p = New("4k3/8/8/8/8/6K1/p7/R7 w - - 0 1");
            p.HostDuels.Force = p.GuestDuels.Force = DuelVerdict.Fail;
            p.GuestDuels.Promotion = PieceType.Rook;
            var slowHost = new TaskCompletionSource<bool>();
            p.HostDuels.Gate = slowHost.Task;
            Begin(p, p.Host, M(p.Host, "a1a2"));
            Assert.AreEqual(2, p.GuestDuels.Asked, "the guest already picked its defence and the promotion");
            slowHost.SetResult(true);
            p.Settle();
            p.AssertInSync();
            Assert.IsTrue(p.Host.Match.Position[Squares.A1].Is(Side.Black, PieceType.Rook));
        }

        [Test]
        public void ForgedInput_FromGuest_Ignored()
        {
            var p = New(KnightPawn);
            var waiting = new TaskCompletionSource<int>();
            p.GuestDuels.Choose = (side, step) => waiting.Task;
            Begin(p, p.Host, M(p.Host, "e3d5"));
            // The guest tries to answer the attacker's (already logged) step and a wrong step: both dropped.
            p.HostLink.Deliver(new NetEvent { Kind = NetKind.Input, Side = 1, Ref = 1, Step = 0, Value = 1 });
            p.HostLink.Deliver(new NetEvent { Kind = NetKind.Input, Side = 1, Ref = 1, Step = 5, Value = 3 });
            p.HostLink.Deliver(new NetEvent { Kind = NetKind.Input, Side = 1, Ref = 1, Step = 1, Value = 99 });
            Assert.AreEqual(SessionPhase.Dueling, p.Host.Phase);
            waiting.SetResult(2);
            p.Settle();
            p.AssertInSync();
            Assert.AreEqual(1, p.Host.Record.Turns.Count);
        }

        [Test]
        public void DrawOffer_Declined_ThenAccepted()
        {
            var p = New();
            p.Guest.OfferDraw(Side.Black);
            p.Settle();
            Assert.AreEqual(Side.White, p.Host.PendingDrawOfferTo);
            Assert.AreEqual(Side.White, p.Guest.PendingDrawOfferTo);
            p.Host.RespondDraw(false);
            p.Settle();
            Assert.IsNull(p.Guest.PendingDrawOfferTo);

            Play(p, p.Host, "e2e4");
            p.Host.OfferDraw(Side.White);
            p.Settle();
            Assert.AreEqual(Side.Black, p.Guest.PendingDrawOfferTo);
            p.Guest.RespondDraw(true);
            p.Settle();
            Assert.AreEqual(GameEndReason.DrawAgreement, p.Host.Match.Status.Reason);
            Assert.AreEqual(GameEndReason.DrawAgreement, p.Guest.Match.Status.Reason);
            Assert.AreEqual(SessionPhase.GameOver, p.Guest.Phase);
        }

        [Test]
        public void Takeback_RequestedByGuest_Accepted()
        {
            var p = New();
            Play(p, p.Host, "e2e4");
            Play(p, p.Guest, "e7e5");
            p.Guest.RequestTakeback(Side.Black);
            p.Settle();
            Assert.AreEqual(Side.White, p.Host.PendingTakebackTo);
            p.Host.RespondTakeback(true);
            p.Settle();
            Assert.AreEqual(1, p.Guest.Record.Turns.Count);
            p.AssertInSync();
            Play(p, p.Guest, "c7c5");
            p.AssertInSync();
        }

        [Test]
        public void TakebackAccepted_WhileDuelOpen_CancelsItOnBothSides()
        {
            var p = New(KnightPawn);
            Play(p, p.Host, "a2a3");
            Play(p, p.Guest, "a7a6");
            p.Guest.RequestTakeback(Side.Black);
            p.Settle();
            Assert.AreEqual(Side.White, p.Host.PendingTakebackTo);
            // White ignores the request and attacks; the guest (defender) is slow to pick.
            var waiting = new TaskCompletionSource<int>();
            p.GuestDuels.Choose = (side, step) => waiting.Task;
            Begin(p, p.Host, M(p.Host, "e3d5"));
            Assert.AreEqual(SessionPhase.Dueling, p.Guest.Phase);
            p.Host.RespondTakeback(true); // undo Black's a6 while the duel waits
            p.Settle();
            waiting.SetResult(0);
            p.Settle();
            p.AssertInSync();
            Assert.AreEqual(1, p.Guest.Record.Turns.Count);
            Assert.AreEqual(SessionPhase.AwaitingMove, p.Guest.Phase);
        }

        [Test]
        public void HostResigns_WhileGuestDecides_NoMoveRecorded()
        {
            var p = New(KnightPawn);
            var waiting = new TaskCompletionSource<int>();
            p.GuestDuels.Choose = (side, step) => waiting.Task;
            Begin(p, p.Host, M(p.Host, "e3d5"));
            p.Host.Resign(Side.White);
            p.Settle();
            waiting.SetResult(1);
            p.Settle();
            Assert.AreEqual(GameEndReason.Resignation, p.Guest.Match.Status.Reason);
            Assert.AreEqual(GameResult.BlackWins, p.Guest.Match.Status.Result);
            Assert.AreEqual(0, p.Guest.Record.Turns.Count);
            p.AssertInSync();
        }

        [Test]
        public void GuestResigns_ViaHost()
        {
            var p = New();
            p.Guest.Resign(Side.Black);
            Assert.AreNotEqual(SessionPhase.GameOver, p.Guest.Phase, "the host decides");
            p.Settle();
            Assert.AreEqual(GameResult.WhiteWins, p.Guest.Match.Status.Result);
            Assert.AreEqual(GameEndReason.Resignation, p.Guest.Match.Status.Reason);
        }

        [Test]
        public void Timeout_JudgedByHostOnly()
        {
            var p = New(tc: TimeControl.Minutes(1));
            Play(p, p.Host, "e2e4");
            Play(p, p.Guest, "e7e5");
            p.GuestTime.AdvanceSeconds(120);
            p.Guest.Tick();
            Assert.AreNotEqual(SessionPhase.GameOver, p.Guest.Phase, "the guest's own clock never ends the game");
            p.HostTime.AdvanceSeconds(61);
            p.Host.Tick();
            p.Settle();
            Assert.AreEqual(GameEndReason.Timeout, p.Guest.Match.Status.Reason);
            Assert.AreEqual(GameResult.BlackWins, p.Guest.Match.Status.Result);
        }

        [Test]
        public void HostFlagFalls_DuringDuel_GuestDropsTheMove()
        {
            var p = New(KnightPawn, tc: TimeControl.Minutes(1), rules: new RuleSet { ClockDuringDuel = ClockDuringDuel.ActorPays });
            Play(p, p.Host, "a2a3");
            Play(p, p.Guest, "a7a6");
            var waiting = new TaskCompletionSource<int>();
            p.GuestDuels.Choose = (side, step) => waiting.Task;
            Begin(p, p.Host, M(p.Host, "e3d5"));
            p.HostTime.AdvanceSeconds(70); // ActorPays: the defender's clock runs while they pick
            p.Host.Tick();
            Assert.AreEqual(GameEndReason.Timeout, p.Host.Match.Status.Reason);
            waiting.SetResult(1);
            p.Settle();
            Assert.AreEqual(SessionPhase.GameOver, p.Guest.Phase);
            Assert.AreEqual(p.Host.Match.Status.Reason, p.Guest.Match.Status.Reason);
            p.AssertInSync();
        }

        [Test]
        public void Clocks_FollowTheHost()
        {
            var p = New();
            Play(p, p.Host, "e2e4");
            Play(p, p.Guest, "e7e5");
            p.HostTime.AdvanceSeconds(20);
            p.GuestTime.AdvanceSeconds(3); // the guest's stopwatch is off
            Play(p, p.Host, "g1f3");
            Assert.AreEqual(p.Host.Clock.Remaining(Side.White), p.Guest.Clock.Remaining(Side.White));
            Assert.AreEqual(Side.Black, p.Guest.Clock.Running);
        }

        [Test]
        public void ReconnectingGuest_CatchesUpFromTheLog([Values(21UL, 22UL)] ulong seed)
        {
            var p = New(KnightPawn, seed: seed);
            Play(p, p.Host, "a2a3");
            Play(p, p.Guest, "a7a6");
            Play(p, p.Host, "e3d5");
            if (p.Host.Phase == SessionPhase.AwaitingMove && p.Host.Match.Position.SideToMove == Side.Black)
                Play(p, p.Guest, p.Guest.Match.LegalMoves.First().ToUci());
            // Mid-duel at the moment of reconnecting: the guest's decision is still open.
            var waiting = new TaskCompletionSource<int>();
            p.GuestDuels.Choose = (side, step) => waiting.Task;
            Move capture = p.Host.Match.LegalMoves.FirstOrDefault(m => p.Host.Match.NeedsDuel(m));
            bool midDuel = capture.From != capture.To && p.Host.CanMove(Side.White);
            if (midDuel) Begin(p, p.Host, capture);

            // A fresh guest (page reload) gets the whole log and catches up without any UI.
            var duels2 = new OnlineFakeDuels();
            var link2 = new TestLink { Other = p.HostLink };
            p.HostLink.Other = link2;
            var guest2 = new OnlineSession(new RuleSet(), TimeControl.Minutes(5, 2), new ManualTimeSource(), duels2, null, link2, false, Side.Black, "W", "B",
                catchUpSeq: p.Host.Log.Count, start: Fen.Parse(KnightPawn));
            guest2.Problem += m => Assert.Fail("guest2: " + m);
            guest2.Start();
            var waiting2 = new TaskCompletionSource<int>();
            duels2.Choose = (side, step) => waiting2.Task;
            foreach (NetEvent e in p.Host.Log) p.HostLink.Send(e.Clone());
            p.HostLink.Send(p.Host.ClockNow());
            p.Guest = guest2;
            p.GuestDuels = duels2;
            p.GuestLink = link2;
            p.Settle();
            Assert.IsFalse(guest2.FastForward);
            Assert.AreEqual(midDuel ? 1 : 0, duels2.Asked, "only the open decision reaches the UI");
            waiting2.TrySetResult(3);
            p.Settle();
            p.AssertInSync();
            Assert.AreEqual(p.Host.Clock.Remaining(Side.White), guest2.Clock.Remaining(Side.White));
        }

        [Test]
        public void OpponentGone_PastGrace_Wins()
        {
            var p = New();
            Play(p, p.Host, "e2e4");
            p.HostLink.Connected = false;
            p.Host.Tick();
            p.HostTime.AdvanceSeconds(30);
            p.Host.Tick();
            Assert.AreEqual(TimeSpan.FromSeconds(30), p.Host.OpponentAway);
            p.HostTime.AdvanceSeconds(31);
            p.Host.Tick();
            Assert.AreEqual(GameEndReason.OpponentLeft, p.Host.Match.Status.Reason);
            Assert.AreEqual(GameResult.WhiteWins, p.Host.Match.Status.Result);
        }

        [Test]
        public void GuestNeverDeclares_HostRunsTheGame()
        {
            var p = New();
            Play(p, p.Host, "e2e4");
            p.GuestLink.Connected = false;
            p.Guest.Tick();
            p.GuestTime.AdvanceSeconds(90);
            p.Guest.Tick();
            Assert.AreNotEqual(SessionPhase.GameOver, p.Guest.Phase, "a guest waits for the host role, it does not win");
            Assert.AreEqual(TimeSpan.FromSeconds(90), p.Guest.OpponentAway);
        }

        [Test]
        public void HostOffline_DoesNotDeclare()
        {
            var p = New();
            Play(p, p.Host, "e2e4");
            p.HostLink.Connected = false;
            p.HostLink.SelfOnline = false;
            p.Host.Tick();
            p.HostTime.AdvanceSeconds(90);
            p.Host.Tick();
            Assert.AreNotEqual(SessionPhase.GameOver, p.Host.Phase, "its own connection is down: it cannot tell who left");
        }

        /// <summary>The host vanishes (nothing more gets through); the guest takes over; the old host comes back as a guest.</summary>
        static OnlineSession HostVanishes_GuestTakesOver(Pair p)
        {
            p.HostLink.Drop();
            p.HostLink.Connected = p.GuestLink.Connected = false;
            p.Guest.PromoteToHost();
            Assert.IsTrue(p.Guest.IsHost);
            return p.Guest;
        }

        /// <summary>The old host joins the new host as a fresh guest and replays its log.</summary>
        static void OldHostReturns(Pair p, OnlineSession newHost, OnlineFakeDuels duels = null)
        {
            Side side = newHost.LocalSide.Opponent();
            var link = new TestLink { Other = p.GuestLink };
            p.GuestLink.Other = link;
            p.GuestLink.Connected = link.Connected = true;
            var back = new OnlineSession(new RuleSet(), TimeControl.Minutes(5, 2), new ManualTimeSource(), duels ?? new OnlineFakeDuels(), null, link,
                false, side, "W", "B", catchUpSeq: newHost.Log.Count, start: newHost.Record.PositionAfter(-1));
            back.Problem += m => Assert.Fail("old host: " + m);
            back.Start();
            foreach (NetEvent e in newHost.Log) p.GuestLink.Send(e.Clone());
            p.GuestLink.Send(newHost.ClockNow());
            p.Host = newHost;
            p.HostLink = p.GuestLink;
            p.Guest = back;
            p.GuestLink = link;
            p.Settle();
        }

        [Test]
        public void HostGone_GuestTakesOver_OldHostRejoinsAndPlaysOn()
        {
            var p = New();
            Play(p, p.Host, "e2e4");
            Play(p, p.Guest, "e7e5");
            Play(p, p.Host, "g1f3");
            OnlineSession host = HostVanishes_GuestTakesOver(p);
            Play(p, host, "b8c6"); // the new host (Black) moves on its own
            OldHostReturns(p, host);
            p.AssertInSync();
            Assert.AreEqual(4, p.Guest.Record.Turns.Count);
            Play(p, p.Guest, "f1b5"); // the old host, now a guest, plays White through the new host
            p.AssertInSync();
            Assert.AreEqual(5, p.Host.Record.Turns.Count);
        }

        [Test]
        public void HostGone_BeforeApplied_NewHostFinishesTheMove()
        {
            var p = New(KnightPawn);
            var waiting = new TaskCompletionSource<int>();
            p.GuestDuels.Choose = (side, step) => waiting.Task;
            Begin(p, p.Host, M(p.Host, "e3d5"));
            OnlineSession host = HostVanishes_GuestTakesOver(p);
            Assert.AreEqual(SessionPhase.Dueling, host.Phase, "still choosing the defence");
            waiting.SetResult(2); // the pick now goes into the new host's own log
            Assert.AreEqual(1, host.Record.Turns.Count, "the capture is written down without the old host");
            Assert.AreEqual(NetKind.Applied, host.Log[host.Log.Count - 1].Kind);
            OldHostReturns(p, host);
            p.AssertInSync();
        }

        [Test]
        public void HostGone_AfterGuestPicked_ThePickCounts()
        {
            var p = New(KnightPawn);
            Begin(p, p.Host, M(p.Host, "e3d5")); // reference: the same capture with nobody vanishing
            var q = New(KnightPawn);
            var hold = new TaskCompletionSource<bool>();
            q.HostDuels.Gate = hold.Task;
            Assert.IsFalse(q.Host.SubmitMove(M(q.Host, "e3d5")).IsFaulted);
            q.HostLink.Flush();          // Move + the host's attack decision reach the guest
            q.GuestLink.Drop();          // the guest's pick is lost with the host
            q.HostLink.Drop();
            OnlineSession host = HostVanishes_GuestTakesOver(q);
            Assert.AreEqual(1, host.Record.Turns.Count);
            Assert.AreEqual(p.Host.LastDuel.Turn.Verdict, host.LastDuel.Turn.Verdict, "same seed, same pick, same verdict");
        }

        [Test]
        public void HostGone_GuestMoveInFlight_IsPlayed()
        {
            var p = New(hostSide: Side.Black);
            Assert.IsTrue(p.Guest.SubmitMove(M(p.Guest, "d2d4")).Result);
            p.GuestLink.Drop(); // the move never reached the host
            OnlineSession host = HostVanishes_GuestTakesOver(p);
            Assert.AreEqual(1, host.Record.Turns.Count);
            Assert.AreEqual(NetKind.Move, host.Log[0].Kind);
        }

        [Test]
        public void GuestMoveSent_UnrelatedEventFirst_MoveStillPlayedOnTakeover()
        {
            var p = New(hostSide: Side.Black);
            Play(p, p.Guest, "e2e4");
            Play(p, p.Host, "e7e5");
            p.Host.OfferDraw(Side.Black);
            Assert.IsTrue(p.Guest.SubmitMove(M(p.Guest, "d2d4")).Result); // sent before the offer arrives
            p.GuestLink.Drop();                                              // …and lost with the host
            p.HostLink.Flush();                                              // the offer still gets through
            Assert.AreEqual(Side.White, p.Guest.PendingDrawOfferTo);
            OnlineSession host = HostVanishes_GuestTakesOver(p);
            Assert.AreEqual(3, host.Record.Turns.Count, "the unrelated offer did not make the guest forget its move");
        }

        [Test]
        public void SuspendedCopy_PlaysAndJudgesNothing()
        {
            var p = New(tc: TimeControl.Minutes(1));
            Play(p, p.Host, "e2e4");
            Play(p, p.Guest, "e7e5");
            p.Host.Suspend();
            Assert.IsFalse(p.Host.CanMove(Side.White));
            Assert.IsFalse(p.Host.SubmitMove(M(p.Host, "g1f3")).Result);
            p.HostLink.Connected = false;
            p.HostTime.AdvanceSeconds(300);
            p.Host.Tick();
            Assert.AreNotEqual(SessionPhase.GameOver, p.Host.Phase, "no timeout, no opponent-left win from a copy that stepped down");
        }

        [Test]
        public void NetEvent_JsonRoundTrip_KeepsEverything()
        {
            var e = new NetEvent { Kind = NetKind.Applied, Seq = 42, Side = 1, Ref = 7, Step = 2, Value = -1, DuelSeed = long.MinValue + 3, Hash = -12345678901234L, Result = 2, Reason = 9 }
                .WithMove(new Move(12, 28, MoveFlags.Capture, PieceType.Knight))
                .WithClock(new ClockSnapshot { White = TimeSpan.FromMilliseconds(12345.6), Black = TimeSpan.FromSeconds(3), Running = 1 });
            NetEvent back = JsonUtility.FromJson<NetEvent>(JsonUtility.ToJson(e));
            Assert.AreEqual(e.ToString(), back.ToString());
            Assert.AreEqual(e.Move, back.Move);
            Assert.AreEqual(e.DuelSeed, back.DuelSeed);
            Assert.AreEqual(e.Hash, back.Hash);
            Assert.AreEqual(e.ClockSnapshot.White, back.ClockSnapshot.White);
            Assert.AreEqual(e.ClockSnapshot.Running, back.ClockSnapshot.Running);
            Assert.AreEqual(e.Reason, back.Reason);
        }
    }
}
