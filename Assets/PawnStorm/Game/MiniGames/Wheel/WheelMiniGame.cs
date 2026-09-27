using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// "Колесо": green attack sector of size P, red defence sector; the attacker spins.
    /// The stop point u ~ U[0,1) is drawn first and the wheel is animated onto it: u &lt; P → attack wins.
    /// </summary>
    public sealed class WheelMiniGame : MonoBehaviour, IDuelMiniGame
    {
        static readonly WheelResolver SharedResolver = new WheelResolver();
        public IDuelResolver Resolver => SharedResolver;

        static readonly Color AttackColor = new Color32(0x4f, 0x7f, 0x23, 0xff);
        static readonly Color DefenceColor = new Color32(0x8a, 0x2d, 0x2d, 0xff);

        public async Task<DuelOutcome> Play(DuelContext ctx)
        {
            var ct = ctx.Cancellation;
            float p = ctx.Chance;
            string attacker = UiText.SideNom(ctx.Attacker);
            DuelUi.Frame f = DuelUi.Build(ctx, "Колесо",
                $"Зелёный сектор — атака ({DuelUi.Pct(p)}), красный — защита ({DuelUi.Pct(1f - p)}).");

            VisualElement holder = Ui.El("wheel-holder", f.Body);
            Ui.Lbl("▼", "wheel-pointer", holder);
            VisualElement wheel = Ui.El("wheel", holder);
            wheel.generateVisualContent += mgc => Draw(mgc, wheel.contentRect, p);

            if (ctx.AttackerIsHuman)
            {
                ctx.Request.SetActor(ctx.Attacker);
                f.Status.text = $"{attacker}: крутите колесо!";
                Button spin = Ui.Btn("Крутить", null, "btn primary duel-roll", f.Panel);
                if (!await DuelUi.CommitOrWithdraw(ctx, f, t => Ui.WaitClick(spin, t))) return DuelOutcome.Withdrawn;
                spin.SetEnabled(false);
            }
            else
            {
                DuelUi.Committed(f);
                f.Status.text = $"{attacker} крутят колесо…";
                await Ui.Delay(0.4f * ctx.Speed, ct);
            }
            ctx.Request.SetActor(null);

            float u = WheelResolver.Spin(ctx.Random);
            // A wheel point at fraction u (clockwise from the top) reaches the pointer after rotating by −u·360°;
            // five extra turns for show.
            float target = 5f * 360f - u * 360f;
            float duration = 2.6f * ctx.Speed, t = 0f;
            while (t < duration)
            {
                ct.ThrowIfCancellationRequested();
                t += Time.unscaledDeltaTime;
                float k = Mathf.Clamp01(t / duration);
                float eased = 1f - Mathf.Pow(1f - k, 3f);
                wheel.style.rotate = new Rotate(new Angle(target * eased, AngleUnit.Degree));
                await Awaitable.NextFrameAsync(ct);
            }
            wheel.style.rotate = new Rotate(new Angle(target, AngleUnit.Degree));

            DuelVerdict wheelVerdict = WheelResolver.Resolve(u, p);
            return await DuelUi.Finish(ctx, f, wheelVerdict, $"Стрелка остановилась на {Mathf.RoundToInt(u * 100f)}% (сектор атаки 0–{Mathf.RoundToInt(p * 100f)}%)");
        }

        static void Draw(MeshGenerationContext mgc, Rect rect, float p)
        {
            var painter = mgc.painter2D;
            Vector2 c = rect.center;
            float r = Mathf.Min(rect.width, rect.height) * 0.5f - 2f;
            // Painter angles: 0° = right, clockwise. The attack sector starts at the top (−90°).
            float start = -90f, split = -90f + p * 360f, end = 270f;
            Sector(painter, c, r, start, split, AttackColor);
            Sector(painter, c, r, split, end, DefenceColor);
            painter.strokeColor = new Color(1f, 1f, 1f, 0.85f);
            painter.lineWidth = 3f;
            painter.BeginPath();
            painter.Arc(c, r, new Angle(0f, AngleUnit.Degree), new Angle(360f, AngleUnit.Degree));
            painter.Stroke();
        }

        static void Sector(Painter2D painter, Vector2 c, float r, float from, float to, Color color)
        {
            if (to - from <= 0.01f) return;
            painter.fillColor = color;
            painter.BeginPath();
            painter.MoveTo(c);
            painter.Arc(c, r, new Angle(from, AngleUnit.Degree), new Angle(to, AngleUnit.Degree));
            painter.ClosePath();
            painter.Fill();
        }
    }
}
