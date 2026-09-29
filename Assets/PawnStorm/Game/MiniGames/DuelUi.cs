using System;
using System.Threading;
using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>Shared pieces of every mini-game screen: header with the visual breakdown, withdraw, result, "pass the device".</summary>
    public static class DuelUi
    {
        public sealed class Frame
        {
            public VisualElement Panel;
            public VisualElement Body;
            public Label Status;
            /// <summary>Withdraw button: visible while a human attacker has not committed yet.</summary>
            public Button Withdraw;
            /// <summary>× in the corner: the same withdrawal.</summary>
            public Button Close;
        }

        /// <param name="showOdds">False when the mini-game shows the odds itself (the dice legend).</param>
        public static Frame Build(DuelContext ctx, string gameName, string rules, bool showOdds = true)
        {
            var f = new Frame { Panel = Ui.El("duel-panel", ctx.Root) };
            f.Close = Ui.Btn("×", ctx.RequestWithdraw, "duel-close", f.Panel);
            f.Close.tooltip = L.T("duel.withdraw_esc");
            Ui.Lbl(L.T("duel.title_live", gameName), "duel-title", f.Panel);
            f.Panel.Add(BreakdownView.Build(ctx.Assets, ctx.Breakdown, ctx.Attacker, ctx.Odds, showOdds: showOdds));
            if (!string.IsNullOrEmpty(rules)) Ui.Lbl(rules, "duel-rules", f.Panel);
            f.Body = Ui.El("duel-body", f.Panel);
            f.Status = Ui.Lbl("", "duel-status", f.Panel);
            f.Withdraw = Ui.Btn(L.T("duel.withdraw_esc"), ctx.RequestWithdraw, "btn duel-withdraw", f.Panel);
            f.Withdraw.style.display = ctx.CanWithdraw ? DisplayStyle.Flex : DisplayStyle.None;
            f.Close.style.display = f.Withdraw.style.display;
            return f;
        }

        public static string Pct(float p) => Mathf.RoundToInt(p * 100f) + "%";

        /// <summary>
        /// Waits for the attacker's commitment (<paramref name="commit"/>) or a withdrawal, whichever comes first.
        /// Returns false if the attacker withdrew. After a commitment withdrawing is no longer possible.
        /// </summary>
        public static async Task<bool> CommitOrWithdraw(DuelContext ctx, Frame f, Func<CancellationToken, Task> commit)
        {
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.Cancellation))
            {
                Task done = commit(cts.Token);
                Task first = await Task.WhenAny(done, ctx.Withdrawn);
                cts.Cancel(); // detach whichever lost
                Committed(f);
                if (first == done)
                {
                    await done; // surfaces cancellation of the whole duel
                    return true;
                }
                ctx.Cancellation.ThrowIfCancellationRequested();
                return false;
            }
        }

        /// <summary>Same, for a commitment that yields a value (a picked cell or card).</summary>
        public static async Task<(bool committed, int value)> CommitOrWithdrawPick(DuelContext ctx, Frame f, Func<CancellationToken, Task<int>> commit)
        {
            int value = -1;
            bool ok = await CommitOrWithdraw(ctx, f, async t => { value = await commit(t); });
            return (ok, value);
        }

        /// <summary>
        /// The attacker's start of the duel: <paramref name="start"/> clicked or, with auto-start ticked, the auto-start
        /// pause (time to withdraw with Esc or to untick auto-start).
        /// Adds the auto-start checkbox, which also saves the choice for later duels. Returns false if the attacker withdrew.
        /// </summary>
        public static Task<bool> StartOrWithdraw(DuelContext ctx, Frame f, Button start) =>
            CommitOrWithdraw(ctx, f, t => WaitStart(ctx, f, start, t));

        static async Task WaitStart(DuelContext ctx, Frame f, Button start, CancellationToken ct)
        {
            var go = new TaskCompletionSource<bool>();
            IVisualElementScheduledItem timer = null;
            void Arm(bool on)
            {
                timer?.Pause();
                timer = on ? start.schedule.Execute(() => go.TrySetResult(true)).StartingIn((long)(ctx.Request.AutoStartPause * 1000f)) : null;
            }
            var auto = new Toggle(L.T("duel.auto_start")) { value = ctx.Request.AutoStart };
            auto.AddToClassList("duel-autostart");
            auto.RegisterValueChangedCallback(e =>
            {
                ctx.Request.AutoStart = e.newValue;
                ctx.AutoStartChanged?.Invoke(e.newValue);
                if (!go.Task.IsCompleted) Arm(e.newValue);
            });
            f.Panel.Add(auto);

            void Clicked() => go.TrySetResult(true);
            start.clicked += Clicked;
            Arm(ctx.Request.AutoStart);
            try
            {
                using (ct.Register(() => go.TrySetCanceled()))
                    await go.Task;
            }
            finally
            {
                start.clicked -= Clicked;
                timer?.Pause();
            }
        }

        public static void Committed(Frame f)
        {
            f.Withdraw.style.display = DisplayStyle.None;
            f.Close.style.display = DisplayStyle.None;
        }

        /// <summary>How long the result stays on screen before the board shows it.</summary>
        public const float ResultPause = 2.4f;

        public static Task<DuelOutcome> Finish(DuelContext ctx, Frame f, bool win) =>
            Finish(ctx, f, win ? DuelVerdict.Success : DuelVerdict.Fail);

        /// <param name="detail">Optional line above the verdict, e.g. the dice rolled.</param>
        public static async Task<DuelOutcome> Finish(DuelContext ctx, Frame f, DuelVerdict verdict, string detail = null)
        {
            Committed(f);
            bool win = verdict == DuelVerdict.Success;
            string head = L.T(verdict == DuelVerdict.Draw ? "duel.result.draw" : win ? "duel.result.win" : "duel.result.lose");
            f.Status.text = string.IsNullOrEmpty(detail) ? head : detail + "\n" + head;
            if (detail != null) ctx.Request.Trace.Detail = detail;
            if (verdict == DuelVerdict.Draw) f.Status.AddToClassList("tie");
            else
            {
                bool playerWon = ctx.AttackerIsHuman || !ctx.DefenderIsHuman ? win : !win;
                f.Status.AddToClassList(playerWon ? "win" : "lose");
            }
            await Ui.Delay(ResultPause * ctx.Speed, ctx.Cancellation);
            return new DuelOutcome(verdict);
        }

        /// <summary>Full-screen "pass the device" cover between two humans' secret choices on one device.</summary>
        public static async Task PassDevice(DuelContext ctx, Side to, string what)
        {
            ctx.Request.SetActor(null); // nobody's clock runs while the device changes hands
            VisualElement cover = Ui.El("pass-screen", ctx.Root);
            Ui.Lbl(L.T("duel.pass_device.title"), "pass-title", cover);
            Ui.Lbl(L.T("duel.pass_device.text", UiText.SideNom(to), what, UiText.SideNom(to.Opponent())), "pass-text", cover);
            Button ready = Ui.Btn(L.T("duel.pass_device.ready"), null, "btn primary pass-btn", cover);
            try { await Ui.WaitClick(ready, ctx.Cancellation); }
            finally { cover.RemoveFromHierarchy(); }
        }

        /// <summary>Completes with the index of the element clicked (elements must be pickable).</summary>
        public static Task<int> WaitPick(VisualElement[] items, CancellationToken ct, Func<int, bool> allowed = null)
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
