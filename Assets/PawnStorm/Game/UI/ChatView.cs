using System;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// A reaction face drawn with UI Toolkit vectors: the game's fonts have no colour emoji, and an emoji font would
    /// cost megabytes in the web build for four faces.
    /// </summary>
    public sealed class ReactionFace : VisualElement
    {
        static readonly Color Yellow = new Color32(247, 201, 72, 255), YellowRim = new Color32(184, 134, 11, 255);
        static readonly Color Red = new Color32(232, 85, 63, 255), RedRim = new Color32(156, 43, 28, 255);
        static readonly Color Ink = new Color32(74, 48, 0, 255), Mouth = new Color32(90, 31, 10, 255);
        static readonly Color Tongue = new Color32(232, 96, 122, 255), Tear = new Color32(90, 180, 240, 255);

        public Reaction Kind { get; }

        public ReactionFace(Reaction kind, string classes = "reaction-face")
        {
            Kind = kind;
            foreach (string c in classes.Split(' ', StringSplitOptions.RemoveEmptyEntries)) AddToClassList(c);
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public static string NameKey(Reaction r) => r switch
        {
            Reaction.Angry => "reaction.angry",
            Reaction.Laugh => "reaction.laugh",
            Reaction.Calm => "reaction.calm",
            _ => "reaction.nobrain",
        };

        void Draw(MeshGenerationContext mgc)
        {
            Rect r = contentRect;
            float s = Mathf.Min(r.width, r.height);
            if (s < 4f) return;
            var o = new Vector2(r.x + (r.width - s) / 2f, r.y + (r.height - s) / 2f);
            Vector2 P(float x, float y) => o + new Vector2(x * s, y * s);
            Painter2D p = mgc.painter2D;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;

            void Circle(float x, float y, float radius, Color fill)
            {
                p.fillColor = fill;
                p.BeginPath();
                p.Arc(P(x, y), radius * s, 0f, 360f);
                p.Fill();
            }
            void Line(Color c, float width, params Vector2[] pts)
            {
                p.strokeColor = c;
                p.lineWidth = width * s;
                p.BeginPath();
                p.MoveTo(pts[0]);
                for (int i = 1; i < pts.Length; i++) p.LineTo(pts[i]);
                p.Stroke();
            }
            void Curve(float x, float y, float radius, float from, float to, Color c, float width)
            {
                p.strokeColor = c;
                p.lineWidth = width * s;
                p.BeginPath();
                p.Arc(P(x, y), radius * s, from, to);
                p.Stroke();
            }
            // Angles in degrees, clockwise from +x on a y-down panel: 90 = bottom, 270 = top.
            void OpenMouth(float y, float radius)
            {
                p.fillColor = Mouth;
                p.BeginPath();
                p.MoveTo(P(0.5f - radius, y));
                p.LineTo(P(0.5f + radius, y));
                p.Arc(P(0.5f, y), radius * s, 0f, 180f);
                p.ClosePath();
                p.Fill();
            }
            void Drop(float x, float y)
            {
                p.fillColor = Tear;
                p.BeginPath();
                p.MoveTo(P(x, y - 0.13f));
                p.LineTo(P(x + 0.065f, y));
                p.Arc(P(x, y), 0.065f * s, 0f, 180f);
                p.ClosePath();
                p.Fill();
            }

            bool angry = Kind == Reaction.Angry;
            Circle(0.5f, 0.5f, 0.47f, angry ? RedRim : YellowRim);
            Circle(0.5f, 0.5f, 0.43f, angry ? Red : Yellow);

            switch (Kind)
            {
                case Reaction.Angry:
                    Color dark = new Color32(58, 26, 18, 255);
                    Line(dark, 0.07f, P(0.22f, 0.30f), P(0.44f, 0.41f));
                    Line(dark, 0.07f, P(0.78f, 0.30f), P(0.56f, 0.41f));
                    Circle(0.37f, 0.51f, 0.05f, dark);
                    Circle(0.63f, 0.51f, 0.05f, dark);
                    Curve(0.5f, 0.86f, 0.18f, 220f, 320f, dark, 0.06f);
                    break;

                case Reaction.Laugh:
                    Line(Ink, 0.055f, P(0.26f, 0.30f), P(0.42f, 0.38f), P(0.26f, 0.46f));
                    Line(Ink, 0.055f, P(0.74f, 0.30f), P(0.58f, 0.38f), P(0.74f, 0.46f));
                    OpenMouth(0.55f, 0.27f);
                    p.fillColor = Color.white;
                    p.BeginPath();
                    p.MoveTo(P(0.25f, 0.55f));
                    p.LineTo(P(0.75f, 0.55f));
                    p.LineTo(P(0.72f, 0.62f));
                    p.LineTo(P(0.28f, 0.62f));
                    p.ClosePath();
                    p.Fill();
                    Circle(0.5f, 0.76f, 0.09f, Tongue);
                    Drop(0.12f, 0.47f);
                    Drop(0.88f, 0.47f);
                    break;

                case Reaction.Calm:
                    Curve(0.35f, 0.40f, 0.08f, 20f, 160f, Ink, 0.05f);
                    Curve(0.65f, 0.40f, 0.08f, 20f, 160f, Ink, 0.05f);
                    Curve(0.5f, 0.56f, 0.15f, 35f, 145f, Ink, 0.05f);
                    Circle(0.24f, 0.60f, 0.065f, new Color(0.94f, 0.47f, 0.47f, 0.45f));
                    Circle(0.76f, 0.60f, 0.065f, new Color(0.94f, 0.47f, 0.47f, 0.45f));
                    break;

                default: // NoBrain: one big eye, one small, tongue out
                    Circle(0.34f, 0.38f, 0.13f, Ink);
                    Circle(0.34f, 0.38f, 0.11f, Color.white);
                    Circle(0.37f, 0.41f, 0.05f, Ink);
                    Circle(0.67f, 0.35f, 0.075f, Ink);
                    Circle(0.67f, 0.35f, 0.058f, Color.white);
                    Circle(0.655f, 0.335f, 0.028f, Ink);
                    OpenMouth(0.58f, 0.22f);
                    Circle(0.6f, 0.77f, 0.1f, Tongue);
                    Line(new Color32(180, 60, 85, 255), 0.02f, P(0.6f, 0.71f), P(0.6f, 0.82f));
                    break;
            }
        }
    }

    /// <summary>A speech bubble for the chat button (no emoji in the game's fonts).</summary>
    public sealed class ChatIcon : VisualElement
    {
        public ChatIcon()
        {
            AddToClassList("chat-icon");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += mgc =>
            {
                Rect r = contentRect;
                float s = Mathf.Min(r.width, r.height);
                if (s < 4f) return;
                var o = new Vector2(r.x + (r.width - s) / 2f, r.y + (r.height - s) / 2f);
                Vector2 P(float x, float y) => o + new Vector2(x * s, y * s);
                Painter2D p = mgc.painter2D;
                p.fillColor = resolvedStyle.color;
                p.BeginPath();
                p.MoveTo(P(0.22f, 0.12f));
                p.LineTo(P(0.78f, 0.12f));
                p.ArcTo(P(0.95f, 0.12f), P(0.95f, 0.3f), 0.17f * s);
                p.LineTo(P(0.95f, 0.55f));
                p.ArcTo(P(0.95f, 0.72f), P(0.78f, 0.72f), 0.17f * s);
                p.LineTo(P(0.42f, 0.72f));
                p.LineTo(P(0.2f, 0.92f));
                p.LineTo(P(0.25f, 0.72f));
                p.LineTo(P(0.22f, 0.72f));
                p.ArcTo(P(0.05f, 0.72f), P(0.05f, 0.55f), 0.17f * s);
                p.LineTo(P(0.05f, 0.3f));
                p.ArcTo(P(0.05f, 0.12f), P(0.22f, 0.12f), 0.17f * s);
                p.ClosePath();
                p.Fill();
            };
        }
    }

    /// <summary>
    /// The chat of an online game: messages, a text field and the reaction buttons. Lines live in
    /// <see cref="OnlineSocial"/>, so a new game screen (reconnect, rematch) shows the same conversation.
    /// </summary>
    public sealed class ChatView : VisualElement
    {
        const long ReactionCooldownMs = 1200;

        readonly OnlineSocial _social;
        readonly Side _local;
        readonly ScrollView _scroll;
        readonly TextField _input;
        readonly VisualElement _reactions;

        /// <summary>A message could not be delivered (the opponent is not connected).</summary>
        public event Action NotSent;

        public ChatView(OnlineSocial social, Side local)
        {
            _social = social;
            _local = local;
            AddToClassList("chat-box");

            _scroll = new ScrollView(ScrollViewMode.Vertical) { horizontalScrollerVisibility = ScrollerVisibility.Hidden };
            _scroll.AddToClassList("chat-scroll");
            Add(_scroll);
            Ui.Lbl(L.T("chat.empty"), "chat-empty", _scroll);

            // Reactions wait behind the smiley button beside the text field.
            _reactions = Ui.El("chat-reactions", this);
            foreach (Reaction r in Enum.GetValues(typeof(Reaction)))
            {
                Reaction kind = r;
                Button b = Ui.Btn("", () => React(kind), "btn chat-reaction", _reactions);
                b.tooltip = L.T(ReactionFace.NameKey(kind));
                b.Add(new ReactionFace(kind));
            }

            VisualElement row = Ui.El("chat-input-row", this);
            Button emoji = Ui.Btn("", () => ToggleClass("reactions-open"), "btn chat-emoji", row);
            emoji.tooltip = L.T("chat.reactions");
            emoji.Add(new ReactionFace(Reaction.Calm));
            _input = new TextField { maxLength = OnlineSocial.MaxChars, textEdition = { placeholder = L.T("chat.placeholder") } };
            _input.AddToClassList("chat-input");
            row.Add(_input);
            _input.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
                Send();
                e.StopPropagation();
            }, TrickleDown.TrickleDown);
            Button send = Ui.Btn("➤", Send, "btn chat-send", row);
            send.tooltip = L.T("chat.send");

            foreach (ChatLine line in _social.Lines) AddLine(line);
            _social.LineAdded += AddLine;
        }

        /// <summary>The text field has the keyboard: game shortcuts must not act on what is typed.</summary>
        public bool Typing
        {
            get
            {
                Focusable f = panel?.focusController?.focusedElement;
                return f is VisualElement v && (v == _input || _input.Contains(v));
            }
        }

        public void StopTyping() => _input.Blur();

        public void Dispose() => _social.LineAdded -= AddLine;

        void Send()
        {
            if (OnlineSocial.Clean(_input.value) == null) return;
            if (_social.Say(_local, _input.value) == null)
            {
                NotSent?.Invoke();
                return;
            }
            _input.value = "";
            _input.Focus();
        }

        bool _resting;

        /// <summary>
        /// Sends a reaction (from this chat or the screen's quick picker), then reactions rest a moment: no flood of
        /// faces. False when resting or not sent.
        /// </summary>
        public bool React(Reaction r)
        {
            if (_resting) return false;
            if (_social.React(_local, r) == null)
            {
                NotSent?.Invoke();
                return false;
            }
            RemoveFromClassList("reactions-open");
            _resting = true;
            _reactions.SetEnabled(false);
            _reactions.schedule.Execute(() =>
            {
                _resting = false;
                _reactions.SetEnabled(true);
            }).ExecuteLater(ReactionCooldownMs);
            return true;
        }

        void ToggleClass(string cls) => EnableInClassList(cls, !ClassListContains(cls));

        void AddLine(ChatLine line)
        {
            _scroll.Q(className: "chat-empty")?.RemoveFromHierarchy();
            VisualElement row = Ui.El("chat-line " + (line.Mine ? "mine" : "theirs"), _scroll);
            string name = string.IsNullOrEmpty(line.Name) ? L.T(line.Mine ? "player.default" : "player.opponent") : line.Name;
            Label who = Ui.Lbl(name + ":", "chat-name", row);
            who.enableRichText = false;
            if (line.Reaction.HasValue) row.Add(new ReactionFace(line.Reaction.Value, "reaction-face chat-line-face"));
            else
            {
                Label text = Ui.Lbl(line.Text, "chat-text", row);
                text.enableRichText = false; // what the opponent typed is shown as typed, never as markup
            }
            while (_scroll.contentContainer.childCount > OnlineSocial.MaxLines) _scroll.contentContainer.RemoveAt(0);
            _scroll.schedule.Execute(() => _scroll.ScrollTo(row)).ExecuteLater(30);
        }
    }
}
