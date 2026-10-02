using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace PawnStorm.Core.Tests
{
    /// <summary>Capture chances of any piece (<see cref="PieceThreats"/>) and end-of-game <see cref="DuelStats"/>.</summary>
    public class InspectTests
    {
        const string Fen2 = "4k3/8/8/3p4/5p2/4N3/8/4K3 w - - 0 1";

        static (List<Move> legal, List<Move> blocked, Position asMover) Threats(Match match, string sq)
        {
            var legal = new List<Move>();
            var blocked = new List<Move>();
            PieceThreats.Captures(match, Squares.Parse(sq), legal, blocked, out Position asMover);
            return (legal, blocked, asMover);
        }

        [Test]
        public void EnemyPiece_SeenAsIfItsSideMoved()
        {
            var match = new Match(new RuleSet(), Fen.Parse(Fen2));
            var (legal, _, asMover) = Threats(match, "f4");
            Assert.AreEqual(new[] { "f4e3" }, legal.Select(m => m.ToUci()).ToArray());
            Assert.AreEqual(Side.Black, asMover.SideToMove);
            Assert.AreNotSame(match.Position, asMover, "the live position is not touched");
            Assert.AreEqual(Side.White, match.Position.SideToMove);
            Assert.Greater(DuelMath.Compute(asMover, legal[0], match.Rules).Chance, 0f);
        }

        [Test]
        public void OwnPiece_UsesLiveLegalMoves()
        {
            var match = new Match(new RuleSet(), Fen.Parse(Fen2));
            var (legal, blocked, asMover) = Threats(match, "e3");
            Assert.AreEqual(new[] { "e3d5" }, legal.Select(m => m.ToUci()).ToArray());
            Assert.IsEmpty(blocked);
            Assert.AreSame(match.Position, asMover);
        }

        [Test]
        public void Moves_IncludeQuietMovesOfAPieceOffItsTurn()
        {
            var match = new Match(new RuleSet(), Fen.Parse(Fen2));
            var legal = new List<Move>();
            var blocked = new List<Move>();
            PieceThreats.Moves(match, Squares.Parse("f4"), legal, blocked, out Position asMover);
            CollectionAssert.AreEquivalent(new[] { "f4f3", "f4e3" }, legal.Select(m => m.ToUci()).ToArray());
            Assert.AreEqual(Side.Black, asMover.SideToMove);
            Assert.AreEqual(Side.White, match.Position.SideToMove, "the live position is not touched");
        }

        [Test]
        public void EmptySquare_NoCaptures()
        {
            var match = new Match(new RuleSet(), Fen.Parse(Fen2));
            var (legal, blocked, _) = Threats(match, "a1");
            Assert.IsEmpty(legal);
            Assert.IsEmpty(blocked);
        }

        [Test]
        public void DuelStats_CountsAttackAndDefence()
        {
            var g = new GameRecord(new RuleSet(), Fen.Parse("4k3/8/8/3p4/8/4N3/8/4K3 w - - 0 1"));
            g.Play(g.Match.LegalMoves.Single(m => m.ToUci() == "e3d5"), DuelVerdict.Fail, PieceType.Queen, 0.4f);
            SideDuelStats[] s = DuelStats.Compute(g.Turns);
            SideDuelStats w = s[(int)Side.White], b = s[(int)Side.Black];
            Assert.AreEqual(1, w.Attacks);
            Assert.AreEqual(0, w.AttacksWon);
            Assert.AreEqual(0, w.Wins);
            Assert.AreEqual(1, b.Defenses);
            Assert.AreEqual(1, b.DefensesHeld);
            Assert.AreEqual(1, b.Wins);
            Assert.AreEqual(0.4f, w.ExpectedWins, 1e-5f);
            Assert.AreEqual(0.6f, b.ExpectedWins, 1e-5f);
        }

        [Test]
        public void DuelStats_TieCountsForNeither()
        {
            var g = new GameRecord(new RuleSet(), Fen.Parse("4k3/8/8/3p4/8/4N3/8/4K3 w - - 0 1"));
            g.Play(g.Match.LegalMoves.Single(m => m.ToUci() == "e3d5"), DuelVerdict.Draw, PieceType.Queen, 0.4f, drawChance: 0.2f);
            SideDuelStats[] s = DuelStats.Compute(g.Turns);
            Assert.AreEqual(1, s[0].Ties);
            Assert.AreEqual(1, s[1].Ties);
            Assert.AreEqual(0, s[0].Wins + s[1].Wins);
            Assert.AreEqual(0.4f, s[0].ExpectedWins, 1e-5f);
            Assert.AreEqual(0.4f, s[1].ExpectedWins, 1e-5f);
        }
    }
}
