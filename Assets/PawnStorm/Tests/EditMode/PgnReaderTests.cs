using System;
using System.Linq;
using NUnit.Framework;

namespace PawnStorm.Core.Tests
{
    /// <summary>The local game history stores PGN: what <see cref="Pgn.Write"/> writes, <see cref="PgnReader"/> replays exactly.</summary>
    public class PgnReaderTests
    {
        static void Play(GameRecord g, string uci, DuelVerdict verdict = DuelVerdict.Success, PieceType defenderPromotion = PieceType.Queen,
                         DuelTrace trace = null)
        {
            Move m = g.Match.LegalMoves.Single(x => x.ToUci() == uci);
            g.Play(m, verdict, defenderPromotion, g.Match.NeedsDuel(m) ? 0.4321f : (float?)null, null, 0.1f, trace);
        }

        static readonly PgnInfo Info = new PgnInfo
        {
            Date = new DateTime(2026, 9, 29, 21, 5, 7), White = "Player", Black = "AI · level 2", TimeControl = TimeControl.Minutes(5, 3),
            Mode = SessionMode.VsAI, HumanSide = Side.White, AiLevel = 2,
            WhiteLeft = TimeSpan.FromSeconds(100), BlackLeft = TimeSpan.FromSeconds(90),
        };

        static string[] Fens(GameRecord g) => g.Turns.SelectMany(t => t.Attempts).Select(p => p.FenAfter).ToArray();

        [Test]
        public void RoundTrip_SameGame_WithFailuresTiesOddsAndDice()
        {
            var g = new GameRecord(new RuleSet());
            var dice = new DuelTrace { ResolverId = "instant", Rolls = new[] { 3, 5, 4 }, Sides = new[] { 6, 6 } };
            Play(g, "e2e4");
            Play(g, "d7d5");
            Play(g, "e4d5", DuelVerdict.Fail, trace: dice); // attacker dies, the defender takes e4; black to move
            Play(g, "a7a6");
            Play(g, "g1f3");
            Play(g, "e4f3", DuelVerdict.Draw);              // both die
            Play(g, "g2g3");
            g.Finish(GameStatus.Win(Side.Black, GameEndReason.Resignation));

            PgnGame back = PgnReader.Read(Pgn.Write(g, Info));

            CollectionAssert.AreEqual(Fens(g), Fens(back.Record));
            Assert.AreEqual(GameResult.BlackWins, back.Record.Match.Status.Result);
            Assert.AreEqual(GameEndReason.Resignation, back.Record.Match.Status.Reason);
            PlyRecord failed = back.Record.Turns[2].Attempts[0];
            Assert.AreEqual(DuelVerdict.Fail, failed.Turn.Verdict);
            Assert.AreEqual(0.4321f, failed.Chance, 1e-6f);
            Assert.AreEqual(0.1f, failed.DrawChance, 1e-6f);
            CollectionAssert.AreEqual(new[] { 3, 5, 4 }, failed.Trace.Rolls);
            CollectionAssert.AreEqual(new[] { 6, 6 }, failed.Trace.Sides);
            Assert.AreEqual("instant", failed.Trace.ResolverId);
            Assert.AreEqual(DuelVerdict.Draw, back.Record.Turns[5].Attempts[0].Turn.Verdict);
        }

        [Test]
        public void Header_WhoWhenAndHowTheClocksEnded()
        {
            var g = new GameRecord(new RuleSet());
            Play(g, "e2e4");
            Play(g, "d7d5");
            Play(g, "e4d5", DuelVerdict.Success);
            g.Finish(GameStatus.Win(Side.White, GameEndReason.Timeout));

            PgnGame h = PgnReader.ReadHeader(Pgn.Write(g, Info));
            Assert.IsNull(h.Record, "the header alone does not replay the moves");
            Assert.AreEqual("AI · level 2", h.Black);
            Assert.AreEqual(SessionMode.VsAI, h.Mode);
            Assert.AreEqual(Side.White, h.HumanSide);
            Assert.AreEqual(2, h.AiLevel);
            Assert.AreEqual(TimeControl.Minutes(5, 3), h.TimeControl);
            Assert.AreEqual(TimeSpan.FromSeconds(90), h.ClockLeft(Side.Black));
            Assert.AreEqual(new DateTime(2026, 9, 29, 21, 5, 7), h.PlayedAt);
            Assert.AreEqual(3, h.PlyCount);
            Assert.AreEqual(1, h.DuelCount);
            Assert.AreEqual(GameResult.WhiteWins, h.Result);
            Assert.AreEqual(GameEndReason.Timeout, h.Reason);
        }

        [Test]
        public void RoundTrip_KeepsRulesDefenderPromotionAndStartPosition()
        {
            // White Rxa2 fails: the black pawn takes a1 and promotes to the defender's choice.
            const string fen = "7k/8/8/8/8/1K6/p7/R7 w - - 0 1";
            var rules = new RuleSet { RiskyCapturePolicy = RiskyCapturePolicy.Allow, UnderdogK = 0.75f, FailedAttackOutcome = FailedAttackOutcome.WinnerTakesSquare };
            var g = new GameRecord(rules, Fen.Parse(fen));
            Play(g, "a1a2", DuelVerdict.Fail, PieceType.Knight);

            PgnGame back = PgnReader.Read(Pgn.Write(g));
            CollectionAssert.AreEqual(Fens(g), Fens(back.Record));
            Assert.AreEqual(fen, Fen.Write(back.Record.StartPosition));
            Assert.AreEqual(PieceType.Knight, back.Record.Match.Position[Squares.Parse("a1")].Type);
            Assert.AreEqual(RiskyCapturePolicy.Allow, back.Record.Rules.RiskyCapturePolicy);
            Assert.AreEqual(0.75f, back.Record.Rules.UnderdogK);
        }

        [Test]
        public void StandardPgn_FromElsewhere_ReadsAsClassicChess()
        {
            const string pgn = "[Event \"Casual\"]\n[Result \"1-0\"]\n\n1.e4 e5 2. Bc4 Nc6 3. Qh5 Nf6?? {blunder} 4. Qxf7# 1-0\n";
            PgnGame back = PgnReader.Read(pgn);
            Assert.IsFalse(back.Record.Rules.DuelsEnabled);
            Assert.AreEqual(7, back.Record.Turns.Count);
            Assert.AreEqual(GameEndReason.Checkmate, back.Record.Match.Status.Reason);
            Assert.AreEqual(GameResult.WhiteWins, back.Record.Match.Status.Result);
        }

        [Test]
        public void ClassicGame_IsWrittenAsStandardPgn_AndReadsBackAsClassic()
        {
            var g = new GameRecord(new RuleSet { DuelsEnabled = false });
            Play(g, "e2e4");
            Play(g, "d7d5");
            Play(g, "e4d5");

            string pgn = Pgn.Write(g);
            StringAssert.DoesNotContain("[Variant", pgn);
            StringAssert.DoesNotContain("PS_DuelsEnabled", pgn);
            StringAssert.Contains("[Event \"Classic chess\"]", pgn);
            PgnGame back = PgnReader.Read(pgn);
            Assert.IsTrue(back.IsClassic);
            Assert.IsFalse(back.Record.Rules.DuelsEnabled);
            CollectionAssert.AreEqual(Fens(g), Fens(back.Record));
        }

        [Test]
        public void ExactOddsAndReplayedFlag_SurviveTheRoundTrip()
        {
            var g = new GameRecord(new RuleSet());
            Play(g, "e2e4");
            Play(g, "d7d5");
            Move m = g.Match.LegalMoves.Single(x => x.ToUci() == "e4d5");
            g.Play(m, DuelVerdict.Success, PieceType.Queen, 2f / 3f, null, 1f / 7f, new DuelTrace { Replayed = true });

            PlyRecord back = PgnReader.Read(Pgn.Write(g)).Record.Turns[2].Attempts[0];
            Assert.AreEqual(2f / 3f, back.Chance, "exactly the float that was written");
            Assert.AreEqual(1f / 7f, back.DrawChance);
            Assert.IsTrue(back.Trace.Replayed);
        }

        [Test]
        public void Reader_SeveralTagsPerLine_SeveralComments_BracketsInsideVariationComments()
        {
            // White's exd5 has an annotation before its duel comment; the variation's comment holds a stray ")".
            const string pgn =
                "[Event \"x\"] [Variant \"Chanchess\"]\n[Result \"*\"]\n\n" +
                "1. e4 (1. d4 {consider ) here} d5) d5 2. exd5 {good try} {duel: 30% fail, winner-takes e4 [%odds 0.3,0]} *\n";
            GameRecord g = PgnReader.Read(pgn).Record;
            Assert.IsTrue(g.Rules.DuelsEnabled, "the Variant tag on a shared line was read");
            Assert.AreEqual(3, g.Turns.Count);
            Assert.AreEqual(DuelVerdict.Fail, g.Turns[2].Attempts[0].Turn.Verdict, "the second comment of the move was used");
            Assert.AreEqual(PieceType.Pawn, g.Match.Position[Squares.Parse("e4")].Type);
            Assert.AreEqual(Side.Black, g.Match.Position[Squares.Parse("e4")].Side);
        }

        [Test]
        public void Reader_BrokenTagLine_Throws()
        {
            Assert.Throws<FormatException>(() => PgnReader.Read("[Event \"x\"] junk\n\n1. e4 *\n"));
        }

        [Test]
        public void DamagedMove_Throws()
        {
            var g = new GameRecord(new RuleSet());
            Play(g, "e2e4");
            string pgn = Pgn.Write(g).Replace("1. e4", "1. e5");
            Assert.Throws<FormatException>(() => PgnReader.Read(pgn));
        }
    }
}
