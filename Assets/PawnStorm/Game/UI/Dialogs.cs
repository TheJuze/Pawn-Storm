using System.Threading;
using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>Modal dialogs, toasts and a pointer tooltip on an overlay layer.</summary>
    public sealed class Dialogs
    {
        readonly VisualElement _layer;
        readonly GameAssets _assets;
        readonly VisualElement _tooltip;
        readonly Label _toast;
        IVisualElementScheduledItem _toastHide;

        public Dialogs(VisualElement layer, GameAssets assets)
        {
            _layer = layer;
            _assets = assets;
            _tooltip = Ui.El("tooltip", layer);
            _tooltip.pickingMode = PickingMode.Ignore;
            _tooltip.style.display = DisplayStyle.None;
            _toast = Ui.Lbl("", "toast", layer);
            _toast.pickingMode = PickingMode.Ignore;
            _toast.style.display = DisplayStyle.None;
        }

        public int OpenCount { get; private set; }

        /// <summary>Shows a modal with buttons; returns the index of the pressed one (-1 if cancelled, closed with Esc or by a click outside).</summary>
        public Task<int> Choice(string title, string text, CancellationToken ct, params string[] buttons) =>
            Choice(title, text, null, ct, buttons);

        /// <summary>Same with extra <paramref name="content"/> between the text and the buttons.</summary>
        public Task<int> Choice(string title, string text, VisualElement content, CancellationToken ct, params string[] buttons) =>
            Choice(title, text, content, "btn primary", ct, buttons);

        /// <param name="firstClass">Classes of the first button: "btn primary" (green) or "btn danger" (red).</param>
        async Task<int> Choice(string title, string text, VisualElement content, string firstClass, CancellationToken ct, string[] buttons)
        {
            VisualElement veil = Ui.El("modal-veil", _layer);
            VisualElement box = Ui.El("modal", veil);
            Ui.Lbl(title, "modal-title", box);
            if (!string.IsNullOrEmpty(text)) Ui.Lbl(text, "modal-text", box);
            if (content != null) box.Add(content);
            VisualElement row = Ui.El("modal-buttons", box);
            var tcs = new TaskCompletionSource<int>();
            for (int i = 0; i < buttons.Length; i++)
            {
                int index = i;
                Ui.Btn(buttons[i], () => tcs.TrySetResult(index), i == 0 ? firstClass : "btn", row);
            }
            // A click outside the window closes it like Esc (-1).
            veil.RegisterCallback<PointerDownEvent>(e => { if (e.target == veil) tcs.TrySetResult(-1); });
            System.Action closer = () => tcs.TrySetResult(-1);
            _closers.Add(closer);
            OpenCount++;
            using (ct.Register(() => tcs.TrySetResult(-1)))
            {
                try { return await tcs.Task; }
                finally
                {
                    OpenCount--;
                    _closers.Remove(closer);
                    veil.RemoveFromHierarchy();
                }
            }
        }

        public async Task<bool> Confirm(string title, string text, string yes, string no, CancellationToken ct = default) =>
            await Choice(title, text, ct, yes, no) == 0;

        /// <summary>A confirmation whose "yes" is destructive (resign…): shown as a red button.</summary>
        public async Task<bool> ConfirmDanger(string title, string text, string yes, string no, CancellationToken ct = default) =>
            await Choice(title, text, null, "btn danger", ct, new[] { yes, no }) == 0;

        public async Task<PieceType> PickPromotion(Side side, string title, CancellationToken ct = default)
        {
            VisualElement veil = Ui.El("modal-veil", _layer);
            VisualElement box = Ui.El("modal", veil);
            Ui.Lbl(title, "modal-title", box);
            VisualElement row = Ui.El("promo-row", box);
            var tcs = new TaskCompletionSource<PieceType>();
            foreach (PieceType t in new[] { PieceType.Queen, PieceType.Rook, PieceType.Bishop, PieceType.Knight })
            {
                PieceType type = t;
                // Black pieces sit on a light square: they vanish on the dark button.
                Button b = Ui.Btn("", () => tcs.TrySetResult(type), side == Side.Black ? "promo-btn black" : "promo-btn", row);
                // The image ignores the pointer, so the button under it gets the hover and the hand cursor.
                Ui.PieceIcon(_assets, type, side, "promo-icon", b).pickingMode = PickingMode.Ignore;
            }
            OpenCount++;
            using (ct.Register(() => tcs.TrySetResult(PieceType.Queen)))
            {
                try { return await tcs.Task; }
                finally
                {
                    OpenCount--;
                    veil.RemoveFromHierarchy();
                }
            }
        }

        public void Toast(string text, float seconds = 3f)
        {
            _toast.text = text;
            _toast.style.display = DisplayStyle.Flex;
            _toast.BringToFront();
            _toastHide?.Pause();
            _toastHide = _toast.schedule.Execute(() => _toast.style.display = DisplayStyle.None)
                .StartingIn((long)(seconds * 1000f));
        }

        /// <summary>
        /// Shows the <see cref="VisualElement.tooltip"/> of any element under <paramref name="area"/> in the pointer
        /// tooltip: runtime panels do not display it themselves (only Editor UI does).
        /// </summary>
        public void ShowElementTooltips(VisualElement area)
        {
            area.RegisterCallback<PointerOverEvent>(e =>
            {
                string text = TooltipOf(e.target as VisualElement);
                if (text != null) ShowTooltip(text, e.position);
            });
            area.RegisterCallback<PointerOutEvent>(e =>
            {
                if (TooltipOf(e.target as VisualElement) != null) HideTooltip();
            });
        }

        static string TooltipOf(VisualElement e)
        {
            for (; e != null; e = e.parent)
                if (!string.IsNullOrEmpty(e.tooltip)) return e.tooltip;
            return null;
        }

        public void ShowTooltip(string text, Vector2 panelPos)
        {
            if (string.IsNullOrEmpty(text)) { HideTooltip(); return; }
            ShowTooltip(new Label(text), panelPos);
        }

        /// <summary>Shows any content next to the pointer, flipped left/up near the right/bottom edge.</summary>
        public void ShowTooltip(VisualElement content, Vector2 panelPos)
        {
            if (content == null) { HideTooltip(); return; }
            _tooltip.Clear();
            _tooltip.Add(content);
            _tooltip.style.display = DisplayStyle.Flex;
            Rect area = _layer.layout;
            bool leftSide = !float.IsNaN(area.width) && panelPos.x > area.width * 0.55f;
            bool above = !float.IsNaN(area.height) && panelPos.y > area.height * 0.6f;
            _tooltip.style.left = leftSide ? StyleKeyword.Auto : (StyleLength)(panelPos.x + 16);
            _tooltip.style.right = leftSide ? (StyleLength)(area.width - panelPos.x + 16) : StyleKeyword.Auto;
            _tooltip.style.top = above ? StyleKeyword.Auto : (StyleLength)(panelPos.y + 16);
            _tooltip.style.bottom = above ? (StyleLength)(area.height - panelPos.y + 16) : StyleKeyword.Auto;
            _tooltip.BringToFront();
        }

        public void HideTooltip() => _tooltip.style.display = DisplayStyle.None;

        /// <summary>How to close each open panel or choice, newest last (Esc closes the newest).</summary>
        readonly System.Collections.Generic.List<System.Action> _closers = new System.Collections.Generic.List<System.Action>();

        /// <summary>
        /// Shows <paramref name="panel"/> as a modal with a × in its corner; closes on ×, a click outside it or
        /// <see cref="CloseTop"/> (Esc).
        /// </summary>
        public async Task ShowPanel(VisualElement panel, CancellationToken ct = default)
        {
            HideTooltip();
            VisualElement veil = Ui.El("modal-veil", _layer);
            veil.Add(panel);
            var tcs = new TaskCompletionSource<bool>();
            Button close = Ui.Btn("×", () => tcs.TrySetResult(true), "duel-close", panel);
            close.tooltip = L.T("action.close_esc");
            veil.RegisterCallback<PointerDownEvent>(e => { if (e.target == veil) tcs.TrySetResult(true); });
            System.Action closer = () => tcs.TrySetResult(true);
            _closers.Add(closer);
            OpenCount++;
            using (ct.Register(() => tcs.TrySetResult(false)))
            {
                try { await tcs.Task; }
                finally
                {
                    OpenCount--;
                    _closers.Remove(closer);
                    veil.RemoveFromHierarchy();
                }
            }
        }

        /// <summary>Closes the newest panel or choice (a choice answers -1); false if there is none.</summary>
        public bool CloseTop()
        {
            if (_closers.Count == 0) return false;
            _closers[_closers.Count - 1]();
            return true;
        }
    }
}
