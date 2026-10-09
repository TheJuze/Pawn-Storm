using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace PawnStorm.Core
{
    /// <summary>How a game was played (the local game history shows it; PGN tag PS_Mode).</summary>
    public enum SessionMode { HotSeat = 0, VsAI = 1, Online = 2 }

    public sealed class PgnInfo
    {
        /// <summary>Null = by the rules: <see cref="Pgn.VariantName"/>, or <see cref="Pgn.ClassicEvent"/> without duels.</summary>
        public string Event;
        public string Site = "-";
        /// <summary>Local date and time; written as the Date and Time tags.</summary>
        public DateTime Date = DateTime.Now;
        public string Round = "-";
        public string White = "White";
        public string Black = "Black";
        public TimeControl? TimeControl;
        public SessionMode? Mode;
        /// <summary>The human's side against the AI.</summary>
        public Side? HumanSide;
        public int AiLevel;
        /// <summary>Clocks when the game ended.</summary>
        public TimeSpan? WhiteLeft, BlackLeft;
    }

    /// <summary>
    /// PGN in the Chanchess variant format (PLAN R5): standard tags, every rule setting as a "PS_*" tag, each capture
    /// attempt as its own SAN token with a duel comment — readable text plus [%odds], [%dice], [%game] and, after a
    /// failed attack, [%fen] — so <see cref="PgnReader"/> rebuilds the exact game. Ordinary PGN readers will not replay
    /// failed attacks correctly.
    /// </summary>
    public static class Pgn
    {
        /// <summary>The game's name in the Event (default) and Variant tags.</summary>
        public const string VariantName = "Chanchess";
        /// <summary>The Event of a classic chess game (no duels).</summary>
        public const string ClassicEvent = "Classic chess";

        public static string Write(GameRecord game, PgnInfo info = null)
        {
            info ??= new PgnInfo();
            var sb = new StringBuilder();
            GameStatus status = game.Match.Status;
            string result = ResultToken(status);

            Tag(sb, "Event", info.Event ?? (game.Rules.DuelsEnabled ? VariantName : ClassicEvent));
            Tag(sb, "Site", info.Site);
            Tag(sb, "Date", info.Date.ToString("yyyy.MM.dd", CultureInfo.InvariantCulture));
            Tag(sb, "Round", info.Round);
            Tag(sb, "White", info.White);
            Tag(sb, "Black", info.Black);
            Tag(sb, "Result", result);
            // Classic chess is written as a standard PGN: no Variant tag and no rule tags, so any chess program reads it.
            bool duels = game.Rules.DuelsEnabled;
            if (duels) Tag(sb, "Variant", VariantName);
            string startFen = Fen.Write(game.StartPosition);
            if (startFen != Fen.StartPosition)
            {
                Tag(sb, "SetUp", "1");
                Tag(sb, "FEN", startFen);
            }
            Tag(sb, "Time", info.Date.ToString("HH:mm:ss", CultureInfo.InvariantCulture));
            if (info.TimeControl.HasValue) Tag(sb, "TimeControl", info.TimeControl.Value.PgnValue);
            if (status.IsOver)
            {
                Tag(sb, "Termination", Termination(status.Reason));
                Tag(sb, "PS_EndReason", status.Reason.ToString());
            }
            Tag(sb, "PlyCount", game.Turns.Count.ToString(CultureInfo.InvariantCulture));
            int duelCount = 0;
            foreach (TurnRecord turn in game.Turns) foreach (PlyRecord p in turn.Attempts) if (p.Turn.HadDuel) duelCount++;
            if (duels) Tag(sb, "PS_Duels", duelCount.ToString(CultureInfo.InvariantCulture));
            if (info.Mode.HasValue) Tag(sb, "PS_Mode", info.Mode.Value.ToString());
            if (info.HumanSide.HasValue) Tag(sb, "PS_HumanSide", info.HumanSide.Value.ToString());
            if (info.Mode == SessionMode.VsAI) Tag(sb, "PS_AiLevel", info.AiLevel.ToString(CultureInfo.InvariantCulture));
            if (info.WhiteLeft.HasValue) Tag(sb, "PS_WhiteClockMs", ((long)info.WhiteLeft.Value.TotalMilliseconds).ToString(CultureInfo.InvariantCulture));
            if (info.BlackLeft.HasValue) Tag(sb, "PS_BlackClockMs", ((long)info.BlackLeft.Value.TotalMilliseconds).ToString(CultureInfo.InvariantCulture));
            if (duels)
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

        /// <summary>
        /// "duel: 43% fail, winner-takes f3 [%odds 0.43,0.1] [%dice 3,5,4 6,6] [%game instant] [%fen ...]" or null if
        /// there was no duel. The text is for people; the [%...] commands let <see cref="PgnReader"/> replay the duel.
        /// </summary>
        public static string DuelComment(PlyRecord ply)
        {
            TurnResult t = ply.Turn;
            if (!t.HadDuel) return null;
            int pct = (int)Math.Round(ply.Chance * 100f);
            string data = DuelData(ply);
            if (t.Verdict == DuelVerdict.Success) return $"duel: {pct}% success{data}";
            if (t.Verdict == DuelVerdict.Draw) return $"duel: {pct}% tie, both-die{data}";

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
            return $"duel: {pct}% fail, {outcome}{retry}{data} [%fen {ply.FenAfter}]";
        }

        /// <summary>" [%odds a,d] [%dice r1,r2,r3 s1,s2] [%game id]": exact odds, the dice as they fell, the mini-game.</summary>
        static string DuelData(PlyRecord ply)
        {
            var sb = new StringBuilder();
            sb.Append(" [%odds ").Append(Num(ply.Chance)).Append(',').Append(Num(ply.DrawChance)).Append(']');
            DuelTrace tr = ply.Trace;
            if (tr?.Rolls != null && tr.Sides != null)
                sb.Append(" [%dice ").Append(string.Join(",", tr.Rolls)).Append(' ').Append(string.Join(",", tr.Sides)).Append(']');
            if (!string.IsNullOrEmpty(tr?.ResolverId)) sb.Append(" [%game ").Append(tr.ResolverId).Append(']');
            if (tr != null && tr.Replayed) sb.Append(" [%replayed 1]");
            return sb.ToString();
        }

        /// <summary>Round-trip formatting: the reader gets back exactly the float that was written.</summary>
        static string Num(float v) => v.ToString("R", CultureInfo.InvariantCulture);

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
            GameEndReason.OpponentLeft => "abandoned",
            GameEndReason.FailedCaptureCheck => "rules infraction",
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
