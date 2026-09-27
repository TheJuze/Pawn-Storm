using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace PawnStorm.Core
{
    public sealed class PgnInfo
    {
        public string Event = "Pawn Storm";
        public string Site = "-";
        public DateTime Date = DateTime.Now;
        public string Round = "-";
        public string White = "White";
        public string Black = "Black";
        public TimeControl? TimeControl;
    }

    /// <summary>
    /// PGN export in the Pawn Storm variant format (PLAN R5): standard tags, every rule setting as a "PS_*" tag,
    /// each capture attempt as its own SAN token with a duel comment, and a [%fen] after every failed attack
    /// so the game can be reconstructed. Ordinary PGN readers will not replay failed attacks correctly.
    /// </summary>
    public static class Pgn
    {
        public static string Write(GameRecord game, PgnInfo info = null)
        {
            info ??= new PgnInfo();
            var sb = new StringBuilder();
            GameStatus status = game.Match.Status;
            string result = ResultToken(status);

            Tag(sb, "Event", info.Event);
            Tag(sb, "Site", info.Site);
            Tag(sb, "Date", info.Date.ToString("yyyy.MM.dd", CultureInfo.InvariantCulture));
            Tag(sb, "Round", info.Round);
            Tag(sb, "White", info.White);
            Tag(sb, "Black", info.Black);
            Tag(sb, "Result", result);
            Tag(sb, "Variant", "Pawn Storm");
            string startFen = Fen.Write(game.StartPosition);
            if (startFen != Fen.StartPosition)
            {
                Tag(sb, "SetUp", "1");
                Tag(sb, "FEN", startFen);
            }
            if (info.TimeControl.HasValue) Tag(sb, "TimeControl", info.TimeControl.Value.PgnValue);
            if (status.IsOver)
            {
                Tag(sb, "Termination", Termination(status.Reason));
                Tag(sb, "PS_EndReason", status.Reason.ToString());
            }
            foreach (FieldInfo f in typeof(RuleSet).GetFields(BindingFlags.Public | BindingFlags.Instance))
                Tag(sb, "PS_" + f.Name, Convert.ToString(f.GetValue(game.Rules), CultureInfo.InvariantCulture));

            sb.Append('\n');
            sb.Append(Wrap(MoveTokens(game, result), 80));
            sb.Append('\n');
            return sb.ToString();
        }

        static List<string> MoveTokens(GameRecord game, string result)
        {
            var tokens = new List<string>();
            bool needNumber = true;
            foreach (TurnRecord turn in game.Turns)
                foreach (PlyRecord ply in turn.Attempts)
                {
                    int n = turn.MoveNumber;
                    if (turn.Side == Side.White) tokens.Add(n + ".");
                    else if (needNumber) tokens.Add(n + "...");
                    tokens.Add(ply.San);
                    needNumber = false;

                    string comment = DuelComment(ply);
                    if (comment != null)
                    {
                        tokens.Add("{" + comment + "}");
                        needNumber = true;
                    }
                }
            tokens.Add(result);
            return tokens;
        }

        /// <summary>"duel: 43% fail, winner-takes f3 [%fen ...]" or null if there was no duel.</summary>
        public static string DuelComment(PlyRecord ply)
        {
            TurnResult t = ply.Turn;
            if (!t.HadDuel) return null;
            int pct = (int)Math.Round(ply.Chance * 100f);
            if (t.Verdict == DuelVerdict.Success) return $"duel: {pct}% success";
            if (t.Verdict == DuelVerdict.Draw) return $"duel: {pct}% tie, both-die";

            string outcome = t.Failure.Result switch
            {
                FailResult.DefenderTookSquare => "winner-takes " + Squares.Name(t.Failure.DefenderTo)
                    + (t.Failure.DefenderPromotion != PieceType.None ? "=" + San.PieceLetter(t.Failure.DefenderPromotion) : ""),
                FailResult.DefenderPinnedStayed => "attacker-dies, defender-pinned",
                FailResult.Bounced => "bounce",
                FailResult.KingBounced => "king-bounce",
                FailResult.AttackerDied => "attacker-dies",
                FailResult.AttackerWounded => t.Failure.WoundApplied ? "wounded" : "wounded (no effect)",
                _ => "fail"
            };
            string retry = t.TurnPassed ? "" : ", retry";
            return $"duel: {pct}% fail, {outcome}{retry} [%fen {ply.FenAfter}]";
        }

        /// <summary>An aborted game has no score, so it exports as "*".</summary>
        public static string ResultToken(GameStatus s) => s.Reason == GameEndReason.Aborted ? "*" : s.Result switch
        {
            GameResult.WhiteWins => "1-0",
            GameResult.BlackWins => "0-1",
            GameResult.Draw => "1/2-1/2",
            _ => "*"
        };

        static string Termination(GameEndReason r) => r switch
        {
            GameEndReason.Timeout => "time forfeit",
            GameEndReason.TimeoutVsLoneKing => "time forfeit",
            GameEndReason.Aborted => "abandoned",
            _ => "normal"
        };

        static void Tag(StringBuilder sb, string name, string value) =>
            sb.Append('[').Append(name).Append(" \"").Append((value ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"")).Append("\"]\n");

        /// <summary>Joins tokens into lines of about <paramref name="width"/> chars, never splitting a token (a [%fen] stays intact).</summary>
        static string Wrap(List<string> tokens, int width)
        {
            var sb = new StringBuilder();
            int line = 0;
            foreach (string word in tokens)
            {
                if (line > 0 && line + 1 + word.Length > width)
                {
                    sb.Append('\n');
                    line = 0;
                }
                else if (line > 0)
                {
                    sb.Append(' ');
                    line++;
                }
                sb.Append(word);
                line += word.Length;
            }
            return sb.ToString();
        }
    }
}
