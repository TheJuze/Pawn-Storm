using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace PawnStorm.Core.Tests
{
    public class BoardTests
    {
        static List<Move> Legal(Position pos)
        {
            var list = new List<Move>();
            MoveGenerator.GenerateLegalClassic(pos, list);
            return list;
        }

        static Move Find(Position pos, string uci) => Legal(pos).Single(m => m.ToUci() == uci);

        [TestCase(Fen.StartPosition)]
        [TestCase("r3k2r/p1ppqpb1/bn2pnp1/3PN3/1p2P3/2N2Q1p/PPPBBPPP/R3K2R w KQkq - 0 1")]
        [TestCase("4k3/8/8/3pP3/8/8/8/4K3 w - d6 0 2")]
        [TestCase("4k3/8/8/3q4/4N3/8/8/4K3 b - - 3 40 e4:1,d5:2")]
        public void Fen_RoundTrips(string fen)
        {
            Assert.AreEqual(fen, Fen.Write(Fen.Parse(fen)));
        }

        [Test]
        public void Pawn_OnOwnFirstRank_MovesOneSquareOnly()
        {
            var white = Fen.Parse("4k3/8/8/8/8/8/8/3PK3 w - - 0 1");
            CollectionAssert.AreEquivalent(new[] { "d1d2" }, Legal(white).Where(m => m.From == Squares.D1).Select(m => m.ToUci()));

            var black = Fen.Parse("3pk3/8/8/8/8/8/8/4K3 b - - 0 1");
            CollectionAssert.AreEquivalent(new[] { "d8d7" }, Legal(black).Where(m => m.From == Squares.D8).Select(m => m.ToUci()));
        }

        [Test]
        public void Pawn_OnOwnFirstRank_CapturesDiagonally()
        {
            var pos = Fen.Parse("4k3/8/8/8/8/8/2n5/3PK3 w - - 0 1");
            Assert.That(Legal(pos).Any(m => m.ToUci() == "d1c2" && m.IsCapture));
        }

        [Test]
        public void EpSquare_SetOnlyWhenCapturable()
        {
            var pos = Position.Start();
            pos.MakeMove(Find(pos, "e2e4"));
            Assert.AreEqual(Squares.None, pos.EpSquare, "no black pawn next to e4");

            var pos2 = Fen.Parse("4k3/8/8/8/3p4/8/4P3/4K3 w - - 0 1");
            pos2.MakeMove(Find(pos2, "e2e4"));
            Assert.AreEqual(Squares.Parse("e3"), pos2.EpSquare);
            Assert.That(Legal(pos2).Any(m => m.ToUci() == "d4e3" && m.IsEnPassant));
        }

        [Test]
        public void EpSquare_NotSetWhenCaptureIsIllegal_PinnedPawn()
        {
            // Black d4 pawn is pinned to d8 by Rd1: exd3 e.p. would expose the king.
            var pos = Fen.Parse("3k2n1/8/8/8/3p4/8/4P3/K2R2N1 w - - 0 1");
            pos.MakeMove(Find(pos, "e2e4"));
            Assert.AreEqual(Squares.None, pos.EpSquare);
            Assert.AreEqual(Fen.Parse("3k2n1/8/8/8/3pP3/8/8/K2R2N1 b - - 0 1").Hash, pos.Hash);
        }

        [Test]
        public void Fen_DropsUncapturableEpSquare()
        {
            Assert.AreEqual(Squares.None, Fen.Parse("4k3/8/8/4P3/8/8/8/4K3 w - d6 0 2").EpSquare);
            Assert.AreEqual(Squares.None, Fen.Parse("4k3/8/8/8/3pP3/8/8/4K3 w - d5 0 1").EpSquare, "wrong rank");
        }

        [TestCase("d5:256")]
        [TestCase("d5:-1")]
        public void Fen_RejectsOutOfRangeWounds(string wounds)
        {
            Assert.Throws<System.FormatException>(() => Fen.Parse("4k3/8/8/3q4/8/8/8/4K3 w - - 0 1 " + wounds));
        }

        [Test]
        public void Hash_DistinguishesLargeWoundCounts()
        {
            var a = Fen.Parse("4k3/8/8/3q4/8/8/8/4K3 w - - 0 1 d5:15");
            var b = Fen.Parse("4k3/8/8/3q4/8/8/8/4K3 w - - 0 1 d5:16");
            Assert.AreNotEqual(a.Hash, b.Hash);
        }

        [Test]
        public void EnPassant_RemovesVictimPawn()
        {
            var pos = Fen.Parse("4k3/8/8/3pP3/8/8/8/4K3 w - d6 0 2");
            Move ep = Find(pos, "e5d6");
            Assert.AreEqual(Squares.Parse("d5"), ep.VictimSquare);
            pos.MakeMove(ep);
            Assert.IsTrue(pos[Squares.Parse("d5")].IsNone);
            Assert.IsTrue(pos[Squares.Parse("d6")].Is(Side.White, PieceType.Pawn));
        }

        [Test]
        public void CapturingRook_OnCorner_RemovesThatCastlingRight()
        {
            var pos = Fen.Parse("r3k2r/8/8/8/8/8/8/R3K2B w KQkq - 0 1");
            pos.MakeMove(new Move(Squares.H1, Squares.A8, MoveFlags.Capture));
            Assert.AreEqual(CastlingRights.WhiteQueen | CastlingRights.BlackKing, pos.Castling);
        }

        [Test]
        public void Castling_BothSides()
        {
            var pos = Fen.Parse("r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1");
            var moves = Legal(pos).Select(m => m.ToUci()).ToList();
            CollectionAssert.Contains(moves, "e1g1");
            CollectionAssert.Contains(moves, "e1c1");

            pos.MakeMove(Find(pos, "e1g1"));
            Assert.IsTrue(pos[Squares.F1].Is(Side.White, PieceType.Rook));
            Assert.IsTrue(pos[Squares.G1].Is(Side.White, PieceType.King));
            Assert.AreEqual(CastlingRights.BlackKing | CastlingRights.BlackQueen, pos.Castling);
        }

        [Test]
        public void Castling_NotThroughAttackedSquare()
        {
            var pos = Fen.Parse("4k3/8/8/8/8/8/5r2/R3K2R w KQ - 0 1");
            var moves = Legal(pos).Select(m => m.ToUci()).ToList();
            CollectionAssert.DoesNotContain(moves, "e1g1");
            CollectionAssert.Contains(moves, "e1c1");
        }

        [Test]
        public void KingIsNeverCaptured()
        {
            // Illegal-in-classic position (black king attacked, white to move) that can arise under RiskyCapturePolicy.Allow.
            var pos = Fen.Parse("4k3/8/8/8/8/8/8/R3K3 w - - 0 1");
            pos.Set(Squares.Parse("a8"), new Piece(PieceType.Rook, Side.White));
            Assert.IsFalse(Legal(pos).Any(m => m.To == Squares.E8));
        }

        [Test]
        public void Hash_TranspositionsMatch_WoundsAndSideDiffer()
        {
            var a = Position.Start();
            a.MakeMove(Find(a, "g1f3")); a.MakeMove(Find(a, "g8f6")); a.MakeMove(Find(a, "b1c3")); a.MakeMove(Find(a, "b8c6"));
            var b = Position.Start();
            b.MakeMove(Find(b, "b1c3")); b.MakeMove(Find(b, "b8c6")); b.MakeMove(Find(b, "g1f3")); b.MakeMove(Find(b, "g8f6"));
            Assert.AreEqual(a.Hash, b.Hash);

            var wounded = a.Clone();
            wounded.Set(Squares.Parse("f3"), wounded[Squares.Parse("f3")].WithWounds(1));
            Assert.AreNotEqual(a.Hash, wounded.Hash);

            var otherSide = a.Clone();
            otherSide.PassTurn();
            Assert.AreNotEqual(a.Hash, otherSide.Hash);
        }

        [Test]
        public void SeededRandom_IsDeterministic_AndInRange()
        {
            var r1 = new SeededRandom(42);
            var r2 = new SeededRandom(42);
            for (int i = 0; i < 1000; i++)
            {
                int x = r1.NextInt(7);
                Assert.AreEqual(x, r2.NextInt(7));
                Assert.That(x, Is.InRange(0, 6));
                double d = r1.NextDouble();
                Assert.AreEqual(d, r2.NextDouble());
                Assert.That(d, Is.GreaterThanOrEqualTo(0).And.LessThan(1));
            }
        }
    }
}
