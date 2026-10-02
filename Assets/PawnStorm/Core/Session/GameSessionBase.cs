using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PawnStorm.Core
{
    /// <summary>
    /// Shared game flow (PLAN R6): phases, duels through <see cref="IDuelInteraction"/>, clock control, draw offers,
    /// takebacks, resign/abort, flag detection. Every async step checks a version number; a result that arrives after
    /// takeback, resignation, abort or timeout is discarded.
    /// Default behaviour = two humans on one device; subclasses override the request/offer hooks.
    /// </summary>
    public abstract class GameSessionBase : IGameSession
    {
        /// <summary>A side may offer a draw again only this many half-moves (3 moves) after its previous offer.</summary>
        public const int DrawOfferCooldownPlies = 6;

        protected readonly IDuelInteraction Duels;
        protected readonly IRandom Random;
        readonly IReadOnlyList<IDuelResolver> _resolvers;
        readonly PlayerInfo[] _players;
        readonly int[] _lastDrawOfferPly = { int.MinValue / 2, int.MinValue / 2 };
        readonly bool[] _takebackBlocked = new bool[2];
        Side _takebackRequester;
        int _version;
        int _duelCounter;
        /// <summary>Id of the duel whose mini-game may currently report actors (0 = none).</summary>
        int _activeDuel;
        CancellationTokenSource _cts = new CancellationTokenSource();
        /// <summary>Mini-games drawn for captures the attacker then withdrew (this position): a retry gets the same one (no rerolling the game).</summary>
        readonly Dictionary<(ulong hash, int from, int to), IDuelResolver> _withdrawn = new Dictionary<(ulong, int, int), IDuelResolver>();

        public GameRecord Record { get; }
        public Match Match => Record.Match;
        public RuleSet Rules => Record.Rules;
        public ChessClock Clock { get; }
        public SessionPhase Phase { get; private set; }
        public PlyRecord LastDuel { get; private set; }
        public Side? PendingDrawOfferTo { get; protected set; }
        public Side? PendingTakebackTo { get; protected set; }
        public event Action Changed;
        public event Action<Msg> Notice;

        public void Start()
        {
            if (Phase != SessionPhase.GameOver) OnPositionReady();
        }

        protected void Notify(Msg message) => Notice?.Invoke(message);

        /// <summary>Clocks run only once both sides have made their first move (as on lichess).</summary>
        public bool ClockStarted => Record.BothSidesMoved;

        protected GameSessionBase(RuleSet rules, PlayerInfo white, PlayerInfo black, TimeControl timeControl, ITimeSource time,
                                  IRandom random, IDuelInteraction duels, IReadOnlyList<IDuelResolver> resolvers, Position start = null)
        {
            _resolvers = resolvers != null && resolvers.Count > 0 ? resolvers : new IDuelResolver[] { new InstantResolver() };
            Record = new GameRecord(NormalizeMiniGame(rules, _resolvers), start);
            _players = new[] { white, black };
            Clock = new ChessClock(timeControl, time);
            Random = random ?? throw new ArgumentNullException(nameof(random));
            Duels = duels ?? throw new ArgumentNullException(nameof(duels));
            Phase = Match.Status.IsOver ? SessionPhase.GameOver : SessionPhase.AwaitingMove;
        }

        /// <summary>
        /// A Specific mini-game that is not available falls back to the first available one; the rules are rewritten to
        /// name it so rule checks that depend on the mini-game (ties in legality) match the game really played.
        /// </summary>
        static RuleSet NormalizeMiniGame(RuleSet rules, IReadOnlyList<IDuelResolver> resolvers)
        {
            if (rules.MiniGameMode != MiniGameMode.Specific || resolvers.Count == 0 || DuelResolvers.Preferred(rules, resolvers) != null) return rules;
            RuleSet fixedRules = rules.Clone();
            fixedRules.MiniGameId = resolvers[0].Id;
            return fixedRules;
        }

        public PlayerInfo Player(Side side) => _players[(int)side];

        /// <summary>Mini-game resolvers duels are played with.</summary>
        protected IReadOnlyList<IDuelResolver> Resolvers => _resolvers;

        protected bool IsHuman(Side side) => Player(side).Kind == PlayerKind.Human;

        /// <summary>Both players are humans sharing this device.</summary>
        protected virtual bool SameDevice => IsHuman(Side.White) && IsHuman(Side.Black);

        public virtual bool CanMove(Side side) =>
            Phase == SessionPhase.AwaitingMove && Match.Position.SideToMove == side && IsHuman(side);

        public virtual Task<bool> SubmitMove(Move move)
        {
            Side side = Match.Position.SideToMove;
            if (!CanMove(side) || !Match.IsLegal(move)) return Task.FromResult(false);
            return PlayMove(move);
        }

        public DuelOdds PreviewOdds(Move capture) => DuelResolvers.Expected(Rules, _resolvers, Match.Preview(capture));

        public DuelOdds PreviewOdds(Position pos, Move capture) => DuelResolvers.Expected(Rules, _resolvers, DuelMath.Compute(pos, capture, Rules));

        /// <summary>Plays a legal move for the side to move (humans via <see cref="SubmitMove"/>, AI directly).</summary>
        protected async Task<bool> PlayMove(Move move)
        {
            if (Phase == SessionPhase.GameOver || FlagFell() || !Match.IsLegal(move)) return false;
            OnMoveStarted(move);
            int version = _version;
            CancellationToken ct = _cts.Token;
            Side mover = Match.Position.SideToMove;
            ClockSnapshot clockBefore = Clock.Snapshot();

            DuelVerdict verdict = DuelVerdict.Success;
            PieceType defenderPromotion = PieceType.Queen;
            float? chance = null;
            float drawChance = 0f;
            DuelTrace trace = null;

            if (Match.NeedsDuel(move))
            {
                DuelBreakdown breakdown = Match.Preview(move);
                if (Rules.TakebackDuelPolicy == TakebackDuelPolicy.ReplayRecorded
                    && Record.Ledger.TryGet(Match.Position.Hash, move, out DuelLedger.Entry recorded))
                {
                    verdict = recorded.Verdict;
                    defenderPromotion = recorded.DefenderPromotion;
                    chance = recorded.Chance;
                    drawChance = recorded.DrawChance;
                    trace = recorded.Trace != null ? recorded.Trace.AsReplay() : new DuelTrace { Replayed = true };
                }
                else
                {
                    var key = (Match.Position.Hash, move.From, move.To);
                    IRandom duelRandom = DuelRandom();
                    if (!_withdrawn.TryGetValue(key, out IDuelResolver resolver)) resolver = DuelResolvers.Pick(Rules, _resolvers, duelRandom);
                    DuelOdds odds = resolver.Odds(breakdown);
                    chance = odds.Success;
                    drawChance = odds.Draw;
                    var request = new DuelRequest
                    {
                        Move = move,
                        AttackerSide = mover,
                        Attacker = Match.Position[move.From],
                        Defender = Match.Position[move.VictimSquare],
                        Breakdown = breakdown,
                        Resolver = resolver,
                        Odds = odds,
                        AttackerKind = Player(mover).Kind,
                        DefenderKind = Player(mover.Opponent()).Kind,
                        Random = duelRandom,
                        Inputs = DuelInputs,
                        AnimationSeconds = Rules.DuelAnimationSeconds,
                        AutoStart = Rules.DuelAutoStart,
                        AutoStartPause = Rules.DuelAutoStartPause,
                        HideSeekAutoPlaceForHuman = Rules.HideSeekAutoPlaceForHuman,
                        SameDevice = SameDevice,
                    };
                    request.Trace.ResolverId = resolver.Id;
                    request.Trace.ResolverNameKey = resolver.NameKey;
                    trace = request.Trace;
                    int duelId = ++_duelCounter;
                    _activeDuel = duelId;
                    request.SetActor = actor => OnDuelActor(version, duelId, actor);

                    SetPhase(SessionPhase.Dueling);
                    OnDuelActor(version, duelId, mover);
                    try
                    {
                        DuelVerdict? result = await Duels.ResolveDuelAsync(request, ct);
                        if (_activeDuel == duelId) _activeDuel = 0; // late SetActor calls from this mini-game are ignored from now on
                        if (IsStale(version) || FlagFell()) return false;

                        if (result == null)
                        {
                            // The attacker withdrew before anything was decided: no move, same side keeps thinking.
                            _withdrawn[key] = resolver;
                            if (ClockStarted) Clock.Run(mover);
                            SetPhase(SessionPhase.AwaitingMove, notify: false);
                            RaiseChanged();
                            OnPositionReady();
                            return false;
                        }
                        verdict = result.Value;

                        if (verdict == DuelVerdict.Fail && Match.DefenderWouldPromote(move))
                        {
                            Side owner = mover.Opponent();
                            Clock.Pause(); // spec: clocks stand while the owner picks
                            SetPhase(SessionPhase.AwaitingPromotion);
                            defenderPromotion = await ChooseDefenderPromotion(owner, move.From, ct);
                            if (IsStale(version)) return false;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        return false; // game ended or position changed while the duel was open
                    }
                    finally
                    {
                        if (_activeDuel == duelId) _activeDuel = 0;
                    }
                }
            }

            try
            {
                if (!await ConfirmMove(move, verdict, ct) || IsStale(version)) return false;
            }
            catch (OperationCanceledException)
            {
                return false;
            }

            _withdrawn.Clear(); // keys hold the position hash, so only this position's withdrawals matter
            bool clockWasRunning = ClockStarted;
            PlyRecord ply = Record.Play(move, verdict, defenderPromotion, chance, clockBefore, drawChance, trace);
            if (ply.Turn.HadDuel) LastDuel = ply;

            if (ply.Turn.TurnPassed)
            {
                _takebackBlocked[(int)mover.Opponent()] = false; // "blocked until the opponent's next move"
                // Moving instead of answering declines; the offering side's own move keeps the offer open.
                if (PendingDrawOfferTo == mover) PendingDrawOfferTo = null;
                if (PendingTakebackTo == mover) PendingTakebackTo = null;
            }
            UpdateClockAfter(ply.Turn, mover, clockWasRunning);

            if (Match.Status.IsOver) EnterGameOver();
            else SetPhase(SessionPhase.AwaitingMove, notify: false);
            OnMoveApplied(ply);
            RaiseChanged();
            if (!Match.Status.IsOver) OnPositionReady();
            return true;
        }

        void UpdateClockAfter(TurnResult t, Side mover, bool clockWasRunning)
        {
            if (Match.Status.IsOver || !ClockStarted) { Clock.Pause(); return; }
            if (!t.TurnPassed) Clock.Run(mover);                      // MustMoveAgain: same side keeps thinking
            else if (clockWasRunning) Clock.CompleteTurn(mover);      // increment once per finished turn
            else Clock.Run(mover.Opponent());                         // clocks start now, no increment for the opening move
        }

        void OnDuelActor(int version, int duelId, Side? actor)
        {
            if (IsStale(version) || duelId != _activeDuel || !ClockStarted) return;
            if (Rules.ClockDuringDuel == ClockDuringDuel.Paused || actor == null) Clock.Pause();
            else Clock.Run(actor.Value);
            RaiseChanged();
        }

        /// <summary>Hook for subclasses: called when a new position awaits a move (AI starts thinking here).</summary>
        protected virtual void OnPositionReady() { }

        // ---- hooks for online play (defaults keep a local game unchanged) ----

        /// <summary>A legal move passed PlayMove's checks and is about to be played (duel included).</summary>
        protected virtual void OnMoveStarted(Move move) { }

        /// <summary>Randomness for the duel of the move being played: picks the mini-game and feeds it.</summary>
        protected virtual IRandom DuelRandom() => Random;

        /// <summary>Where a duel's human decisions come from; null = this device's UI only.</summary>
        protected virtual IDuelInputs DuelInputs => null;

        /// <summary>Last say before the move (with its duel result) is written to the record; false drops it.</summary>
        protected virtual Task<bool> ConfirmMove(Move move, DuelVerdict verdict, CancellationToken ct) => Task.FromResult(true);

        /// <summary>The move is in the record, clocks and phase are updated; called before <see cref="Changed"/>.</summary>
        protected virtual void OnMoveApplied(PlyRecord ply) { }

        /// <summary>A failed attack promotes the defender's pawn: the owner's choice (an AI takes a queen).</summary>
        protected virtual Task<PieceType> ChooseDefenderPromotion(Side owner, int square, CancellationToken ct) =>
            IsHuman(owner) ? Duels.ChooseDefenderPromotionAsync(owner, square, ct) : Task.FromResult(PieceType.Queen);

        /// <summary>False when another device decides timeouts (an online guest): a flag here never ends the game.</summary>
        protected virtual bool JudgesFlags => true;

        /// <summary>The game was ended by <see cref="Finish"/> (not by a move on the board).</summary>
        protected virtual void OnFinished(GameStatus status) { }

        // ---- draw offers ----

        public virtual bool CanOfferDraw(Side side) =>
            Phase != SessionPhase.GameOver && PendingDrawOfferTo == null
            && PlyCount - _lastDrawOfferPly[(int)side] >= DrawOfferCooldownPlies;

        public virtual void OfferDraw(Side side)
        {
            if (!CanOfferDraw(side)) return;
            _lastDrawOfferPly[(int)side] = PlyCount;
            HandleDrawOffer(side);
        }

        /// <summary>Default: the other human gets an Accept/Decline dialog.</summary>
        protected virtual void HandleDrawOffer(Side from)
        {
            PendingDrawOfferTo = from.Opponent();
            RaiseChanged();
        }

        public virtual void RespondDraw(bool accept)
        {
            if (PendingDrawOfferTo == null || FlagFell()) return; // a fallen flag outranks the agreement
            PendingDrawOfferTo = null;
            if (accept) Finish(GameStatus.Draw(GameEndReason.DrawAgreement));
            else RaiseChanged();
        }

        // ---- takebacks ----

        /// <summary>Turns to undo so that <paramref name="side"/>'s last move is taken back (0 = nothing to undo).</summary>
        public int TakebackCount(Side side)
        {
            IReadOnlyList<TurnRecord> turns = Record.Turns;
            for (int i = turns.Count - 1, n = 1; i >= 0; i--, n++)
                if (turns[i].Side == side && turns[i].Completed) return n;
            return 0;
        }

        public virtual bool CanRequestTakeback(Side side)
        {
            // Allowed while the AI is thinking too: undoing cancels its search.
            if ((Phase != SessionPhase.AwaitingMove && Phase != SessionPhase.AiThinking)
                || _takebackBlocked[(int)side] || PendingTakebackTo != null) return false;
            int n = TakebackCount(side);
            return n > 0 && Record.CanTakeBack(n, Rules.TakebackDuelPolicy);
        }

        public virtual void RequestTakeback(Side side)
        {
            if (!CanRequestTakeback(side)) return;
            HandleTakebackRequest(side);
        }

        /// <summary>Default: the other human gets an Accept/Decline dialog.</summary>
        protected virtual void HandleTakebackRequest(Side from)
        {
            _takebackRequester = from;
            PendingTakebackTo = from.Opponent();
            RaiseChanged();
        }

        public virtual void RespondTakeback(bool accept)
        {
            if (PendingTakebackTo == null || FlagFell()) return; // a fallen flag cannot be undone
            PendingTakebackTo = null;
            if (accept) DoTakeback(_takebackRequester);
            else
            {
                _takebackBlocked[(int)_takebackRequester] = true;
                RaiseChanged();
            }
        }

        protected void DoTakeback(Side side)
        {
            int n = TakebackCount(side);
            if (n == 0 || !Record.CanTakeBack(n, Rules.TakebackDuelPolicy)) return;
            Invalidate();
            ClockSnapshot? clocks = Record.TakeBack(n);
            if (clocks.HasValue) Clock.Restore(clocks.Value);
            if (!ClockStarted) Clock.Pause();
            LastDuel = FindLastDuel();
            PendingDrawOfferTo = null;
            SetPhase(SessionPhase.AwaitingMove, notify: false);
            RaiseChanged();
            OnPositionReady();
        }

        PlyRecord FindLastDuel()
        {
            IReadOnlyList<TurnRecord> turns = Record.Turns;
            for (int i = turns.Count - 1; i >= 0; i--)
                for (int j = turns[i].Attempts.Count - 1; j >= 0; j--)
                    if (turns[i].Attempts[j].Turn.HadDuel) return turns[i].Attempts[j];
            return null;
        }

        // ---- ending the game ----

        public bool CanAbort => Phase != SessionPhase.GameOver && !Record.BothSidesMoved;

        public virtual void Abort()
        {
            if (!FlagFell() && CanAbort) Finish(GameStatus.Draw(GameEndReason.Aborted));
        }

        public virtual void Resign(Side side)
        {
            if (!FlagFell()) Finish(GameStatus.Win(side.Opponent(), GameEndReason.Resignation));
        }

        public virtual void Tick() => FlagFell();

        /// <summary>Ends the game if a clock has run out (judged on the current, unchanged position). True if the game is over.</summary>
        protected bool FlagFell()
        {
            if (Phase == SessionPhase.GameOver) return true;
            if (!JudgesFlags) return false;
            Side? flagged = Clock.Flagged;
            if (!flagged.HasValue) return false;
            Finish(ChessClock.TimeoutStatus(Match.Position, flagged.Value));
            return true;
        }

        protected void Finish(GameStatus status)
        {
            if (Phase == SessionPhase.GameOver) return;
            Record.Finish(status);
            EnterGameOver();
            OnFinished(status);
            RaiseChanged();
        }

        void EnterGameOver()
        {
            Invalidate();
            Clock.Pause();
            PendingDrawOfferTo = null;
            PendingTakebackTo = null;
            Phase = SessionPhase.GameOver;
        }

        // ---- plumbing ----

        protected int PlyCount
        {
            get
            {
                int n = 0;
                foreach (TurnRecord t in Record.Turns) if (t.Completed) n++;
                return n;
            }
        }

        /// <summary>Cancels in-flight duels/searches; their results will be ignored.</summary>
        protected void Invalidate()
        {
            _version++;
            _cts.Cancel();
            _cts.Dispose();
            _cts = new CancellationTokenSource();
        }

        protected bool IsStale(int version) => version != _version || Phase == SessionPhase.GameOver;
        protected int Version => _version;
        protected CancellationToken Cancellation => _cts.Token;

        protected void SetPhase(SessionPhase phase, bool notify = true)
        {
            Phase = phase;
            if (notify) RaiseChanged();
        }

        protected void RaiseChanged() => Changed?.Invoke();
    }

    /// <summary>Two humans on one device: takebacks and draws are requests the other player answers.</summary>
    public sealed class LocalHotSeatSession : GameSessionBase
    {
        public LocalHotSeatSession(RuleSet rules, TimeControl timeControl, ITimeSource time, IRandom random,
                                   IDuelInteraction duels, IReadOnlyList<IDuelResolver> resolvers = null,
                                   string whiteName = "White", string blackName = "Black", Position start = null)
            : base(rules, new PlayerInfo(whiteName, PlayerKind.Human), new PlayerInfo(blackName, PlayerKind.Human),
                   timeControl, time, random, duels, resolvers, start)
        {
        }
    }
}
