using System.Collections.Generic;
using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// "Прятки": the defender hides in k of N cells (picked by a human, or placed at random), the attacker opens one.
    /// Randomness comes from the automatic side, so P(attack wins) = 1 − k/N whenever one side is random.
    /// </summary>
    public sealed class HideSeekMiniGame : MonoBehaviour, IDuelMiniGame
    {
        static readonly HideSeekResolver SharedResolver = new HideSeekResolver();
        public IDuelResolver Resolver => SharedResolver;

        public async Task<DuelOutcome> Play(DuelContext ctx)
        {
            var ct = ctx.Cancellation;
            var (n, k) = HideSeekResolver.Layout(ctx.Breakdown.Chance);
            string defender = UiText.SideNom(ctx.Defender), attacker = UiText.SideNom(ctx.Attacker);
            DuelUi.Frame f = DuelUi.Build(ctx, "Прятки",
                $"{defender} прячутся в {k} из {n} клеток. {attacker} открывают одну: попали в укрытие — атака отбита.");

            VisualElement grid = Ui.El("hs-grid", f.Body);
            var cells = new VisualElement[n];
            for (int i = 0; i < n; i++) cells[i] = Ui.El("hs-cell", grid);

            // Phase 1: hiding spots.
            HashSet<int> hides;
            bool manual = ctx.DefenderIsHuman && !ctx.Request.HideSeekAutoPlaceForHuman;
            if (manual)
            {
                if (ctx.AttackerIsHuman)
                {
                    // The defender is about to invest effort: the attacker confirms the attack first.
                    ctx.Request.SetActor(ctx.Attacker);
                    f.Status.text = $"{attacker}: атаковать?";
                    Button go = Ui.Btn("Атаковать", null, "btn primary duel-roll", f.Panel);
                    bool committed = await DuelUi.CommitOrWithdraw(ctx, f, t => Ui.WaitClick(go, t));
                    go.RemoveFromHierarchy();
                    if (!committed) return DuelOutcome.Withdrawn;
                }
                else DuelUi.Committed(f);
                if (ctx.Request.SameDevice && ctx.AttackerIsHuman)
                    await DuelUi.PassDevice(ctx, ctx.Defender, $"выберите {k} укрытий");
                ctx.Request.SetActor(ctx.Defender);
                hides = await PickHides(ctx, f, cells, k);
                foreach (var c in cells) c.RemoveFromClassList("selected");
            }
            else
            {
                ctx.Request.SetActor(null); // nobody is choosing while spots are placed automatically
                hides = HideSeekResolver.RandomHides(n, k, ctx.Random);
                f.Status.text = "Укрытия расставлены";
                await Ui.Delay(0.3f * ctx.Speed, ct);
            }

            // Phase 2: the attacker opens one cell.
            int pick;
            if (ctx.AttackerIsHuman)
            {
                if (manual && ctx.Request.SameDevice)
                    await DuelUi.PassDevice(ctx, ctx.Attacker, "откройте одну клетку");
                ctx.Request.SetActor(ctx.Attacker);
                f.Status.text = $"{attacker}: откройте одну клетку";
                foreach (var c in cells) c.AddToClassList("pickable");
                if (manual)
                {
                    pick = await DuelUi.WaitPick(cells, ct); // already committed before the defender hid
                }
                else
                {
                    var (committed, chosen) = await DuelUi.CommitOrWithdrawPick(ctx, f, t => DuelUi.WaitPick(cells, t));
                    if (!committed) return DuelOutcome.Withdrawn;
                    pick = chosen;
                }
                foreach (var c in cells) c.RemoveFromClassList("pickable");
            }
            else
            {
                DuelUi.Committed(f);
                f.Status.text = $"{attacker} выбирают…";
                await Ui.Delay(0.6f * ctx.Speed, ct);
                pick = HideSeekResolver.RandomPick(n, ctx.Random);
            }
            ctx.Request.SetActor(null);

            // Reveal.
            cells[pick].AddToClassList("picked");
            await Ui.Delay(0.35f * ctx.Speed, ct);
            foreach (int h in hides)
            {
                cells[h].AddToClassList("hide");
                Ui.PieceIcon(ctx.Assets, ctx.Request.Defender.Type, ctx.Defender, "hs-icon", cells[h]);
            }
            DuelVerdict hsVerdict = HideSeekResolver.Resolve(hides, pick);
            return await DuelUi.Finish(ctx, f, hsVerdict, $"Открыта клетка {pick + 1} из {n}: {(hides.Contains(pick) ? "там защитник" : "пусто")}");
        }

        static async Task<HashSet<int>> PickHides(DuelContext ctx, DuelUi.Frame f, VisualElement[] cells, int k)
        {
            var chosen = new HashSet<int>();
            Button done = Ui.Btn("Готово", null, "btn primary duel-roll", f.Panel);
            done.SetEnabled(false);
            string who = UiText.SideNom(ctx.Defender);
            void Update()
            {
                f.Status.text = $"{who}: выберите укрытия ({chosen.Count}/{k})";
                done.SetEnabled(chosen.Count == k);
            }
            var handlers = new EventCallback<PointerDownEvent>[cells.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                int index = i;
                cells[i].AddToClassList("pickable");
                handlers[i] = _ =>
                {
                    if (chosen.Remove(index)) cells[index].RemoveFromClassList("selected");
                    else if (chosen.Count < k) { chosen.Add(index); cells[index].AddToClassList("selected"); }
                    Update();
                };
                cells[i].RegisterCallback(handlers[i]);
            }
            Update();
            try { await Ui.WaitClick(done, ctx.Cancellation); }
            finally
            {
                for (int i = 0; i < cells.Length; i++)
                {
                    cells[i].UnregisterCallback(handlers[i]);
                    cells[i].RemoveFromClassList("pickable");
                }
                done.RemoveFromHierarchy();
            }
            return chosen;
        }
    }
}
