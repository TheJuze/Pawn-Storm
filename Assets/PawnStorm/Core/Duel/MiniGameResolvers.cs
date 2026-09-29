using System;
using System.Collections.Generic;

namespace PawnStorm.Core
{
    /// <summary>
    /// "Hide-and-seek": a grid of N cells (4..20), the defender hides in k = round(P_def·N) of them (1..N−1),
    /// the attacker opens one cell; opening a hiding spot fails the attack. N minimises |k/N − P_def|.
    /// P(attack wins) = 1 − k/N whenever the hides or the pick is uniformly random.
    /// </summary>
    public sealed class HideSeekResolver : IDuelResolver
    {
        public const string IdValue = "hideseek";
        public const int MinCells = 4;
        public const int MaxCells = 20;

        public string Id => IdValue;
        public string NameKey => "minigame.hideseek";

        public DuelOdds Odds(DuelBreakdown b) => b.IsAutoSuccess ? DuelOdds.Certain : DuelOdds.Binary(EffectiveChance(b.Chance));

        public float EffectiveChance(float attackerChance)
        {
            var (cells, hides) = Layout(attackerChance);
            return 1f - hides / (float)cells;
        }

        /// <summary>Grid size and number of hiding spots for this attack chance. Ties go to the smaller grid.</summary>
        public static (int cells, int hides) Layout(float attackerChance)
        {
            double pDef = 1.0 - attackerChance;
            int bestN = MinCells, bestK = 1;
            double bestErr = double.MaxValue;
            for (int n = MinCells; n <= MaxCells; n++)
            {
                int k = Math.Min(n - 1, Math.Max(1, (int)Math.Floor(pDef * n + 0.5)));
                double err = Math.Abs(k / (double)n - pDef);
                if (err < bestErr - 1e-9)
                {
                    bestErr = err;
                    bestN = n;
                    bestK = k;
                }
            }
            return (bestN, bestK);
        }

        /// <summary>Uniformly random set of <paramref name="hides"/> distinct cells (automatic placement / AI).</summary>
        public static HashSet<int> RandomHides(int cells, int hides, IRandom rng)
        {
            var all = new int[cells];
            for (int i = 0; i < cells; i++) all[i] = i;
            for (int i = 0; i < hides; i++)
            {
                int j = i + rng.NextInt(cells - i);
                (all[i], all[j]) = (all[j], all[i]);
            }
            var set = new HashSet<int>();
            for (int i = 0; i < hides; i++) set.Add(all[i]);
            return set;
        }

        public static int RandomPick(int cells, IRandom rng) => rng.NextInt(cells);

        public static DuelVerdict Resolve(ICollection<int> hides, int pick) =>
            hides.Contains(pick) ? DuelVerdict.Fail : DuelVerdict.Success;
    }

    /// <summary>
    /// "Wheel": an attack sector and a defence sector proportional to the chances; one spin.
    /// The pointer position u ~ U[0,1) decides: u &lt; P → attack wins. Exact chance.
    /// </summary>
    public sealed class WheelResolver : IDuelResolver
    {
        public const string IdValue = "wheel";
        public string Id => IdValue;
        public string NameKey => "minigame.wheel";
        public DuelOdds Odds(DuelBreakdown b) => b.IsAutoSuccess ? DuelOdds.Certain : DuelOdds.Binary(EffectiveChance(b.Chance));
        public float EffectiveChance(float attackerChance) => attackerChance;

        /// <summary>Where the pointer stops, as a fraction of the circle measured from the start of the attack sector.</summary>
        public static float Spin(IRandom rng) => (float)rng.NextDouble();

        public static DuelVerdict Resolve(float pointer, float attackChance) =>
            pointer < attackChance ? DuelVerdict.Success : DuelVerdict.Fail;
    }

    /// <summary>
    /// "Cards": a deck of 20 face-down cards, swords = round(P·20) (1..19), the rest shields.
    /// The deck is shuffled at random; the attacker draws one: sword → attack wins. P = swords/20.
    /// </summary>
    public sealed class CardsResolver : IDuelResolver
    {
        public const string IdValue = "cards";
        public const int DeckSize = 20;

        public string Id => IdValue;
        public string NameKey => "minigame.cards";
        public DuelOdds Odds(DuelBreakdown b) => b.IsAutoSuccess ? DuelOdds.Certain : DuelOdds.Binary(EffectiveChance(b.Chance));
        public float EffectiveChance(float attackerChance) => Swords(attackerChance) / (float)DeckSize;

        public static int Swords(float attackerChance) =>
            Math.Min(DeckSize - 1, Math.Max(1, (int)Math.Floor(attackerChance * DeckSize + 0.5)));

        /// <summary>Shuffled deck, true = sword.</summary>
        public static bool[] Shuffle(int swords, IRandom rng)
        {
            var deck = new bool[DeckSize];
            for (int i = 0; i < swords; i++) deck[i] = true;
            for (int i = DeckSize - 1; i > 0; i--)
            {
                int j = rng.NextInt(i + 1);
                (deck[i], deck[j]) = (deck[j], deck[i]);
            }
            return deck;
        }

        public static DuelVerdict Resolve(bool[] deck, int pick) => deck[pick] ? DuelVerdict.Success : DuelVerdict.Fail;
    }
}
