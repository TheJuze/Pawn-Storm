using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace PawnStorm.Game
{
    /// <summary>
    /// Duel by two independent dice rolls. Each side uses its already-calculated final power:
    /// diceSides = finalPower + 1, minimum d2. The attacker rolls two dice and keeps the higher one. Greater value wins; equal rolls are a tie that kills both pieces
    /// (a king cannot die, so a tie in a king's attack is rolled again).
    /// </summary>
    public sealed class InstantMiniGame : MonoBehaviour, IDuelMiniGame
    {
        static readonly InstantResolver SharedResolver = new InstantResolver();
        public IDuelResolver Resolver => SharedResolver;

        static string Percent(double value) => (value * 100d).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%";

        public async Task<DuelOutcome> Play(DuelContext ctx)
        {
            var ct = ctx.Cancellation;
            DuelUi.Frame f = DuelUi.Build(ctx, L.T(SharedResolver.NameKey), null, showOdds: false);

            var (attackSides, defenseSides) = InstantResolver.Dice(ctx.Breakdown);
            bool attackBoosted = attackSides > InstantResolver.DiceSides(ctx.Breakdown.Attack);
            bool defenseBoosted = defenseSides > InstantResolver.DiceSides(ctx.Breakdown.Defense);
            ctx.Request.Trace.Sides = new[] { attackSides, defenseSides };
            bool tieKills = InstantResolver.TieKillsBoth(ctx.Breakdown);
            DuelOdds odds = ctx.Odds;

            VisualElement legend = Ui.El("dice-legend", f.Body);
            Ui.Lbl(L.T("instant.attack_chip", attackSides, Percent(odds.Success)), "dice-chip attack", legend);
            if (tieKills) Ui.Lbl(L.T("instant.tie_chip", Percent(odds.Draw)), "dice-chip tie", legend);
            else Ui.Lbl(L.T("instant.tie_reroll_chip"), "dice-chip tie", legend);
            Ui.Lbl(L.T("instant.defense_chip", defenseSides, Percent(odds.Fail)), "dice-chip defense", legend);
            if (attackBoosted || defenseBoosted)
                Ui.Lbl(L.T("instant.die_boosted", L.T(attackBoosted ? "instant.die_attack" : "instant.die_defense"), Mathf.RoundToInt(ctx.Breakdown.MinChance * 100f)), "dice-note", f.Body);

            VisualElement dice = Ui.El("dice-row", f.Body);
            VisualElement attackPair = Ui.El("dice-pair", dice);
            var leftDie = new DieView(attackSides, DieView.Tone.Attack);
            var leftDie2 = new DieView(attackSides, DieView.Tone.Attack);
            attackPair.Add(leftDie);
            attackPair.Add(leftDie2);
            Label vs = Ui.Lbl("vs", "dice-eq", dice);
            var rightDie = new DieView(defenseSides, DieView.Tone.Defense);
            dice.Add(rightDie);

            Button roll = Ui.Btn(L.T("instant.roll"), null, "btn primary duel-roll", f.Panel);

            if (ctx.AttackerIsHuman)
            {
                f.Status.text = L.T("instant.roll_prompt", UiText.SideNom(ctx.Attacker));
                ctx.Request.SetActor(ctx.Attacker);
                bool committed = await DuelUi.CommitOrWithdraw(ctx, f, t => Ui.WaitClick(roll, t));
                if (!committed) return DuelOutcome.Withdrawn;
            }
            else
            {
                f.Status.text = L.T("instant.rolling", UiText.SideNom(ctx.Attacker));
                DuelUi.Committed(f);
                await Ui.Delay(0.4f * ctx.Speed, ct);
            }
            ctx.Request.SetActor(null);
            roll.SetEnabled(false);

            while (true)
            {
                int first = ctx.Random.NextInt(attackSides) + 1;
                int second = ctx.Random.NextInt(attackSides) + 1;
                int attackRoll = InstantResolver.AttackValue(first, second);
                int defenseRoll = ctx.Random.NextInt(defenseSides) + 1;
                ctx.Request.Trace.Rolls = new[] { first, second, defenseRoll };
                await Tumble(ctx, new[] { leftDie, leftDie2, rightDie }, new[] { attackSides, attackSides, defenseSides }, new[] { first, second, defenseRoll });
                // The lower attack die does not count.
                DieView best = first >= second ? leftDie : leftDie2, dropped = first >= second ? leftDie2 : leftDie;
                dropped.SetTone(DieView.Tone.Loser);
                vs.text = attackRoll > defenseRoll ? ">" : attackRoll < defenseRoll ? "<" : "=";

                DuelVerdict? verdict = InstantResolver.Resolve(attackRoll, defenseRoll);
                if (verdict == null && !tieKills)
                {
                    best.SetTone(DieView.Tone.Tie);
                    rightDie.SetTone(DieView.Tone.Tie);
                    f.Status.text = L.T("instant.king_reroll", attackRoll, defenseRoll);
                    await Ui.Delay(1.2f * ctx.Speed, ct);
                    leftDie.SetTone(DieView.Tone.Attack);
                    leftDie2.SetTone(DieView.Tone.Attack);
                    rightDie.SetTone(DieView.Tone.Defense);
                    vs.text = "vs";
                    continue;
                }

                DuelVerdict v = verdict ?? DuelVerdict.Draw;
                best.SetTone(v == DuelVerdict.Success ? DieView.Tone.Winner : v == DuelVerdict.Draw ? DieView.Tone.Tie : DieView.Tone.Loser);
                rightDie.SetTone(v == DuelVerdict.Fail ? DieView.Tone.Winner : v == DuelVerdict.Draw ? DieView.Tone.Tie : DieView.Tone.Loser);
                await Ui.Delay(0.5f * ctx.Speed, ct);
                return await DuelUi.Finish(ctx, f, v, L.T("instant.rolled", first, second, attackRoll, defenseRoll));
            }
        }

        static async Task Tumble(DuelContext ctx, DieView[] dice, int[] sides, int[] results)
        {
            var ct = ctx.Cancellation;
            float duration = 1.2f * ctx.Speed, t = 0f, nextFace = 0f;
            var jitter = new System.Random(results[0] * 31 ^ results[1] * 17 ^ results[2] * 7);
            while (t < duration)
            {
                ct.ThrowIfCancellationRequested();
                t += Time.unscaledDeltaTime;
                if (t >= nextFace)
                {
                    // Faces change slower as the dice settle.
                    nextFace = t + Mathf.Lerp(0.05f, 0.16f, t / duration);
                    float wobble = (1f - t / duration) * 25f;
                    for (int i = 0; i < dice.Length; i++)
                    {
                        dice[i].Value = jitter.Next(1, sides[i] + 1).ToString();
                        dice[i].Tilt = (float)(jitter.NextDouble() * 2 - 1) * wobble;
                    }
                }
                await Awaitable.NextFrameAsync(ct);
            }
            for (int i = 0; i < dice.Length; i++)
            {
                dice[i].Value = results[i].ToString();
                dice[i].Tilt = 0f;
            }
        }
    }
}
