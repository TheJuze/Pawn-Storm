using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PawnStorm.Core
{
    /// <summary>
    /// One side of a game between two devices. Both devices run this session with the same rules; the host is the
    /// sequencer. Every change is applied on the host first and appended to its log (<see cref="NetEvent.Seq"/>), which
    /// is streamed to the guest. The guest never applies its own intents: it sends them to the host and plays only what
    /// comes back in the log, so both devices process the same events in the same order.
    /// <para>Duels are reproducible on both devices: each move carries a duel seed drawn by the host, and every human
    /// decision inside the duel is a logged Input (<see cref="IDuelInputs"/>). The host is authoritative for clocks
    /// (snapshots ride on Applied, TakebackAnswer and GameOver) and is the only one that judges timeouts.</para>
    /// <para>The guest applies the log head-first: a Move only when no move is in flight; Input / Applied go to the
    /// duel / move waiting for them; everything else at once (a GameOver or an accepted takeback cancels a duel in
    /// flight, as it did on the host). After handing over Applied the guest waits until the move is in its record.</para>
    /// <para>Host migration: the guest keeps a copy of the log, so when the host is gone for good it can take over
    /// (<see cref="PromoteToHost"/>): it finishes what the old host never confirmed and goes on as the host. The old
    /// host comes back as a guest and replays the log. The host role does not need a local player in principle, which
    /// is what a dedicated server would run.</para>
    /// </summary>
    public sealed class OnlineSession : GameSessionBase, IDuelInputs
    {
        /// <summary>How long a lost opponent may stay away before the game is theirs to lose.</summary>
        public static readonly TimeSpan Grace = TimeSpan.FromSeconds(60);

        sealed class PendingInput
        {
            public Side Side;
            public int Ref, Step;
            public Func<int, bool> Valid;
            public readonly TaskCompletionSource<int> Tcs = new TaskCompletionSource<int>();
        }

        readonly IOnlineLink _link;
        readonly ITimeSource _time;
        readonly SeededRandom _seeds;
        readonly List<NetEvent> _log = new List<NetEvent>();
        readonly Queue<NetEvent> _queue = new Queue<NetEvent>();
        readonly TaskCompletionSource<bool> _caughtUp = new TaskCompletionSource<bool>();
        int _catchUpSeq;

        // The move being played: its log seq, duel seed and the next decision index.
        int _moveRef;
        ulong _duelSeed;
        int _step;
        PendingInput _pending;
        /// <summary>Host: guest decisions for the current move that came before the host's duel asked for them (a slower or throttled host).</summary>
        readonly Dictionary<int, NetEvent> _earlyInputs = new Dictionary<int, NetEvent>();

        // Guest state.
        NetEvent _currentMove, _applied;
        TaskCompletionSource<NetEvent> _appliedWaiter;
        bool _moveInFlight, _paused, _pumping, _moveSent, _promote;
        /// <summary>This copy stepped down (the game moved to the other device): nothing is played or judged here any more.</summary>
        bool _suspended;
        int _receivedSeq, _consumedSeq;
        /// <summary>Guest: sent to the host and not yet back in the log; a promoted guest plays them itself.</summary>
        Move? _sentMove;
        NetEvent _sentInput;

        int _drawRef, _takebackRef;
        TimeSpan? _peerLostAt;
        bool _desynced;

        /// <summary>This device runs the game (it created it, or took it over from a host that was gone).</summary>
        public bool IsHost { get; private set; }
        public Side LocalSide { get; }
        Side Remote => LocalSide.Opponent();

        /// <summary>The game's log so far: written here by the host, a received copy on the guest. A (re)joining guest gets all of it.</summary>
        public IReadOnlyList<NetEvent> Log => _log;

        /// <summary>How long the opponent has been disconnected, or null while connected.</summary>
        public TimeSpan? OpponentAway => _peerLostAt.HasValue ? _time.Now - _peerLostAt.Value : (TimeSpan?)null;

        /// <summary>Something went wrong that the player cannot fix (desync, exception in a move); for the log.</summary>
        public event Action<string> Problem;

        /// <param name="seed">Host: secret seed for the duel seeds (the guest gets each one with its move). Guest: unused.</param>
        /// <param name="catchUpSeq">Guest: log length at the time of joining; events up to it are replayed without UI.</param>
        public OnlineSession(RuleSet rules, TimeControl timeControl, ITimeSource time, IDuelInteraction duels,
                             IReadOnlyList<IDuelResolver> resolvers, IOnlineLink link, bool isHost, Side localSide,
                             string whiteName, string blackName, ulong seed = 0, int catchUpSeq = 0, Position start = null)
            : base(rules,
                   new PlayerInfo(whiteName, localSide == Side.White ? PlayerKind.Human : PlayerKind.Remote),
                   new PlayerInfo(blackName, localSide == Side.Black ? PlayerKind.Human : PlayerKind.Remote),
                   timeControl, time, new SeededRandom(seed), duels, resolvers, start)
        {
            _link = link ?? throw new ArgumentNullException(nameof(link));
            _time = time;
            IsHost = isHost;
            LocalSide = localSide;
            _seeds = new SeededRandom(seed ^ 0x5DEECE66DUL);
            _catchUpSeq = isHost ? 0 : catchUpSeq;
            if (_catchUpSeq <= 0) _caughtUp.TrySetResult(true);
            _link.Received += OnReceived;
        }

        /// <summary>Stops listening to the link (the screen is closing).</summary>
        public void Detach() => _link.Received -= OnReceived;

        /// <summary>
        /// Drops this copy of the game without ending it (a fresh copy replays the host's log after a reconnect):
        /// stops listening and cancels a duel in flight, so its mini-game closes. Nothing is sent or recorded.
        /// </summary>
        public void Close()
        {
            Detach();
            Invalidate();
        }

        /// <summary>
        /// The game moved to the other device while this one was away: this copy stops (no moves, no clock judgement,
        /// duel cancelled) until a fresh copy arrives from the new host.
        /// </summary>
        public void Suspend()
        {
            _suspended = true;
            Close();
            RaiseChanged();
        }

        public bool Suspended => _suspended;

        /// <summary>The host's clocks now; sent to a guest after its catch-up batch.</summary>
        public NetEvent ClockNow() => new NetEvent { Kind = NetKind.Clock }.WithClock(Clock.Snapshot());

        public bool FastForward => !IsHost && _consumedSeq < _catchUpSeq;

        // ---- intents from this device ----

        public override bool CanMove(Side side) =>
            !_suspended && base.CanMove(side) && (IsHost || (!_moveInFlight && !_moveSent && _queue.Count == 0));

        public override Task<bool> SubmitMove(Move move)
        {
            if (_suspended) return Task.FromResult(false);
            if (IsHost) return base.SubmitMove(move);
            if (!CanMove(LocalSide) || !Match.IsLegal(move)) return Task.FromResult(false);
            _moveSent = true;
            _sentMove = move;
            Send(new NetEvent { Kind = NetKind.Move }.WithMove(move));
            RaiseChanged();
            return Task.FromResult(true);
        }

        public override void OfferDraw(Side side)
        {
            if (side != LocalSide || _suspended) return;
            if (IsHost) HostOfferDraw(side);
            else if (CanOfferDraw(side)) Send(new NetEvent { Kind = NetKind.DrawOffer });
        }

        public override void RespondDraw(bool accept)
        {
            if (PendingDrawOfferTo != LocalSide || _suspended) return;
            if (IsHost) HostRespondDraw(accept);
            else
            {
                Send(new NetEvent { Kind = NetKind.DrawAnswer, Ref = _drawRef, Value = accept ? 1 : 0 });
                PendingDrawOfferTo = null; // answered here; the host's verdict comes back in the log
                RaiseChanged();
            }
        }

        public override void RequestTakeback(Side side)
        {
            if (side != LocalSide || _suspended) return;
            if (IsHost) HostRequestTakeback(side);
            else if (CanRequestTakeback(side)) Send(new NetEvent { Kind = NetKind.TakebackRequest });
        }

        public override void RespondTakeback(bool accept)
        {
            if (PendingTakebackTo != LocalSide || _suspended) return;
            if (IsHost) HostRespondTakeback(accept);
            else
            {
                Send(new NetEvent { Kind = NetKind.TakebackAnswer, Ref = _takebackRef, Value = accept ? 1 : 0 });
                PendingTakebackTo = null;
                RaiseChanged();
            }
        }

        public override void Resign(Side side)
        {
            if (side != LocalSide || _suspended) return;
            if (IsHost) base.Resign(side);
            else if (Phase != SessionPhase.GameOver) Send(new NetEvent { Kind = NetKind.Resign });
        }

        public override void Abort()
        {
            if (_suspended) return;
            if (IsHost) base.Abort();
            else if (CanAbort) Send(new NetEvent { Kind = NetKind.Abort });
        }

        public override void Tick()
        {
            if (_suspended) return;
            base.Tick();
            if (Phase == SessionPhase.GameOver) return;
            if (_link.PeerConnected)
            {
                if (!_peerLostAt.HasValue) return;
                _peerLostAt = null;
                RaiseChanged();
                return;
            }
            if (!_peerLostAt.HasValue)
            {
                _peerLostAt = _time.Now;
                RaiseChanged();
            }
            // Only the device that runs the game decides, and only while it is online itself: a guest waits for the
            // host role to come to it, and a device whose own connection is down cannot tell who left.
            else if (IsHost && _link.Online && _time.Now - _peerLostAt.Value >= Grace)
                Finish(GameStatus.Win(LocalSide, GameEndReason.OpponentLeft));
        }

        void Send(NetEvent e)
        {
            e.Side = (int)LocalSide;
            _link.Send(e);
        }

        // ---- host: validated changes, applied and logged ----

        int Append(NetEvent e)
        {
            e.Seq = _log.Count + 1;
            _log.Add(e);
            _link.Send(e);
            return e.Seq;
        }

        void HostOfferDraw(Side side)
        {
            if (!CanOfferDraw(side) || FlagFell()) return;
            base.OfferDraw(side);
            _drawRef = Append(new NetEvent { Kind = NetKind.DrawOffer, Side = (int)side });
        }

        void HostRespondDraw(bool accept)
        {
            if (FlagFell()) return;
            Side to = PendingDrawOfferTo.Value;
            base.RespondDraw(accept); // an accepted draw is logged as GameOver by OnFinished
            if (!accept) Append(new NetEvent { Kind = NetKind.DrawAnswer, Side = (int)to, Ref = _drawRef, Value = 0 });
        }

        void HostRequestTakeback(Side side)
        {
            if (!CanRequestTakeback(side) || FlagFell()) return;
            base.RequestTakeback(side);
            _takebackRef = Append(new NetEvent { Kind = NetKind.TakebackRequest, Side = (int)side });
        }

        void HostRespondTakeback(bool accept)
        {
            if (FlagFell()) return;
            Side to = PendingTakebackTo.Value;
            base.RespondTakeback(accept);
            Append(new NetEvent { Kind = NetKind.TakebackAnswer, Side = (int)to, Ref = _takebackRef, Value = accept ? 1 : 0 }
                .WithClock(Clock.Snapshot()));
        }

        /// <summary>Host: an intent from the guest, checked against the host's state; anything stale is dropped.</summary>
        void HostReceive(NetEvent e)
        {
            Side s = Remote;
            if (e.Side != (int)s) return;
            switch (e.Kind)
            {
                case NetKind.Move:
                    Move m = e.Move;
                    if (Phase == SessionPhase.AwaitingMove && Match.Position.SideToMove == s && Match.IsLegal(m)) Observe(PlayMove(m));
                    break;
                case NetKind.Input:
                    PendingInput p = _pending;
                    if (p != null && p.Side == s && p.Ref == e.Ref && p.Step == e.Step)
                    {
                        if (p.Valid != null && !p.Valid(e.Value)) return;
                        _pending = null;
                        Append(new NetEvent { Kind = NetKind.Input, Side = (int)s, Ref = e.Ref, Step = e.Step, Value = e.Value });
                        p.Tcs.TrySetResult(e.Value);
                    }
                    // The guest is ahead of this device's duel: keep the decision until the duel asks for it.
                    else if (e.Ref == _moveRef && e.Step >= _step && Phase != SessionPhase.GameOver) _earlyInputs[e.Step] = e;
                    break;
                case NetKind.DrawOffer:
                    HostOfferDraw(s);
                    break;
                case NetKind.DrawAnswer:
                    if (PendingDrawOfferTo == s && e.Ref == _drawRef) HostRespondDraw(e.Value == 1);
                    break;
                case NetKind.TakebackRequest:
                    HostRequestTakeback(s);
                    break;
                case NetKind.TakebackAnswer:
                    if (PendingTakebackTo == s && e.Ref == _takebackRef) HostRespondTakeback(e.Value == 1);
                    break;
                case NetKind.Resign:
                    base.Resign(s);
                    break;
                case NetKind.Abort:
                    base.Abort();
                    break;
            }
        }

        async void Observe(Task<bool> move)
        {
            try { await move; }
            catch (Exception ex) { Problem?.Invoke(ex.ToString()); }
        }

        // ---- hooks into the shared game flow ----

        protected override void OnMoveStarted(Move move)
        {
            _step = 0;
            _earlyInputs.Clear();
            if (IsHost)
            {
                _duelSeed = _seeds.NextULong();
                _moveRef = Append(new NetEvent { Kind = NetKind.Move, Side = (int)Match.Position.SideToMove, DuelSeed = unchecked((long)_duelSeed) }.WithMove(move));
            }
            else
            {
                _duelSeed = unchecked((ulong)_currentMove.DuelSeed);
                _moveRef = _currentMove.Seq;
            }
        }

        protected override IRandom DuelRandom() => new SeededRandom(_duelSeed);

        protected override IDuelInputs DuelInputs => this;

        protected override async Task<PieceType> ChooseDefenderPromotion(Side owner, int square, CancellationToken ct)
        {
            int v = await Decide(owner, async t => (int)await Duels.ChooseDefenderPromotionAsync(owner, square, t),
                v => v == (int)PieceType.Queen || v == (int)PieceType.Rook || v == (int)PieceType.Bishop || v == (int)PieceType.Knight, ct);
            return (PieceType)v;
        }

        protected override async Task<bool> ConfirmMove(Move move, DuelVerdict verdict, CancellationToken ct)
        {
            if (IsHost) return true;
            var waiter = new TaskCompletionSource<NetEvent>();
            _appliedWaiter = waiter;
            using (ct.Register(() => waiter.TrySetCanceled()))
            {
                Pump();
                _applied = await waiter.Task;
                return true;
            }
        }

        protected override void OnMoveApplied(PlyRecord ply)
        {
            if (IsHost)
            {
                Append(new NetEvent { Kind = NetKind.Applied, Side = (int)ply.Turn.MoverSide, Hash = unchecked((long)ply.Turn.HashAfter), Value = (int)ply.Turn.Verdict }
                    .WithClock(Clock.Snapshot()));
                return;
            }
            NetEvent a = _applied;
            _applied = null;
            if (a == null) return;
            if (a.Hash != unchecked((long)ply.Turn.HashAfter) || a.Value != (int)ply.Turn.Verdict)
            {
                Desync($"after {ply.Turn.Move}: host verdict {(DuelVerdict)a.Value}, here {ply.Turn.Verdict}");
                return;
            }
            if (a.HasClock) Clock.Restore(a.ClockSnapshot);
        }

        /// <summary>The host judges timeouts, but not while its own connection is down (the opponent's move may be on its way).</summary>
        protected override bool JudgesFlags => IsHost && !_suspended && _link.Online;

        protected override void OnFinished(GameStatus status)
        {
            if (!IsHost) return;
            Append(new NetEvent { Kind = NetKind.GameOver, Result = (int)status.Result, Reason = (int)status.Reason }.WithClock(Clock.Snapshot()));
        }

        // ---- duel decisions (IDuelInputs) ----

        public async Task<int> Decide(Side side, Func<CancellationToken, Task<int>> chooseHere, Func<int, bool> valid, CancellationToken ct)
        {
            int step = _step++;
            int moveRef = _moveRef;
            if (IsHost && side == LocalSide)
            {
                int v = await chooseHere(ct);
                ct.ThrowIfCancellationRequested();
                Append(new NetEvent { Kind = NetKind.Input, Side = (int)side, Ref = moveRef, Step = step, Value = v });
                return v;
            }

            if (IsHost && _earlyInputs.TryGetValue(step, out NetEvent early))
            {
                _earlyInputs.Remove(step);
                if (early.Side == (int)side && (valid == null || valid(early.Value)))
                {
                    Append(new NetEvent { Kind = NetKind.Input, Side = (int)side, Ref = moveRef, Step = step, Value = early.Value });
                    return early.Value;
                }
            }

            var pending = new PendingInput { Side = side, Ref = moveRef, Step = step, Valid = valid };
            _pending = pending;
            try
            {
                using (ct.Register(() => pending.Tcs.TrySetCanceled()))
                {
                    if (!IsHost)
                    {
                        Pump();
                        // Catching up: the decision may still be in the log; only past its end does the UI ask.
                        while (FastForward && !pending.Tcs.Task.IsCompleted)
                            await Task.WhenAny(pending.Tcs.Task, _caughtUp.Task);
                        if (side == LocalSide && !pending.Tcs.Task.IsCompleted)
                        {
                            int v = await chooseHere(ct);
                            ct.ThrowIfCancellationRequested();
                            if (IsHost && !pending.Tcs.Task.IsCompleted)
                            {
                                // Took over the game while this player was choosing: the choice goes into our own log.
                                _pending = null;
                                Append(new NetEvent { Kind = NetKind.Input, Side = (int)side, Ref = moveRef, Step = step, Value = v });
                                return v;
                            }
                            _sentInput = new NetEvent { Kind = NetKind.Input, Side = (int)side, Ref = moveRef, Step = step, Value = v };
                            Send(new NetEvent { Kind = NetKind.Input, Ref = moveRef, Step = step, Value = v });
                        }
                    }
                    return await pending.Tcs.Task;
                }
            }
            finally
            {
                if (_pending == pending) _pending = null;
            }
        }

        // ---- guest: playing the host's log ----

        void OnReceived(NetEvent e)
        {
            if (IsHost)
            {
                HostReceive(e);
                return;
            }
            if (e.Seq > 0)
            {
                if (e.Seq <= _receivedSeq) return; // resent after a reconnect
                if (e.Seq != _receivedSeq + 1)
                {
                    Desync($"log gap: got #{e.Seq} after #{_receivedSeq}");
                    return;
                }
                _receivedSeq = e.Seq;
                _log.Add(e); // kept: this device may have to take the game over
            }
            else if (e.Kind != NetKind.Clock) return;
            _queue.Enqueue(e);
            Pump();
        }

        void Pump()
        {
            if (_pumping || IsHost) return; // the running loop looks again after each step
            _pumping = true;
            try
            {
                while (!_paused && _queue.Count > 0 && PumpOne()) { }
            }
            finally
            {
                _pumping = false;
            }
            TryPromote();
        }

        /// <summary>Applies the head of the queue if it can be applied now; false = wait.</summary>
        bool PumpOne()
        {
            NetEvent e = _queue.Peek();
            switch (e.Kind)
            {
                case NetKind.Move:
                    if (_moveInFlight) return false;
                    Consume();
                    ForgetSentMove(); // ours or not, the move this player sent is settled by it
                    if (Phase == SessionPhase.GameOver) return true;
                    if (Phase != SessionPhase.AwaitingMove || Match.Position.SideToMove != (Side)e.Side || !Match.IsLegal(e.Move))
                    {
                        Desync($"move {e.Move} not playable here");
                        return true;
                    }
                    _currentMove = e;
                    _moveInFlight = true;
                    RunMove(e.Move);
                    return true;

                case NetKind.Input:
                    PendingInput p = _pending;
                    if (p == null) return false; // the duel has not asked yet
                    Consume();
                    if (p.Side != (Side)e.Side || p.Ref != e.Ref || p.Step != e.Step)
                    {
                        Desync($"input #{e.Seq} for step {e.Step}, duel waits for step {p.Step}");
                        return true;
                    }
                    _pending = null;
                    p.Tcs.TrySetResult(e.Value);
                    return true;

                case NetKind.Applied:
                    TaskCompletionSource<NetEvent> w = _appliedWaiter;
                    if (w == null)
                    {
                        if (_moveInFlight) return false; // still animating
                        Consume();
                        Desync("applied without a move");
                        return true;
                    }
                    Consume();
                    _appliedWaiter = null;
                    _paused = true; // until the move is in the record
                    w.TrySetResult(e);
                    return true;

                case NetKind.DrawOffer:
                    Consume();
                    _drawRef = e.Seq;
                    base.OfferDraw((Side)e.Side);
                    return true;

                case NetKind.DrawAnswer:
                    Consume();
                    PendingDrawOfferTo = (Side)e.Side; // may have been cleared here when this device answered
                    base.RespondDraw(false);
                    return true;

                case NetKind.TakebackRequest:
                    Consume();
                    _takebackRef = e.Seq;
                    base.RequestTakeback((Side)e.Side);
                    return true;

                case NetKind.TakebackAnswer:
                    Consume();
                    if (e.Value == 1) ForgetSentMove();
                    PendingTakebackTo = (Side)e.Side;
                    base.RespondTakeback(e.Value == 1);
                    if (e.HasClock) Clock.Restore(e.ClockSnapshot);
                    RaiseChanged();
                    return true;

                case NetKind.GameOver:
                    Consume();
                    ForgetSentMove();
                    if (e.HasClock) Clock.Restore(e.ClockSnapshot);
                    Finish(new GameStatus((GameResult)e.Result, (GameEndReason)e.Reason, false));
                    if (!Match.Status.IsOver) RaiseChanged();
                    return true;

                case NetKind.Clock:
                    Consume();
                    if (Phase != SessionPhase.GameOver && e.HasClock) Clock.Restore(e.ClockSnapshot);
                    RaiseChanged();
                    return true;

                default:
                    Consume();
                    return true;
            }
        }

        void Consume()
        {
            NetEvent e = _queue.Dequeue();
            if (e.Seq <= 0) return;
            _consumedSeq = e.Seq;
            if (_consumedSeq >= _catchUpSeq) _caughtUp.TrySetResult(true);
        }

        void ForgetSentMove()
        {
            _moveSent = false;
            _sentMove = null;
        }

        async void RunMove(Move move)
        {
            try { await PlayMove(move); }
            catch (Exception ex) { Problem?.Invoke(ex.ToString()); }
            finally
            {
                _moveInFlight = false;
                _paused = false;
                _currentMove = null;
                Pump();
            }
        }

        // ---- host migration ----

        /// <summary>
        /// Guest: the host is gone for good and this device now runs the game. The rest of the received log is played
        /// first; then whatever the old host never confirmed is decided here: the move in flight is written down, a
        /// decision this player already sent is logged, a move this player sent is played. The old host may come back as
        /// a guest (it replays the log); if it does not, the usual grace ends the game in this player's favour.
        /// </summary>
        public void PromoteToHost()
        {
            if (IsHost) return;
            _promote = true;
            TryPromote();
        }

        void TryPromote()
        {
            if (!_promote || _queue.Count > 0 || _paused) return;
            _promote = false;
            IsHost = true;
            _catchUpSeq = 0; // what never arrived is not part of the game any more
            _caughtUp.TrySetResult(true);

            TaskCompletionSource<NetEvent> applied = _appliedWaiter;
            _appliedWaiter = null;
            applied?.TrySetResult(null); // ConfirmMove goes on; OnMoveApplied now logs Applied as the host

            PendingInput p = _pending;
            NetEvent sent = _sentInput;
            _sentInput = null;
            if (p != null && sent != null && p.Side == LocalSide && sent.Ref == p.Ref && sent.Step == p.Step)
            {
                _pending = null;
                Append(new NetEvent { Kind = NetKind.Input, Side = sent.Side, Ref = sent.Ref, Step = sent.Step, Value = sent.Value });
                p.Tcs.TrySetResult(sent.Value);
            }

            Move? move = _sentMove;
            _sentMove = null;
            _moveSent = false;
            if (move.HasValue && !_moveInFlight && Phase == SessionPhase.AwaitingMove && Match.Position.SideToMove == LocalSide && Match.IsLegal(move.Value))
                Observe(PlayMove(move.Value));
            RaiseChanged();
        }

        void Desync(string what)
        {
            if (_desynced) return;
            _desynced = true;
            Problem?.Invoke("Online game out of sync: " + what);
            Notify(new Msg("online.desync"));
            Finish(GameStatus.Draw(GameEndReason.Aborted));
        }
    }
}
