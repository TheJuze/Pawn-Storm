using System;
using System.Collections.Generic;

namespace PawnStorm.Core
{
    /// <summary>Chances of the three duel results. Fail = 1 − Success − Draw.</summary>
    public readonly struct DuelOdds
    {
        public readonly float Success;
        /// <summary>Tie: attacker and defender both die (only mini-games that can tie).</summary>
        public readonly float Draw;
        public float Fail => Math.Max(0f, 1f - Success - Draw);

        public DuelOdds(float success, float draw = 0f)
        {
            Success = success;
            Draw = draw;
        }

        public static DuelOdds Binary(float success) => new DuelOdds(success, 0f);
        public static readonly DuelOdds Certain = new DuelOdds(1f, 0f);

        public override string ToString() => $"{Success:0.###}/{Draw:0.###}/{Fail:0.###}";
    }

    /// <summary>Core side of a duel mini-game: identity and the odds its mechanics actually produce.</summary>
    public interface IDuelResolver
    {
        string Id { get; }
        /// <summary>Translation key of this mini-game's display name, e.g. "minigame.instant".</summary>
        string NameKey { get; }
        /// <summary>Exact odds of this mini-game for a duel; the UI shows exactly these.</summary>
        DuelOdds Odds(DuelBreakdown b);
    }

    /// <summary>
    /// "Мгновенно": dice with ⌈final power⌉ + 1 sides (at least a d2). The attacker rolls two and keeps the higher
    /// (advantage), the defender rolls one. Higher value wins;
    /// equal rolls are a tie that kills both pieces. A king can never die, so ties in a king's attack are rerolled.
    /// Minimum chance: if the weaker side would win less often than MinChance, its die grows until it does.
    /// </summary>
    public sealed class InstantResolver : IDuelResolver
    {
        public const string IdValue = "instant";
        public string Id => IdValue;
        public string NameKey => "minigame.instant";

        public DuelOdds Odds(DuelBreakdown b)
        {
            if (b.IsAutoSuccess) return DuelOdds.Certain;
            var (a, d) = Dice(b);
            var (attack, draw, _) = Effective(a, d, TieKillsBoth(b));
            return new DuelOdds((float)attack, (float)draw);
        }

        /// <summary>
        /// Dice actually rolled: sizes from the final powers, then the weaker side's die is enlarged until its win chance
        /// reaches MinChance (the same floor the formula chance has).
        /// </summary>
        public static (int attack, int defense) Dice(DuelBreakdown b)
        {
            int a = DiceSides(b.Attack), d = DiceSides(b.Defense);
            double min = b.MinChance;
            bool ties = TieKillsBoth(b);
            for (int guard = 0; guard < 2000; guard++)
            {
                var p = Effective(a, d, ties);
                if (p.attack < min) a++;
                else if (p.defense < min) d++;
                else break;
            }
            return (a, d);
        }

        /// <summary>Odds for these dice; without deadly ties (king) a tie is rerolled, so it is spread over the two results.</summary>
        public static (double attack, double draw, double defense) Effective(int a, int d, bool tiesKill)
        {
            var p = Sides(a, d);
            if (tiesKill) return p;
            double rest = 1d - p.draw;
            return (p.attack / rest, 0d, p.defense / rest);
        }

        /// <summary>False for a king's attack: a tie is rolled again.</summary>
        public static bool TieKillsBoth(DuelBreakdown b) => b.AttackerType != PieceType.King;

        public static int DiceSides(float finalPower)
        {
            if (float.IsNaN(finalPower) || float.IsInfinity(finalPower)) finalPower = 1f;
            finalPower = Math.Max(1f, finalPower);
            return Math.Max(2, (int)Math.Ceiling(finalPower - 1e-4f) + 1); // 1e-4: float noise must not add a side
        }

        /// <summary>Attack win / tie / defence win: best of two attack dice against one defence die, sized from the final powers.</summary>
        public static (double attack, double draw, double defense) Probabilities(float attackPower, float defensePower) =>
            Sides(DiceSides(attackPower), DiceSides(defensePower));

        /// <summary>Best of two dA against one dD.</summary>
        public static (double attack, double draw, double defense) Sides(int a, int d)
        {
            double attack = 0d, draw = 0d;
            for (int k = 1; k <= a; k++)
            {
                double pBest = (2d * k - 1d) / ((double)a * a); // P(max of two dA = k)
                attack += pBest * Math.Min(k - 1, d) / d;
                if (k <= d) draw += pBest / d;
            }
            return (attack, draw, Math.Max(0d, 1d - attack - draw));
        }

        /// <summary>The attacker's value: the higher of its two dice.</summary>
        public static int AttackValue(int first, int second) => Math.Max(first, second);

        public static DuelVerdict? Resolve(int attackRoll, int defenseRoll) =>
            attackRoll == defenseRoll ? (DuelVerdict?)null : attackRoll > defenseRoll ? DuelVerdict.Success : DuelVerdict.Fail;

        /// <summary>One whole duel without UI (AI vs AI, missing prefab, Monte-Carlo tests).</summary>
        public static DuelVerdict Roll(DuelBreakdown b, IRandom rng)
        {
            if (b.IsAutoSuccess) return DuelVerdict.Success;
            var (a, d) = Dice(b);
            while (true)
            {
                int best = AttackValue(rng.NextInt(a) + 1, rng.NextInt(a) + 1);
                DuelVerdict? v = Resolve(best, rng.NextInt(d) + 1);
                if (v.HasValue) return v.Value;
                if (TieKillsBoth(b)) return DuelVerdict.Draw;
            }
        }
    }

    public static class DuelResolvers
    {
        /// <summary>Resolver the rules name (Specific mode), or null in RandomEachDuel mode / when the id is unknown.</summary>
        public static IDuelResolver Preferred(RuleSet r, IReadOnlyList<IDuelResolver> available)
        {
            if (r.MiniGameMode == MiniGameMode.RandomEachDuel) return null;
            foreach (IDuelResolver x in available)
                if (x.Id == r.MiniGameId) return x;
            return null;
        }

        /// <summary>Resolver for the next duel: the configured one, a random one, or the first available as fallback.</summary>
        public static IDuelResolver Pick(RuleSet r, IReadOnlyList<IDuelResolver> available, IRandom rng)
        {
            if (available == null || available.Count == 0) return new InstantResolver();
            if (r.MiniGameMode == MiniGameMode.RandomEachDuel) return available[rng.NextInt(available.Count)];
            return Preferred(r, available) ?? available[0];
        }

        /// <summary>
        /// Odds a duel will really be played with before the mini-game is known: the configured mini-game's odds,
        /// or in RandomEachDuel mode the average over all mini-games (each is picked with equal probability).
        /// </summary>
        public static DuelOdds Expected(RuleSet r, IReadOnlyList<IDuelResolver> available, DuelBreakdown b)
        {
            if (b.IsAutoSuccess) return DuelOdds.Certain;
            if (available == null || available.Count == 0) return new InstantResolver().Odds(b);
            if (r.MiniGameMode != MiniGameMode.RandomEachDuel) return (Preferred(r, available) ?? available[0]).Odds(b);
            float s = 0f, d = 0f;
            foreach (IDuelResolver x in available)
            {
                DuelOdds o = x.Odds(b);
                s += o.Success;
                d += o.Draw;
            }
            return new DuelOdds(s / available.Count, d / available.Count);
        }
    }
}
