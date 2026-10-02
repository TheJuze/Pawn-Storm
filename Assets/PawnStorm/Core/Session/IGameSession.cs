using System;
using System.Threading;
using System.Threading.Tasks;

namespace PawnStorm.Core
{
    public enum PlayerKind { Human, AI, Remote }

    public sealed class PlayerInfo
    {
        public string Name;
        public PlayerKind Kind;

        public PlayerInfo(string name, PlayerKind kind)
        {
            Name = name;
            Kind = kind;
        }
    }

    public enum SessionPhase { AwaitingMove, Dueling, AwaitingPromotion, AiThinking, GameOver }

    /// <summary>Everything a mini-game needs to decide one duel.</summary>
    public sealed class DuelRequest
    {
        public Move Move;
        public Side AttackerSide;
        public Piece Attacker;
        public Piece Defender;
        public DuelBreakdown Breakdown;
        public IDuelResolver Resolver;
        /// <summary>Exact odds of this mini-game for this duel (shown to the players).</summary>
        public DuelOdds Odds;
        /// <summary>Attack success chance (= Odds.Success).</summary>
        public float EffectiveChance => Odds.Success;
        public PlayerKind AttackerKind;
        public PlayerKind DefenderKind;
        public IRandom Random;
        /// <summary>Where human decisions come from in an online game; null = this device's UI.</summary>
        public IDuelInputs Inputs;
        /// <summary>RuleSet.DuelAnimationSeconds: length of the main duel animation, 0 = instant.</summary>
        public float AnimationSeconds = RuleSet.DefaultDuelAnimation;
        /// <summary>RuleSet.DuelAutoStart: a human attacker's duel starts without waiting for the button.</summary>
        public bool AutoStart;
        /// <summary>RuleSet.DuelAutoStartPause, seconds.</summary>
        public float AutoStartPause;
        public bool HideSeekAutoPlaceForHuman;
        /// <summary>Both sides are humans on one device (hide-and-seek shows a "pass the device" screen).</summary>
        public bool SameDevice;
        /// <summary>Filled by the session (resolver) and the mini-game (rolls, detail line); stored in the history.</summary>
        public DuelTrace Trace = new DuelTrace();
        /// <summary>The mini-game reports whose choice it is waiting for (null = nobody); drives ClockDuringDuel.ActorPays.</summary>
        public Action<Side?> SetActor;
    }

    /// <summary>
    /// Source of the human decisions inside a duel (start, card, cell, hiding spots, defender promotion) when they may
    /// come from another device. Every decision of a duel goes through <see cref="Decide"/> in the same order on both devices.
    /// </summary>
    public interface IDuelInputs
    {
        /// <summary>
        /// The value <paramref name="side"/> chose. For a side played on this device <paramref name="chooseHere"/> asks the UI;
        /// for the remote side it is never called. <paramref name="valid"/> rejects values a remote device must not send.
        /// </summary>
        Task<int> Decide(Side side, Func<CancellationToken, Task<int>> chooseHere, Func<int, bool> valid, CancellationToken ct);

        /// <summary>True while the game is replayed after a reconnect: duels run without animation or UI.</summary>
        bool FastForward { get; }
    }

    /// <summary>
    /// UI (or network) side of duels. The session asks, and gets a finished result back: in a future online mode
    /// the host/server decides and the UI just shows it.
    /// </summary>
    public interface IDuelInteraction
    {
        /// <summary>
        /// Plays the duel. Returns null when the (human) attacker withdrew before anything was decided:
        /// the capture is then not played and the attacker may choose another move.
        /// </summary>
        Task<DuelVerdict?> ResolveDuelAsync(DuelRequest request, CancellationToken ct);

        /// <summary>A failed attack promotes the defender's pawn on <paramref name="square"/>; its owner picks the piece.</summary>
        Task<PieceType> ChooseDefenderPromotionAsync(Side owner, int square, CancellationToken ct);
    }

    /// <summary>
    /// One game as the UI sees it: intents in, state and a <see cref="Changed"/> event out.
    /// Implementations: <see cref="LocalHotSeatSession"/>, VsAISession; later OnlineSession without touching Core/UI.
    /// </summary>
    public interface IGameSession
    {
        GameRecord Record { get; }
        Match Match { get; }
        RuleSet Rules { get; }
        ChessClock Clock { get; }
        SessionPhase Phase { get; }
        PlayerInfo Player(Side side);

        /// <summary>Latest attempt that had a duel, or null.</summary>
        PlyRecord LastDuel { get; }
        /// <summary>Side that must answer a draw offer, or null.</summary>
        Side? PendingDrawOfferTo { get; }
        /// <summary>Side that must answer a takeback request, or null.</summary>
        Side? PendingTakebackTo { get; }

        /// <summary>Raised after any state change (move, duel phase, offer, clock start/stop, game end).</summary>
        event Action Changed;

        /// <summary>One-off messages for the player, e.g. "The AI declined the draw".</summary>
        event Action<Msg> Notice;

        /// <summary>Call once after the UI has subscribed: lets an AI that plays white make its first move.</summary>
        void Start();

        /// <summary>Can <paramref name="side"/> move right now from this device?</summary>
        bool CanMove(Side side);
        /// <summary>Plays a legal move, running a duel if needed. Returns false if the move was rejected or became stale.</summary>
        Task<bool> SubmitMove(Move move);
        /// <summary>Odds the UI shows for a capture (the configured mini-game's, averaged in random mode).</summary>
        DuelOdds PreviewOdds(Move capture);
        /// <summary>Same for a capture in another position, e.g. a <see cref="PieceThreats"/> copy where the other side moves.</summary>
        DuelOdds PreviewOdds(Position pos, Move capture);

        bool CanOfferDraw(Side side);
        void OfferDraw(Side side);
        void RespondDraw(bool accept);

        bool CanRequestTakeback(Side side);
        void RequestTakeback(Side side);
        void RespondTakeback(bool accept);

        bool CanAbort { get; }
        void Abort();
        void Resign(Side side);

        /// <summary>Call every frame: detects a fallen flag.</summary>
        void Tick();
    }
}
