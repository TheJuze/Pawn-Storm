using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace PawnStorm.Core.Tests
{
    /// <summary>
    /// Main mini-game contract: when at least one side chooses randomly, P(attack wins) == EffectiveChance.
    /// 100 000 runs, tolerance ±0.5%.
    /// </summary>
    public class MiniGameResolverTests
    {
        const int Runs = 100000;
        const double Tolerance = 0.005;
        static readonly float[] Chances = { 0.05f, 0.2f, 0.375f, 0.5f, 0.6667f, 0.95f };

        [Test]
        public void HideSeek_Layout_WithinBounds_AndBestFit()
        {
            for (int i = 0; i <= 100; i++)
            {
                float p = i / 100f;
                var (n, k) = HideSeekResolver.Layout(p);
                Assert.That(n, Is.InRange(HideSeekResolver.MinCells, HideSeekResolver.MaxCells));
                Assert.That(k, Is.InRange(1, n - 1));
                double err = System.Math.Abs(k / (double)n - (1 - p));
                for (int m = 4; m <= 20; m++)
                {
                    int km = System.Math.Min(m - 1, System.Math.Max(1, (int)System.Math.Floor((1 - p) * m + 0.5)));
                    Assert.LessOrEqual(err, System.Math.Abs(km / (double)m - (1 - p)) + 1e-9, $"p={p}: N={m} would be better");
                }
            }
            Assert.AreEqual((4, 2), HideSeekResolver.Layout(0.5f));
            Assert.AreEqual(0.4f, new HideSeekResolver().EffectiveChance(0.4f), 1e-6f);
        }

        [Test]
        public void HideSeek_RandomHides_AreDistinctAndCounted()
        {
            var rng = new SeededRandom(1);
            for (int i = 0; i < 200; i++)
            {
                HashSet<int> h = HideSeekResolver.RandomHides(17, 6, rng);
                Assert.AreEqual(6, h.Count);
                Assert.That(h.All(c => c >= 0 && c < 17));
            }
        }

        [Test]
        public void HideSeek_MonteCarlo_RandomHidesHumanPick()
        {
            var rng = new SeededRandom(11);
            foreach (float p in Chances)
            {
                var (n, k) = HideSeekResolver.Layout(p);
                float eff = new HideSeekResolver().EffectiveChance(p);
                int wins = 0;
                for (int i = 0; i < Runs; i++)
                    if (HideSeekResolver.Resolve(HideSeekResolver.RandomHides(n, k, rng), 0) == DuelVerdict.Success) wins++;
                Assert.AreEqual(eff, wins / (double)Runs, Tolerance, $"p={p}");
            }
        }

        [Test]
        public void HideSeek_MonteCarlo_HumanHidesRandomPick()
        {
            var rng = new SeededRandom(12);
            foreach (float p in Chances)
            {
                var (n, k) = HideSeekResolver.Layout(p);
                var hides = new HashSet<int>(Enumerable.Range(0, k)); // a "human" always hides in the first cells
                float eff = new HideSeekResolver().EffectiveChance(p);
                int wins = 0;
                for (int i = 0; i < Runs; i++)
                    if (HideSeekResolver.Resolve(hides, HideSeekResolver.RandomPick(n, rng)) == DuelVerdict.Success) wins++;
                Assert.AreEqual(eff, wins / (double)Runs, Tolerance, $"p={p}");
            }
        }

        [Test]
        public void Wheel_MonteCarlo()
        {
            var rng = new SeededRandom(13);
            foreach (float p in Chances)
            {
                int wins = 0;
                for (int i = 0; i < Runs; i++)
                    if (WheelResolver.Resolve(WheelResolver.Spin(rng), p) == DuelVerdict.Success) wins++;
                Assert.AreEqual(new WheelResolver().EffectiveChance(p), wins / (double)Runs, Tolerance, $"p={p}");
            }
        }

        [Test]
        public void Cards_DeckComposition()
        {
            Assert.AreEqual(1, CardsResolver.Swords(0.01f));
            Assert.AreEqual(19, CardsResolver.Swords(0.99f));
            Assert.AreEqual(8, CardsResolver.Swords(0.4f));
            bool[] deck = CardsResolver.Shuffle(8, new SeededRandom(2));
            Assert.AreEqual(20, deck.Length);
            Assert.AreEqual(8, deck.Count(x => x));
            Assert.AreEqual(0.4f, new CardsResolver().EffectiveChance(0.41f), 1e-6f);
        }

        [Test]
        public void Cards_MonteCarlo_AnyFixedPick()
        {
            var rng = new SeededRandom(14);
            foreach (float p in Chances)
            {
                float eff = new CardsResolver().EffectiveChance(p);
                int swords = CardsResolver.Swords(p);
                int wins = 0;
                for (int i = 0; i < Runs; i++)
                    if (CardsResolver.Resolve(CardsResolver.Shuffle(swords, rng), 7) == DuelVerdict.Success) wins++;
                Assert.AreEqual(eff, wins / (double)Runs, Tolerance, $"p={p}");
            }
        }

        [Test]
        public void Odds_AreValidDistributions()
        {
            var resolvers = new IDuelResolver[] { new InstantResolver(), new HideSeekResolver(), new WheelResolver(), new CardsResolver() };
            var r = new RuleSet();
            for (int a = 0; a <= 20; a++)
                for (int d = 0; d <= 20; d++)
                    foreach (IDuelResolver x in resolvers)
                    {
                        DuelBreakdown b = DuelMath.FromValues(a, d, 0, 0, r);
                        b.AttackerType = PieceType.Rook;
                        DuelOdds o = x.Odds(b);
                        Assert.That(o.Success, Is.InRange(0f, 1f));
                        Assert.That(o.Draw, Is.InRange(0f, 1f));
                        Assert.AreEqual(1f, o.Success + o.Draw + o.Fail, 1e-5f);
                    }
        }

        [Test]
        public void RuleSet_Sanitize_ClampsNonsense()
        {
            var r = new RuleSet { UnderdogK = 5f, MinChance = 0.9f, QueenPower = -3f, MiniGameId = "", TakebackLimitVsAI = -7,
                                  FailedAttackOutcome = (FailedAttackOutcome)99, SupportFactor = float.NaN }.Sanitize();
            Assert.AreEqual(1f, r.UnderdogK);
            Assert.AreEqual(0.49f, r.MinChance);
            Assert.AreEqual(0.1f, r.QueenPower);
            Assert.AreEqual(InstantResolver.IdValue, r.MiniGameId);
            Assert.AreEqual(-1, r.TakebackLimitVsAI);
            Assert.AreEqual(FailedAttackOutcome.WinnerTakesSquare, r.FailedAttackOutcome);
            Assert.AreEqual(0f, r.SupportFactor);

            var d = new RuleSet();
            var clean = new RuleSet().Sanitize();
            foreach (var f in typeof(RuleSet).GetFields())
                Assert.AreEqual(f.GetValue(d), f.GetValue(clean), $"defaults must survive Sanitize: {f.Name}");
        }
    }
}
