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
        readonly Label _tooltip;
        readonly Label _toast;
        float _toastUntil;

        public Dialogs(VisualElement layer, GameAssets assets)
        {
            _layer = layer;
            _assets = assets;
            _tooltip = Ui.Lbl("", "tooltip", layer);
            _tooltip.pickingMode = PickingMode.Ignore;
            _tooltip.style.display = DisplayStyle.None;
            _toast = Ui.Lbl("", "toast", layer);
            _toast.pickingMode = PickingMode.Ignore;
            _toast.style.display = DisplayStyle.None;
        }

        public int OpenCount { get; private set; }

        /// <summary>Shows a modal with buttons; returns the index of the pressed one (-1 if cancelled).</summary>
        public async Task<int> Choice(string title, string text, CancellationToken ct, params string[] buttons)
        {
            VisualElement veil = Ui.El("modal-veil", _layer);
            VisualElement box = Ui.El("modal", veil);
            Ui.Lbl(title, "modal-title", box);
            if (!string.IsNullOrEmpty(text)) Ui.Lbl(text, "modal-text", box);
            VisualElement row = Ui.El("modal-buttons", box);
            var tcs = new TaskCompletionSource<int>();
            for (int i = 0; i < buttons.Length; i++)
            {
                int index = i;
                Ui.Btn(buttons[i], () => tcs.TrySetResult(index), i == 0 ? "btn primary" : "btn", row);
            }
            OpenCount++;
            using (ct.Register(() => tcs.TrySetResult(-1)))
            {
                try { return await tcs.Task; }
                finally
                {
                    OpenCount--;
                    veil.RemoveFromHierarchy();
                }
            }
        }

        public async Task<bool> Confirm(string title, string text, string yes, string no, CancellationToken ct = default) =>
            await Choice(title, text, ct, yes, no) == 0;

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
                Button b = Ui.Btn("", () => tcs.TrySetResult(type), "promo-btn", row);
                Ui.PieceIcon(_assets, type, side, "promo-icon", b);
                b.pickingMode = PickingMode.Position;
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
            _toastUntil = Time.unscaledTime + seconds;
        }

        public void ShowTooltip(string text, Vector2 panelPos)
        {
            if (string.IsNullOrEmpty(text)) { HideTooltip(); return; }
            _tooltip.text = text;
            _tooltip.style.display = DisplayStyle.Flex;
            _tooltip.style.left = panelPos.x + 16;
            _tooltip.style.top = panelPos.y + 16;
            _tooltip.BringToFront();
        }

        public void HideTooltip() => _tooltip.style.display = DisplayStyle.None;

        public void Tick()
        {
            if (_toast.style.display == DisplayStyle.Flex && Time.unscaledTime > _toastUntil)
                _toast.style.display = DisplayStyle.None;
        }
    }
}
