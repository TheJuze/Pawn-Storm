using System;
using System.Collections.Generic;
using System.Text;

namespace PawnStorm.Core
{
    /// <summary>Quick reactions a player can send in an online game (the order is the wire value).</summary>
    public enum Reaction { Angry = 0, Laugh = 1, Calm = 2, NoBrain = 3 }

    public enum SocialKind { Chat = 0, RematchOffer = 1, RematchDecline = 2 }

    /// <summary>One message between the players, beside the game log. Primitive fields only (JsonUtility on the wire).</summary>
    [Serializable]
    public sealed class SocialMessage
    {
        public SocialKind Kind;
        public string Text = "";
        /// <summary>Chat: a <see cref="Core.Reaction"/>, or -1 for a text line.</summary>
        public int Reaction = -1;
    }

    /// <summary>One line of the chat as this device shows it.</summary>
    public sealed class ChatLine
    {
        /// <summary>Written by this player (kept apart from the colour: a rematch swaps colours, not authors).</summary>
        public bool Mine;
        /// <summary>The author's name when the line was written.</summary>
        public string Name;
        /// <summary>The author's colour in the game the line was written in.</summary>
        public Side Side;
        public string Text;
        public Reaction? Reaction;
    }

    /// <summary>
    /// Chat, reactions and the rematch handshake of an online game. Kept out of the game log on purpose: none of it
    /// changes the game, and a reaction must not wait behind a duel animation that the log is still replaying.
    /// One instance per online session (both roles); it outlives the game screens, so the chat survives a reconnect
    /// and a rematch. A rematch starts when both players asked for it; only the host starts it (<see cref="RematchAgreed"/>).
    /// </summary>
    public sealed class OnlineSocial
    {
        public const int MaxChars = 200;
        public const int MaxLines = 200;

        readonly Func<SocialMessage, bool> _send;
        readonly List<ChatLine> _lines = new List<ChatLine>();

        /// <param name="send">Sends to the other device; false when it is not connected (nothing was sent).</param>
        public OnlineSocial(Func<SocialMessage, bool> send) => _send = send ?? throw new ArgumentNullException(nameof(send));

        public IReadOnlyList<ChatLine> Lines => _lines;

        /// <summary>A player's name in the current game, stored with each line; null = no name.</summary>
        public Func<Side, string> NameOf { get; set; }

        /// <summary>A line was added (this player's or the opponent's).</summary>
        public event Action<ChatLine> LineAdded;

        /// <summary>This player asked for a rematch and has no answer yet.</summary>
        public bool RematchSent { get; private set; }
        /// <summary>The opponent asked for a rematch and this player has not answered yet.</summary>
        public bool RematchAsked { get; private set; }

        /// <summary><see cref="RematchSent"/> or <see cref="RematchAsked"/> changed.</summary>
        public event Action RematchChanged;
        /// <summary>The opponent turned this player's rematch down.</summary>
        public event Action RematchDeclined;
        /// <summary>Host only: both players want a rematch; the host starts it.</summary>
        public event Action RematchAgreed;

        /// <summary>Trimmed, one line, at most <see cref="MaxChars"/>; null when nothing is left.</summary>
        public static string Clean(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var sb = new StringBuilder(Math.Min(text.Length, MaxChars));
            foreach (char c in text.Trim())
            {
                if (sb.Length >= MaxChars) break;
                sb.Append(char.IsControl(c) ? ' ' : c);
            }
            string s = sb.ToString().Trim();
            return s.Length > 0 ? s : null;
        }

        /// <summary>Sends a text line; the added line, or null when it was empty or could not be sent.</summary>
        public ChatLine Say(Side local, string text)
        {
            text = Clean(text);
            if (text == null || !_send(new SocialMessage { Kind = SocialKind.Chat, Text = text })) return null;
            return Add(Line(local, true, text, null));
        }

        /// <summary>Sends a reaction; the added line, or null when it could not be sent.</summary>
        public ChatLine React(Side local, Reaction reaction)
        {
            if (!_send(new SocialMessage { Kind = SocialKind.Chat, Reaction = (int)reaction })) return null;
            return Add(Line(local, true, "", reaction));
        }

        /// <summary>
        /// Asks for a rematch, or accepts the opponent's. False when it could not be sent.
        /// <paramref name="canStart"/>: the game is over here (a host never starts a rematch of a running game). A guest
        /// may accept the host's request while it still replays the end: the host's game is over, and the host decides.
        /// </summary>
        public bool RequestRematch(bool isHost, bool canStart)
        {
            if (!canStart && (isHost || !RematchAsked)) return false;
            if (isHost && RematchAsked)
            {
                RematchAsked = false;
                RematchChanged?.Invoke();
                RematchAgreed?.Invoke();
                return true;
            }
            if (RematchSent) return true;
            // The guest answers yes with an offer of its own: the host, which asked, sees both and starts.
            if (!_send(new SocialMessage { Kind = SocialKind.RematchOffer })) return false;
            RematchSent = true;
            RematchAsked = false;
            RematchChanged?.Invoke();
            return true;
        }

        public void DeclineRematch()
        {
            if (!RematchAsked) return;
            RematchAsked = false;
            _send(new SocialMessage { Kind = SocialKind.RematchDecline });
            RematchChanged?.Invoke();
        }

        /// <summary>A new game started (or the session changed): pending rematch requests are void.</summary>
        public void ResetRematch()
        {
            if (!RematchSent && !RematchAsked) return;
            RematchSent = RematchAsked = false;
            RematchChanged?.Invoke();
        }

        /// <summary>Everything is forgotten (the online session ended).</summary>
        public void Clear()
        {
            _lines.Clear();
            RematchSent = RematchAsked = false;
        }

        /// <summary>A message from the other device. <paramref name="canStart"/>: the game is over here.</summary>
        public void Receive(SocialMessage m, Side remote, bool isHost, bool canStart)
        {
            if (m == null) return;
            switch (m.Kind)
            {
                case SocialKind.Chat:
                    if (m.Reaction >= 0)
                    {
                        if (Enum.IsDefined(typeof(Reaction), m.Reaction))
                            Add(Line(remote, false, "", (Reaction)m.Reaction));
                        return;
                    }
                    string text = Clean(m.Text);
                    if (text != null) Add(Line(remote, false, text, null));
                    return;

                case SocialKind.RematchOffer:
                    // A host's game ends first (it writes the log), so only the host checks: a guest still replaying
                    // the last duel keeps the host's request for when its game ends.
                    if (isHost && !canStart) return;
                    if (isHost && RematchSent)
                    {
                        RematchSent = false;
                        RematchChanged?.Invoke();
                        RematchAgreed?.Invoke();
                        return;
                    }
                    if (RematchSent) return; // guest: the host asked as well and starts the game
                    RematchAsked = true;
                    RematchChanged?.Invoke();
                    return;

                case SocialKind.RematchDecline:
                    if (!RematchSent) return;
                    RematchSent = false;
                    RematchChanged?.Invoke();
                    RematchDeclined?.Invoke();
                    return;
            }
        }

        ChatLine Line(Side side, bool mine, string text, Reaction? reaction) =>
            new ChatLine { Side = side, Mine = mine, Name = NameOf?.Invoke(side), Text = text, Reaction = reaction };

        ChatLine Add(ChatLine line)
        {
            _lines.Add(line);
            if (_lines.Count > MaxLines) _lines.RemoveAt(0);
            LineAdded?.Invoke(line);
            return line;
        }
    }
}
