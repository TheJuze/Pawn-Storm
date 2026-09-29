using System;
using System.Threading;
using System.Threading.Tasks;
using PawnStorm.Core;
using Unity.Properties;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>Tiny builders for UI Toolkit elements.</summary>
    public static class Ui
    {
        public static VisualElement El(string classes = null, VisualElement parent = null)
        {
            var e = new VisualElement();
            AddClasses(e, classes);
            parent?.Add(e);
            return e;
        }

        public static Label Lbl(string text, string classes = null, VisualElement parent = null)
        {
            var l = new Label(text);
            AddClasses(l, classes);
            parent?.Add(l);
            return l;
        }

        public static Button Btn(string text, Action onClick, string classes = null, VisualElement parent = null)
        {
            var b = new Button(onClick) { text = text };
            AddClasses(b, classes);
            parent?.Add(b);
            return b;
        }

        /// <summary>
        /// Marks chip <paramref name="index"/> of a single-choice <see cref="ToggleButtonGroup"/> as selected (none if
        /// out of range), without raising its change event.
        /// </summary>
        public static void SelectChip(ToggleButtonGroup group, int index)
        {
            int count = group.contentContainer.childCount;
            var state = new ToggleButtonGroupState(0, count);
            if (index >= 0 && index < count) state[index] = true;
            group.SetValueWithoutNotify(state);
        }

        /// <summary>Index of the selected chip in a single-choice group's state, -1 if none.</summary>
        public static int SelectedChip(ToggleButtonGroupState state)
        {
            for (int i = 0; i < state.length; i++) if (state[i]) return i;
            return -1;
        }

        public static VisualElement PieceIcon(GameAssets assets, PieceType type, Side side, string classes = "piece-icon", VisualElement parent = null)
        {
            var e = El(classes, parent);
            e.style.backgroundImage = assets.Piece(type, side);
            return e;
        }

        /// <summary>Instantiates a UXML screen layout, stretched to fill its parent.</summary>
        public static VisualElement Layout(VisualTreeAsset asset, VisualElement parent = null)
        {
            TemplateContainer t = asset.Instantiate();
            t.style.flexGrow = 1;
            ResolveLocalized(t);
            parent?.Add(t);
            return t;
        }

        /// <summary>
        /// Applies the layout's LocalizedString bindings right away. The bindings themselves update on the next panel
        /// update, which would show the UXML placeholder text for a frame; the string table is already loaded
        /// (<see cref="L.Load"/>), so the lookup here is synchronous.
        /// </summary>
        static void ResolveLocalized(VisualElement e)
        {
            foreach (BindingInfo info in e.GetBindingInfos())
                if (info.binding is LocalizedString text)
                {
                    VisualElement target = e;
                    PropertyContainer.TrySetValue(ref target, info.bindingId, text.GetLocalizedString());
                }
            foreach (VisualElement child in e.Children()) ResolveLocalized(child);
        }

        /// <summary>
        /// The element named <paramref name="name"/> that code relies on; logs which one is missing when a layout
        /// was edited without it.
        /// </summary>
        public static T Get<T>(VisualElement root, string name) where T : VisualElement
        {
            T e = root.Q<T>(name);
            if (e == null) Debug.LogError($"[Pawn Storm] UXML layout has no {typeof(T).Name} named '{name}'.");
            return e;
        }

        /// <summary>
        /// Wires the button named <paramref name="name"/> to <paramref name="onClick"/>. A button removed from the
        /// layout is only reported, so deleting it in UI Builder does not break the screen.
        /// </summary>
        public static Button OnClick(VisualElement root, string name, Action onClick)
        {
            Button b = root.Q<Button>(name);
            if (b == null)
            {
                Debug.LogWarning($"[Pawn Storm] UXML layout has no Button named '{name}'; its action is unavailable.");
                return null;
            }
            b.clicked += onClick;
            return b;
        }

        static void AddClasses(VisualElement e, string classes)
        {
            if (string.IsNullOrEmpty(classes)) return;
            foreach (string c in classes.Split(' ')) if (c.Length > 0) e.AddToClassList(c);
        }

        /// <summary>Completes when the button is clicked (or throws on cancellation).</summary>
        public static async Task WaitClick(Button b, CancellationToken ct)
        {
            var tcs = new TaskCompletionSource<bool>();
            void Handler() => tcs.TrySetResult(true);
            b.clicked += Handler;
            try
            {
                using (ct.Register(() => tcs.TrySetCanceled()))
                    await tcs.Task;
            }
            finally
            {
                b.clicked -= Handler; // nothing keeps the button alive after the wait
            }
        }

        public static async Task Delay(float seconds, CancellationToken ct)
        {
            if (seconds <= 0f) return;
            await Awaitable.WaitForSecondsAsync(seconds, ct);
        }
    }

    /// <summary>Localized UI strings that depend on game state.</summary>
    public static class UiText
    {
        public static string SideNom(Side s) => L.T(s == Side.White ? "side.white" : "side.black");
        public static string SideGen(Side s) => L.T(s == Side.White ? "side.white.gen" : "side.black.gen");
        public static string SideIns(Side s) => L.T(s == Side.White ? "side.white.ins" : "side.black.ins");

        public static string Result(GameStatus s) => s.Result switch
        {
            GameResult.WhiteWins => L.T("result.white_wins"),
            GameResult.BlackWins => L.T("result.black_wins"),
            GameResult.Draw when s.Reason == GameEndReason.Aborted => L.T("result.aborted"),
            GameResult.Draw => L.T("result.draw"),
            _ => ""
        };

        public static string Reason(GameEndReason r) => r switch
        {
            GameEndReason.Checkmate => L.T("reason.checkmate"),
            GameEndReason.Stalemate => L.T("reason.stalemate"),
            GameEndReason.ThreefoldRepetition => L.T("reason.threefold"),
            GameEndReason.FiftyMoveRule => L.T("reason.fifty_move"),
            GameEndReason.InsufficientMaterial => L.T("reason.insufficient_material"),
            GameEndReason.Timeout => L.T("reason.timeout"),
            GameEndReason.TimeoutVsLoneKing => L.T("reason.timeout_lone_king"),
            GameEndReason.Resignation => L.T("reason.resignation"),
            GameEndReason.DrawAgreement => L.T("reason.draw_agreement"),
            GameEndReason.Aborted => L.T("reason.aborted"),
            _ => ""
        };

        public static string ResultLine(GameStatus s) => $"{Result(s)} · {Reason(s.Reason)}";

        public static string FailText(FailureReport f) => f.Result switch
        {
            FailResult.DefenderTookSquare => f.DefenderPromotion != PieceType.None
                ? L.T("fail.take_square.promote", Squares.Name(f.DefenderTo), L.T(PieceNames.Accusative(f.DefenderPromotion)))
                : L.T("fail.take_square", Squares.Name(f.DefenderTo)),
            FailResult.DefenderPinnedStayed => L.T("fail.defender_pinned_stayed"),
            FailResult.Bounced => L.T("fail.bounced"),
            FailResult.KingBounced => L.T("fail.king_bounced"),
            FailResult.AttackerDied => L.T("fail.attacker_died"),
            FailResult.BothDestroyed => L.T("fail.both_destroyed"),
            FailResult.AttackerWounded => L.T(f.WoundApplied ? "fail.attacker_wounded" : "fail.attacker_wounded_minimal"),
            _ => L.T("fail.generic")
        };

        /// <summary>"Knight e3 × pawn d5: success (43%)" in the current language.</summary>
        public static string DuelSummary(PlyRecord p)
        {
            TurnResult t = p.Turn;
            int pct = Mathf.RoundToInt(p.Chance * 100f);
            string head = $"{L.T(PieceNames.Name(t.Mover.Type))} {Squares.Name(t.Move.From)} × {L.T(PieceNames.Accusative(t.Victim.Type))} {Squares.Name(t.Move.VictimSquare)}";
            if (t.Verdict == DuelVerdict.Success) return L.T("duel.summary.success", head, pct);
            if (t.Verdict == DuelVerdict.Draw) return L.T("duel.summary.draw", head, Mathf.RoundToInt(p.DrawChance * 100f));
            return L.T("duel.summary.fail", head, pct, FailText(t.Failure));
        }
    }
}
