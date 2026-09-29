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

        public async Task<DuelOutcome> Play(DuelContext ctx)
        {
            var ct = ctx.Cancellation;
            DuelUi.Frame f = DuelUi.Build(ctx, null, matchupAbove: false);

            var (attackSides, defenseSides) = InstantResolver.Dice(ctx.Breakdown);
            ctx.Request.Trace.Sides = new[] { attackSides, defenseSides };
            bool tieKills = InstantResolver.TieKillsBoth(ctx.Breakdown);

            // Attacker, its dice, ⚔, the defender's die, defender.
            VisualElement dice = Ui.El("dice-row", f.Body);
            Ui.PieceIcon(ctx.Assets, ctx.Breakdown.AttackerType, ctx.Attacker, "bd-matchup-piece", dice);
            VisualElement attackPair = Ui.El("dice-pair", dice);
            var leftDie = new DieView(attackSides, DieView.Tone.Attack);
            var leftDie2 = new DieView(attackSides, DieView.Tone.Attack);
            attackPair.Add(leftDie);
            attackPair.Add(leftDie2);
            Label vs = Ui.Lbl(BreakdownView.AttackIcon, "dice-eq", dice);
            var rightDie = new DieView(defenseSides, DieView.Tone.Defense);
            dice.Add(rightDie);
            Ui.PieceIcon(ctx.Assets, ctx.Breakdown.DefenderType, ctx.Defender, "bd-matchup-piece", dice);

            Button roll = Ui.Btn(L.T("instant.roll"), null, "btn primary duel-roll", f.Panel);

            if (ctx.AttackerIsHuman)
            {
                ctx.Request.SetActor(ctx.Attacker);
                if (!await DuelUi.StartOrWithdraw(ctx, f, roll)) return DuelOutcome.Withdrawn;
            }
            else
            {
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
                    vs.text = BreakdownView.AttackIcon;
                    continue;
                }

                DuelVerdict v = verdict ?? DuelVerdict.Draw;
                best.SetTone(v == DuelVerdict.Success ? DieView.Tone.Winner : v == DuelVerdict.Draw ? DieView.Tone.Tie : DieView.Tone.Loser);
                rightDie.SetTone(v == DuelVerdict.Fail ? DieView.Tone.Winner : v == DuelVerdict.Draw ? DieView.Tone.Tie : DieView.Tone.Loser);
                await Ui.Delay(0.5f * ctx.Speed, ct);
                // The dice show the roll: the text goes only into the record, not the window.
                ctx.Request.Trace.Detail = L.T("instant.rolled", first, second, attackRoll, defenseRoll);
                return await DuelUi.Finish(ctx, f, v);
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
