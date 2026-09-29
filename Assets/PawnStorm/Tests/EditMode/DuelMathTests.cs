using System.Linq;
using NUnit.Framework;

namespace PawnStorm.Core.Tests
{
    public class DuelMathTests
    {
        const float Eps = 0.0005f;
        /// <summary>Defender underdog off: these tests pin the base formula, support and pins; it has its own tests.</summary>
        static readonly RuleSet Defaults = new RuleSet { DefenderUnderdogK = 0f };

        static DuelBreakdown Duel(string fen, string uci, RuleSet r = null)
        {
            var pos = Fen.Parse(fen);
            var moves = new System.Collections.Generic.List<Move>();
            MoveGenerator.GeneratePseudoLegal(pos, moves);
            return DuelMath.Compute(pos, moves.Single(m => m.ToUci() == uci), r ?? Defaults);
        }

        [Test]
        public void Control_KnightTakesPawn_66_7()
        {
            Assert.AreEqual(2f / 3f, DuelMath.FromValues(3, 1, 0, 0, Defaults).Chance, Eps);
        }

        [Test]
        public void Control_EqualPieces_50()
        {
            foreach (float p in new[] { 1f, 3f, 5f, 9f })
                Assert.AreEqual(0.5f, DuelMath.FromValues(p, p, 0, 0, Defaults).Chance, Eps);
        }

        [Test]
        public void Control_PawnTakesQueen_A5_D9_37_5()
        {
            var b = DuelMath.FromValues(1, 9, 0, 0, Defaults);
            Assert.AreEqual(5f, b.Attack, Eps);
            Assert.AreEqual(4f, b.Underdog, Eps);
            Assert.AreEqual(9f, b.Defense, Eps);
            Assert.AreEqual(0.375f, b.Chance, Eps);
        }

        [Test]
        public void Chance_IsClampedToMinChance()
        {
            var r = new RuleSet { UnderdogK = 0f, DefenderUnderdogK = 0f };
            Assert.AreEqual(0.05f, DuelMath.FromValues(1, 100, 0, 0, r).Chance, Eps);
            Assert.AreEqual(0.95f, DuelMath.FromValues(100, 1, 0, 0, r).Chance, Eps);
            Assert.Less(DuelMath.FromValues(1, 100, 0, 0, r).RawChance, 0.05f);
        }

        [Test]
        public void Chance_AlwaysWithin5And95_RandomSweep()
        {
            var rnd = new SeededRandom(7);
            for (int i = 0; i < 20000; i++)
            {
                var r = new RuleSet { UnderdogK = (float)rnd.NextDouble() };
                float a = (float)(rnd.NextDouble() * 30), d = (float)(rnd.NextDouble() * 30);
                float s = (float)(rnd.NextDouble() * 5), p = (float)(rnd.NextDouble() * 5);
                float c = DuelMath.FromValues(a, d, s, p, r).Chance;
                Assert.That(c, Is.InRange(0.05f - 1e-6f, 0.95f + 1e-6f));
            }
        }

        [Test]
        public void Defense_NeverBelowZero()
        {
            var b = DuelMath.FromValues(3, 1, 0, 3, Defaults);
            Assert.AreEqual(0f, b.Defense);
        }

        [Test]
        public void BreakdownText_MatchesSpecExample()
        {
            var b = DuelMath.FromValues(1, 9, 2, 1, Defaults);
            b.AttackerType = PieceType.Pawn;
            b.DefenderType = PieceType.Queen;
            Assert.AreEqual("Pawn 1 + underdog 4 → 5  |  Queen 9 + support 2 − pressure 1 → 10  |  attack 35%", b.ToString());
        }

        [Test]
        public void Board_NoSupport_KnightTakesPawn()
        {
            var b = Duel("4k3/8/8/3p4/8/4N3/8/4K3 w - - 0 1", "e3d5");
            Assert.AreEqual(0, b.SupportCount);
            Assert.AreEqual(0, b.PressureCount);
            Assert.AreEqual(2f / 3f, b.Chance, Eps);
        }

        const string SupportFen = "4k3/8/2p1p3/3p4/4P3/4N3/8/4K3 w - - 0 1";

        [Test]
        public void Board_FlatSupportAndPressure()
        {
            var b = Duel(SupportFen, "e3d5", new RuleSet { SupportMode = SupportMode.Flat, DefenderUnderdogK = 0f });
            Assert.AreEqual(2, b.SupportCount);
            Assert.AreEqual(1, b.PressureCount, "e4 pawn presses; the capturing knight itself does not count");
            Assert.AreEqual(2f, b.Support, Eps);
            Assert.AreEqual(1f, b.Pressure, Eps);
            Assert.AreEqual(2f, b.Defense, Eps);
            Assert.AreEqual(4f / 7f, b.Chance, Eps);
        }

        [Test]
        public void Board_ProportionalSupport_HalfBasePowerRoundedDown()
        {
            // Default rules: two pawn supporters 0.5 + 0.5 = 1; one pawn pressing 0.5 rounds down to 0.
            var b = Duel(SupportFen, "e3d5");
            Assert.AreEqual(1f, b.Support, Eps);
            Assert.AreEqual(0f, b.Pressure, Eps);
            Assert.AreEqual(2f, b.Defense, Eps);
            CollectionAssert.AreEqual(new[] { (PieceType.Pawn, 0.5f), (PieceType.Pawn, 0.5f) }, b.Supporters, "each helper's share, before rounding");
            CollectionAssert.AreEqual(new[] { (PieceType.Pawn, 0.5f) }, b.Pressers);
            Assert.AreEqual(4f / 7f, b.Chance, Eps);
        }

        [Test]
        public void Board_ProportionalSupport_UsesBasePowerOfWoundedHelper()
        {
            // d5 defended by a wounded knight on b6 (base 3): 1.5 rounds down to 1, the wound does not count.
            var b = Duel("4k3/8/1n6/3p4/8/4N3/8/4K3 w - - 0 1 b6:1", "e3d5");
            Assert.AreEqual(1, b.SupportCount);
            Assert.AreEqual(1f, b.Support, Eps);
        }

        [Test]
        public void Board_SupportIsCapped()
        {
            // d5 defended by pawns c6, e6, knights b6 (b6->d5) and f6 (f6->d5): 4 supporters, cap 3.
            var b = Duel("4k3/8/1np1pn2/3p4/8/4N3/8/4K3 w - - 0 1", "e3d5");
            Assert.AreEqual(4, b.SupportCount);
            Assert.AreEqual(3f, b.Support, Eps);
        }

        [Test]
        public void Board_KingAttackPower()
        {
            var b = Duel("4k3/8/8/8/8/8/4n3/4K3 w - - 0 1", "e1e2");
            Assert.AreEqual(4f, b.AttackerBase);
            Assert.AreEqual(5f / 9f, b.Chance, Eps);
        }

        [Test]
        public void Board_WoundsLowerAttackerPower()
        {
            var b = Duel("4k3/8/8/3p4/8/4N3/8/4K3 w - - 0 1 e3:1", "e3d5");
            Assert.AreEqual(2f, b.AttackerBase);
            Assert.AreEqual(3f / 5f, b.Chance, Eps);
        }

        const string PinnedSupporterFen = "4k3/8/4b3/3p4/8/2N5/8/K3R3 w - - 0 1";

        [Test]
        public void Board_PinnedSupporter_CountsWhenIgnoringPins()
        {
            var b = Duel(PinnedSupporterFen, "c3d5");
            Assert.AreEqual(1, b.SupportCount);
            Assert.AreEqual(4f / 7f, b.Chance, Eps);
        }

        [Test]
        public void Board_PinnedSupporter_ExcludedWhenPinsMatter()
        {
            var b = Duel(PinnedSupporterFen, "c3d5", new RuleSet { IgnorePinsForSupport = false, DefenderUnderdogK = 0f });
            Assert.AreEqual(0, b.SupportCount);
            Assert.AreEqual(4f / 6f, b.Chance, Eps);
        }

        [Test]
        public void EnPassant_UsesVictimSquare()
        {
            // Black e6 pawn defends d5: support counts for the pawn's square, not the landing square d6.
            var b = Duel("4k3/8/4p3/3pP3/8/8/8/4K3 w - d6 0 2", "e5d6");
            Assert.AreEqual(Squares.Parse("d5"), b.VictimSquare);
            Assert.AreEqual(1, b.SupportCount);
        }

        [Test]
        public void DefenderUnderdog_WeakerDefenderGetsHalfTheGap()
        {
            var r = new RuleSet(); // DefenderUnderdogK 0.5 by default, like UnderdogK
            var queenTakesPawn = DuelMath.FromValues(9, 1, 0, 0, r);
            Assert.AreEqual(4f, queenTakesPawn.DefenderUnderdog, Eps, "0.5 × (9 − 1)");
            Assert.AreEqual(0f, queenTakesPawn.Underdog);
            Assert.AreEqual(5f, queenTakesPawn.Defense, Eps);
            Assert.AreEqual(10f / 16f, queenTakesPawn.Chance, Eps);

            var knightTakesPawn = Duel("4k3/8/8/3p4/8/4N3/8/4K3 w - - 0 1", "e3d5", r);
            Assert.AreEqual(1f, knightTakesPawn.DefenderUnderdog, Eps, "0.5 × (3 − 1)");
            Assert.AreEqual(4f / 7f, knightTakesPawn.Chance, Eps);
        }

        [Test]
        public void DefenderUnderdog_MirrorsAttackerUnderdog_OnlyTheWeakerSideGetsIt()
        {
            var r = new RuleSet();
            var pawnTakesQueen = DuelMath.FromValues(1, 9, 0, 0, r);
            Assert.AreEqual(4f, pawnTakesQueen.Underdog, Eps);
            Assert.AreEqual(0f, pawnTakesQueen.DefenderUnderdog, "a stronger defender gets nothing");
            Assert.AreEqual(6f / 16f, pawnTakesQueen.Chance, Eps);

            var even = DuelMath.FromValues(5, 5, 0, 0, r);
            Assert.AreEqual(0f, even.Underdog);
            Assert.AreEqual(0f, even.DefenderUnderdog);
            Assert.AreEqual(0.5f, even.Chance, Eps);
        }

        [Test]
        public void DefenderUnderdog_StacksWithSupportAndPressure()
        {
            var b = Duel(SupportFen, "e3d5", new RuleSet());
            Assert.AreEqual(1f, b.DefenderUnderdog, Eps);
            Assert.AreEqual(3f, b.Defense, Eps, "pawn 1 + resilience 1 + support 1 − pressure 0");
        }

        [Test]
        public void DefenderUnderdog_ConfigurableAndSanitized()
        {
            var b = DuelMath.FromValues(9, 1, 0, 0, new RuleSet { DefenderUnderdogK = 0f });
            Assert.AreEqual(0f, b.DefenderUnderdog);
            Assert.AreEqual(1f, b.Defense, Eps);
            Assert.AreEqual(1f, new RuleSet { DefenderUnderdogK = 5f }.Sanitize().DefenderUnderdogK);
            Assert.AreEqual(0f, new RuleSet { DefenderUnderdogK = -5f }.Sanitize().DefenderUnderdogK);
        }

        [Test]
        public void BreakdownText_ShowsDefenderUnderdog()
        {
            var b = DuelMath.FromValues(9, 1, 0, 0, new RuleSet());
            b.AttackerType = PieceType.Queen;
            b.DefenderType = PieceType.Pawn;
            Assert.AreEqual("Queen 9 → 9  |  Pawn 1 + resilience 4 → 5  |  attack 62%", b.ToString()); // 62.5 rounds half to even
        }

        [Test]
        public void AutoSuccess_WhenCapturingTheChecker()
        {
            var b = Duel("k7/8/8/8/8/8/4r3/4K1N1 w - - 0 1", "g1e2");
            Assert.IsTrue(b.IsAutoSuccess);
            Assert.AreEqual(1f, b.Chance);

            var m = Duel("k7/8/8/8/8/8/4r3/4K1N1 w - - 0 1", "g1e2", new RuleSet { CheckEscapeRule = CheckEscapeRule.MustMoveAgain });
            Assert.IsFalse(m.IsAutoSuccess);
        }
    }
}
