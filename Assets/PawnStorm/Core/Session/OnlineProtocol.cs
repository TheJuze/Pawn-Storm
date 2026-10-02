using System;

namespace PawnStorm.Core
{
    public enum NetKind
    {
        None = 0,
        /// <summary>Log: a move starts (with its duel seed). Guest → host: "I play this".</summary>
        Move = 1,
        /// <summary>A decision inside a duel: <see cref="NetEvent.Ref"/> = the move's log seq, <see cref="NetEvent.Step"/> = its index.</summary>
        Input = 2,
        /// <summary>Log: the host wrote the move to its record (hash, verdict and clocks after it).</summary>
        Applied = 3,
        DrawOffer = 4,
        /// <summary>Log: only declines (an accepted draw arrives as GameOver). Guest → host: either answer.</summary>
        DrawAnswer = 5,
        TakebackRequest = 6,
        TakebackAnswer = 7,
        /// <summary>Guest → host only; the result comes back as GameOver.</summary>
        Resign = 8,
        /// <summary>Guest → host only; the result comes back as GameOver.</summary>
        Abort = 9,
        /// <summary>Log: the game ended off the board (resignation, agreement, timeout, abort, opponent left).</summary>
        GameOver = 10,
        /// <summary>Host → guest, not in the log: the host's clocks right now (sent after a catch-up batch).</summary>
        Clock = 11,
    }

    /// <summary>
    /// One message of the online protocol. Only primitive public fields, so the transport can serialize it as it likes
    /// (JsonUtility in the game). Host → guest messages with <see cref="Seq"/> &gt; 0 form the ordered game log.
    /// </summary>
    [Serializable]
    public sealed class NetEvent
    {
        public NetKind Kind;
        /// <summary>Position in the host's log (1-based); 0 for guest intents and the Clock message.</summary>
        public int Seq;
        /// <summary>Acting side (0 white, 1 black).</summary>
        public int Side;
        public int From, To, Flags, Promotion;
        public long DuelSeed;
        /// <summary>Input: the Move's seq. Answers: the seq of the offer/request they answer.</summary>
        public int Ref;
        public int Step;
        /// <summary>Input: the decision. Answers: 1 = accept, 0 = decline. Applied: the verdict.</summary>
        public int Value;
        public long Hash;
        public int Result, Reason;
        public bool HasClock;
        public long ClockWhite, ClockBlack;
        public int ClockRunning;

        public Move Move => new Move(From, To, (MoveFlags)Flags, (PieceType)Promotion);

        public NetEvent WithMove(Move m)
        {
            From = m.From;
            To = m.To;
            Flags = (int)m.Flags;
            Promotion = (int)m.Promotion;
            return this;
        }

        public NetEvent WithClock(ClockSnapshot c)
        {
            HasClock = true;
            ClockWhite = c.White.Ticks;
            ClockBlack = c.Black.Ticks;
            ClockRunning = c.Running;
            return this;
        }

        public ClockSnapshot ClockSnapshot => new ClockSnapshot
        {
            White = TimeSpan.FromTicks(ClockWhite),
            Black = TimeSpan.FromTicks(ClockBlack),
            Running = ClockRunning,
        };

        public NetEvent Clone() => (NetEvent)MemberwiseClone();

        public override string ToString() => $"#{Seq} {Kind} side={Side} {From}->{To} ref={Ref} step={Step} v={Value}";
    }

    /// <summary>Connection to the other device, as the online session sees it. Calls arrive on the main thread.</summary>
    public interface IOnlineLink
    {
        void Send(NetEvent e);
        event Action<NetEvent> Received;
        /// <summary>The other device is connected right now.</summary>
        bool PeerConnected { get; }
        /// <summary>
        /// This device reaches the online service. False while its own connection is down: then it cannot tell whether
        /// the opponent left, so it must not judge that.
        /// </summary>
        bool Online { get; }
    }
}
