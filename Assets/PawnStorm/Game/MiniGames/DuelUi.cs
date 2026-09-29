using System;
using System.Threading;
using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>Shared pieces of every mini-game screen: title, the breakdown under "Details", withdraw ×, result, "pass the device".</summary>
    public static class DuelUi
    {
        public sealed class Frame
        {
            public VisualElement Panel;
            public VisualElement Body;
            public Label Status;
            /// <summary>× in the corner: withdraws the attack (as Esc) while a human attacker has not committed yet.</summary>
            public Button Close;
        }

        /// <param name="matchupAbove">False when the mini-game places the attacker ⚔ defender pieces itself (the dice row).</param>
        public static Frame Build(DuelContext ctx, string rules, bool matchupAbove = true)
        {
            var f = new Frame { Panel = Ui.El("duel-panel", ctx.Root) };
            f.Close = Ui.Btn("×", ctx.RequestWithdraw, "duel-close", f.Panel);
            f.Close.tooltip = L.T("duel.withdraw_esc");
            // Same layout as the history's duel window (DuelReplayView): title, the game, the result, then "Details".
            Ui.Lbl(L.T("duel.title"), "duel-title", f.Panel);
            if (matchupAbove) f.Panel.Add(BreakdownView.Matchup(ctx.Assets, ctx.Breakdown, ctx.Attacker));
            f.Body = Ui.El("duel-body", f.Panel);
            f.Status = Ui.Lbl("", "duel-status", f.Panel);
            VisualElement details = Details(f.Panel);
            if (!string.IsNullOrEmpty(rules)) Ui.Lbl(rules, "duel-rules", details);
            details.Add(BreakdownView.Build(ctx.Assets, ctx.Breakdown, ctx.Attacker, ctx.Odds, ctx.Me, ctx.Dialogs));
            f.Close.style.display = ctx.CanWithdraw ? DisplayStyle.Flex : DisplayStyle.None;
            return f;
        }

        public static string Pct(float p) => Mathf.RoundToInt(p * 100f) + "%";

        /// <summary>A "Details" / "Hide details" button in <paramref name="parent"/>; returns the hidden container it opens.</summary>
        public static VisualElement Details(VisualElement parent)
        {
            Button toggle = Ui.Btn(L.T("duel.details"), null, "btn duel-details", parent);
            VisualElement details = Ui.El("duel-details-body", parent);
            details.style.display = DisplayStyle.None;
            toggle.clicked += () =>
            {
                bool show = details.style.display == DisplayStyle.None;
                details.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                toggle.text = L.T(show ? "duel.details_hide" : "duel.details");
            };
            return details;
        }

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
        /// The attacker's start of the duel: <paramref name="start"/> clicked or, with auto-start on (the checkbox
        /// by the move list), the auto-start pause (time to withdraw with Esc). Returns false if the attacker withdrew.
        /// </summary>
        public static Task<bool> StartOrWithdraw(DuelContext ctx, Frame f, Button start) =>
            CommitOrWithdraw(ctx, f, t => WaitStart(ctx, start, t));

        static async Task WaitStart(DuelContext ctx, Button start, CancellationToken ct)
        {
            var go = new TaskCompletionSource<bool>();
            IVisualElementScheduledItem timer = ctx.Request.AutoStart
                ? start.schedule.Execute(() => go.TrySetResult(true)).StartingIn((long)(ctx.Request.AutoStartPause * 1000f))
                : null;
            void Clicked() => go.TrySetResult(true);
            start.clicked += Clicked;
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

        public static void Committed(Frame f) => f.Close.style.display = DisplayStyle.None;

        /// <summary>"Win! 80%": the verdict as <paramref name="me"/> sees it, and how likely it was.</summary>
        public static string ResultText(DuelVerdict verdict, DuelOdds odds, Side attacker, Side me)
        {
            float p = verdict == DuelVerdict.Draw ? odds.Draw : verdict == DuelVerdict.Success ? odds.Success : odds.Fail;
            return $"{L.T("duel.result." + ResultClass(verdict, attacker, me))} {BreakdownView.Pct(p)}";
        }

        /// <summary>"win" / "lose" / "tie" style of a verdict as <paramref name="me"/> sees it.</summary>
        public static string ResultClass(DuelVerdict verdict, Side attacker, Side me) =>
            verdict == DuelVerdict.Draw ? "tie" : (verdict == DuelVerdict.Success) == (me == attacker) ? "win" : "lose";

        /// <summary>How long the result stays on screen before the board shows it.</summary>
        public const float ResultPause = 2.4f;

        public static Task<DuelOutcome> Finish(DuelContext ctx, Frame f, bool win) =>
            Finish(ctx, f, win ? DuelVerdict.Success : DuelVerdict.Fail);

        /// <param name="detail">Optional line above the verdict (e.g. the card drawn), also kept in the duel's record.</param>
        public static async Task<DuelOutcome> Finish(DuelContext ctx, Frame f, DuelVerdict verdict, string detail = null)
        {
            Committed(f);
            string result = ResultText(verdict, ctx.Odds, ctx.Attacker, ctx.Me);
            f.Status.text = string.IsNullOrEmpty(detail) ? result : detail + "\n" + result;
            if (detail != null) ctx.Request.Trace.Detail = detail;
            f.Status.AddToClassList(ResultClass(verdict, ctx.Attacker, ctx.Me));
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
