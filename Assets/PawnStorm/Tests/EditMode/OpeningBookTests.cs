using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace PawnStorm.Core.Tests
{
    public class OpeningBookTests
    {
        static Position Play(params string[] uci)
        {
            Position pos = Position.Start();
            var r = new RuleSet();
            foreach (string u in uci) pos.MakeMove(LegalMoves.Generate(pos, r).Single(m => m.ToUci() == u));
            return pos;
        }

        [Test]
        public void DefaultBook_AllLinesAreLegal_AndStaysSmall()
        {
            OpeningBook book = OpeningBook.Default; // Parse throws on an illegal move
            Assert.Greater(book.PositionCount, 100);
            Assert.Less(book.PositionCount, 2000);
        }

        [Test]
        public void TryPick_FindsTranspositions()
        {
            // 1.c4 d5 2.d4 reaches the Queen's Gambit, a position the book lists after 1.d4 d5 2.c4.
            var r = new RuleSet();
            Position pos = Play("c2c4", "d7d5", "d2d4");
            Assert.IsTrue(OpeningBook.Default.TryPick(pos, LegalMoves.Generate(pos, r), r, new SeededRandom(1), out _));
        }

        [Test]
        public void TryPick_PlaysOnlyLegalBookMoves_AndVaries()
        {
            var r = new RuleSet();
            Position start = Position.Start();
            List<Move> legal = LegalMoves.Generate(start, r);
            var random = new SeededRandom(3);
            var seen = new HashSet<string>();
            for (int i = 0; i < 60; i++)
            {
                Assert.IsTrue(OpeningBook.Default.TryPick(start, legal, r, random, out Move m));
                Assert.Contains(m, legal);
                seen.Add(m.ToUci());
            }
            CollectionAssert.IsSubsetOf(seen, new[] { "e2e4", "d2d4", "c2c4", "g1f3" });
            Assert.Greater(seen.Count, 2);
            Assert.IsFalse(OpeningBook.Default.TryPick(Play("a2a3"), LegalMoves.Generate(Play("a2a3"), r), r, random, out _));
        }

        [Test]
        public void TryPick_SkipsCapturesThatNeedADuel()
        {
            // Scandinavian: the only book move after 1.e4 d5 is exd5, a duel capture.
            var r = new RuleSet();
            Position pos = Play("e2e4", "d7d5");
            Assert.IsFalse(OpeningBook.Default.TryPick(pos, LegalMoves.Generate(pos, r), r, new SeededRandom(1), out _));
            var classic = new RuleSet { DuelsEnabled = false };
            Assert.IsTrue(OpeningBook.Default.TryPick(pos, LegalMoves.Generate(pos, classic), classic, new SeededRandom(1), out Move m));
            Assert.AreEqual("e4d5", m.ToUci());
        }

        [Test]
        public void Ai_Variety_PicksDifferentNearBestMoves()
        {
            var r = new RuleSet();
            Position pos = Position.Start();
            List<Move> legal = LegalMoves.Generate(pos, r);
            var plain = new HashSet<string>();
            var varied = new HashSet<string>();
            var strict = new AiPlayer(r, 1, new SeededRandom(7));
            var loose = new AiPlayer(r, 1, new SeededRandom(7), variety: 0.3f);
            for (int i = 0; i < 20; i++)
            {
                plain.Add(strict.ChooseMove(pos, legal).ToUci());
                varied.Add(loose.ChooseMove(pos, legal).ToUci());
            }
            Assert.Greater(varied.Count, plain.Count);
        }

        [Test]
        public void Ai_Variety_NeverThrowsAwayMaterial()
        {
            // A free queen: no margin makes the AI skip taking it.
            var r = new RuleSet { DuelsEnabled = false };
            Position pos = Fen.Parse("4k3/8/8/3q4/8/8/8/3QK3 w - - 0 1");
            var ai = new AiPlayer(r, 1, new SeededRandom(1), variety: 0.6f);
            for (int i = 0; i < 20; i++)
                Assert.AreEqual("d1d5", ai.ChooseMove(pos, LegalMoves.Generate(pos, r)).ToUci());
        }
    }
}
