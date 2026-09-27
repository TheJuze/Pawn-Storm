using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// "Мгновенно": the chance as a bar (attack part / defence part), one roll, a short marker animation.
    /// The roll u ~ U[0,1) decides: u &lt; chance → attack wins. The marker stops at u, so what you see is what happened.
    /// </summary>
    public sealed class InstantMiniGame : MonoBehaviour, IDuelMiniGame
    {
        static readonly InstantResolver SharedResolver = new InstantResolver();
        public IDuelResolver Resolver => SharedResolver;

        public async Task<DuelOutcome> Play(DuelContext ctx)
        {
            var ct = ctx.Cancellation;
            float p = ctx.Chance;

            VisualElement panel = Ui.El("duel-panel", ctx.Root);
            Ui.Lbl("Дуэль", "duel-title", panel);

            VisualElement vs = Ui.El("duel-vs", panel);
            Ui.PieceIcon(ctx.Assets, ctx.Request.Attacker.Type, ctx.Attacker, "duel-piece", vs);
            Ui.Lbl("⚔", "duel-vs-mark", vs);
            Ui.PieceIcon(ctx.Assets, ctx.Request.Defender.Type, ctx.Defender, "duel-piece", vs);

            Ui.Lbl(ctx.Breakdown.ToString(), "duel-breakdown", panel);

            VisualElement bar = Ui.El("chance-bar", panel);
            VisualElement attackPart = Ui.El("chance-attack", bar);
            attackPart.style.width = Length.Percent(p * 100f);
            Ui.Lbl($"{Mathf.RoundToInt(p * 100f)}%", "chance-label", attackPart);
            VisualElement marker = Ui.El("chance-marker", bar);
            marker.style.left = Length.Percent(0);

            Label status = Ui.Lbl("", "duel-status", panel);
            Button roll = Ui.Btn("Бросить", null, "btn primary duel-roll", panel);

            if (ctx.AttackerIsHuman)
            {
                status.text = $"{UiText.SideNom(ctx.Attacker)} атакуют — бросайте!";
                ctx.Request.SetActor(ctx.Attacker);
                await Ui.WaitClick(roll, ct);
            }
            else
            {
                status.text = $"{UiText.SideNom(ctx.Attacker)} атакуют…";
                await Ui.Delay(0.4f * ctx.Speed, ct);
            }
            ctx.Request.SetActor(null);
            roll.SetEnabled(false);

            // One random draw decides the duel and places the marker (Monte-Carlo contract: P(win) == p).
            float u = (float)ctx.Random.NextDouble();
            bool win = u < p;

            float duration = 0.9f * ctx.Speed;
            float t = 0f;
            while (t < duration)
            {
                ct.ThrowIfCancellationRequested();
                t += Time.unscaledDeltaTime;
                float k = Mathf.Clamp01(t / duration);
                // Two fast sweeps that decelerate onto u.
                float sweep = Mathf.PingPong(k * 3f, 1f);
                float pos = Mathf.Lerp(sweep, u, k * k);
                marker.style.left = Length.Percent(pos * 100f);
                await Awaitable.NextFrameAsync(ct);
            }
            marker.style.left = Length.Percent(u * 100f);

            status.text = win ? "Атака удалась!" : "Атака отбита!";
            status.AddToClassList(win ? "win" : "lose");
            await Ui.Delay(0.8f * ctx.Speed, ct);
            return new DuelOutcome(win ? DuelVerdict.Success : DuelVerdict.Fail);
        }
    }
}
