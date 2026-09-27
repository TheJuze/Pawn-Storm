using System.Threading;
using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>Shared pieces of every mini-game screen: header, status line, result, "pass the device".</summary>
    public static class DuelUi
    {
        public sealed class Frame
        {
            public VisualElement Panel;
            public VisualElement Body;
            public Label Status;
        }

        public static Frame Build(DuelContext ctx, string gameName, string rules)
        {
            var f = new Frame { Panel = Ui.El("duel-panel", ctx.Root) };
            Ui.Lbl($"Дуэль · {gameName}", "duel-title", f.Panel);
            VisualElement vs = Ui.El("duel-vs", f.Panel);
            Ui.PieceIcon(ctx.Assets, ctx.Request.Attacker.Type, ctx.Attacker, "duel-piece", vs);
            Ui.Lbl("⚔", "duel-vs-mark", vs);
            Ui.PieceIcon(ctx.Assets, ctx.Request.Defender.Type, ctx.Defender, "duel-piece", vs);
            Ui.Lbl(ctx.Breakdown.ToString(), "duel-breakdown", f.Panel);
            if (Mathf.Abs(ctx.Chance - ctx.Breakdown.Chance) > 0.0005f)
                Ui.Lbl($"В этой мини-игре шанс атаки: {Pct(ctx.Chance)}", "duel-breakdown", f.Panel);
            if (!string.IsNullOrEmpty(rules)) Ui.Lbl(rules, "duel-rules", f.Panel);
            f.Body = Ui.El("duel-body", f.Panel);
            f.Status = Ui.Lbl("", "duel-status", f.Panel);
            return f;
        }

        public static string Pct(float p) => Mathf.RoundToInt(p * 100f) + "%";

        public static async Task<DuelOutcome> Finish(DuelContext ctx, Frame f, bool win)
        {
            f.Status.text = win ? "Атака удалась!" : "Атака отбита!";
            f.Status.AddToClassList(win ? "win" : "lose");
            await Ui.Delay(1.1f * ctx.Speed, ctx.Cancellation);
            return new DuelOutcome(win ? DuelVerdict.Success : DuelVerdict.Fail);
        }

        /// <summary>Full-screen "pass the device" cover between two humans' secret choices on one device.</summary>
        public static async Task PassDevice(DuelContext ctx, Side to, string what)
        {
            ctx.Request.SetActor(null); // nobody's clock runs while the device changes hands
            VisualElement cover = Ui.El("pass-screen", ctx.Root);
            Ui.Lbl("Передайте устройство", "pass-title", cover);
            Ui.Lbl($"{UiText.SideNom(to)}: {what}.\n{UiText.SideNom(to.Opponent())}, не подсматривайте!", "pass-text", cover);
            Button ready = Ui.Btn("Я готов", null, "btn primary pass-btn", cover);
            try { await Ui.WaitClick(ready, ctx.Cancellation); }
            finally { cover.RemoveFromHierarchy(); }
        }

        /// <summary>Completes with the index of the element clicked (elements must be pickable).</summary>
        public static Task<int> WaitPick(VisualElement[] items, CancellationToken ct, System.Func<int, bool> allowed = null)
        {
            var tcs = new TaskCompletionSource<int>();
            var handlers = new EventCallback<PointerDownEvent>[items.Length];
            for (int i = 0; i < items.Length; i++)
            {
                int index = i;
                handlers[i] = _ => { if (allowed == null || allowed(index)) tcs.TrySetResult(index); };
                items[i].RegisterCallback(handlers[i]);
            }
            var reg = ct.Register(() => tcs.TrySetCanceled());
            tcs.Task.ContinueWith(_ =>
            {
                reg.Dispose();
                for (int i = 0; i < items.Length; i++) items[i].UnregisterCallback(handlers[i]);
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return tcs.Task;
        }
    }
}
