using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using RxMatch = System.Text.RegularExpressions.Match; // PawnStorm.Core.Match (the rules engine) takes the plain name

namespace PawnStorm.Core
{
    /// <summary>A game read from PGN: its tags and, unless only the header was read, the rebuilt game.</summary>
    public sealed class PgnGame
    {
        public readonly Dictionary<string, string> Tags;
        /// <summary>The game replayed move by move; null for <see cref="PgnReader.ReadHeader"/>.</summary>
        public GameRecord Record;

        public PgnGame(Dictionary<string, string> tags) => Tags = tags;

        public string Tag(string name) => Tags.TryGetValue(name, out string v) ? v : null;

        public string White => Tag("White") ?? "White";
        public string Black => Tag("Black") ?? "Black";

        public GameResult Result => Tag("Result") switch
        {
            "1-0" => GameResult.WhiteWins,
            "0-1" => GameResult.BlackWins,
            "1/2-1/2" => GameResult.Draw,
            _ => GameResult.Ongoing
        };

        public GameEndReason Reason => Enum.TryParse(Tag("PS_EndReason"), out GameEndReason r) ? r : GameEndReason.None;

        /// <summary>How the game ended (from Result and PS_EndReason); Ongoing if the PGN has no result.</summary>
        public GameStatus Status => Result switch
        {
            GameResult.WhiteWins => GameStatus.Win(Side.White, Reason),
            GameResult.BlackWins => GameStatus.Win(Side.Black, Reason),
            GameResult.Draw => GameStatus.Draw(Reason),
            _ => Reason == GameEndReason.Aborted ? GameStatus.Draw(GameEndReason.Aborted) : GameStatus.Ongoing(false)
        };

        public SessionMode Mode => Enum.TryParse(Tag("PS_Mode"), out SessionMode m) ? m : SessionMode.HotSeat;
        public Side HumanSide => Enum.TryParse(Tag("PS_HumanSide"), out Side s) ? s : Side.White;
        public int AiLevel => Int("PS_AiLevel");
        public int PlyCount => Int("PlyCount");
        public int DuelCount => Int("PS_Duels");
        /// <summary>Classic chess (no duels): any PGN without the Chanchess Variant tag.</summary>
        public bool IsClassic => Tag("Variant") != Pgn.VariantName;

        /// <summary>From the TimeControl tag ("300+2"); "-" or missing = no clock.</summary>
        public TimeControl TimeControl
        {
            get
            {
                string tc = Tag("TimeControl");
                if (string.IsNullOrEmpty(tc) || tc == "-") return TimeControl.Unlimited;
                string[] parts = tc.Split('+');
                int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int initial);
                int inc = 0;
                if (parts.Length > 1) int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out inc);
                return new TimeControl(initial, inc);
            }
        }

        /// <summary>Clock of <paramref name="side"/> when the game ended; the full time if it was not recorded.</summary>
        public TimeSpan ClockLeft(Side side)
        {
            string ms = Tag(side == Side.White ? "PS_WhiteClockMs" : "PS_BlackClockMs");
            return long.TryParse(ms, NumberStyles.Integer, CultureInfo.InvariantCulture, out long v)
                ? TimeSpan.FromMilliseconds(v)
                : TimeSpan.FromSeconds(Math.Max(0, TimeControl.InitialSeconds));
        }

        /// <summary>From the Date ("2026.09.29") and Time ("21:05:00") tags; null if the date is missing or partial.</summary>
        public DateTime? PlayedAt =>
            DateTime.TryParseExact((Tag("Date") ?? "") + " " + (Tag("Time") ?? "00:00:00"), "yyyy.MM.dd HH:mm:ss",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d) ? d : (DateTime?)null;

        int Int(string tag) => int.TryParse(Tag(tag), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
    }

    /// <summary>
    /// Reads PGN written by <see cref="Pgn.Write"/> back into the exact game: rules from the PS_* tags, each capture
    /// attempt with the duel outcome, odds and dice from its comment. A standard PGN (no Chanchess Variant tag) is read
    /// as classic chess, every capture succeeding. Throws <see cref="FormatException"/> on a move that does not fit.
    /// </summary>
    public static class PgnReader
    {
        static readonly Regex TagPair = new Regex(@"\[(\w+)\s+""((?:[^""\\]|\\.)*)""\]");
        static readonly Regex Command = new Regex(@"\[%(\w+)\s+([^\]]*)\]");
        static readonly Regex DefenderPromotion = new Regex(@"winner-takes [a-h][1-8]=([NBRQ])");
        static readonly Regex MoveNumber = new Regex(@"^\d+\.+");

        /// <summary>Only the tags (fast: the history list needs nothing else).</summary>
        public static PgnGame ReadHeader(string text) => new PgnGame(ReadTags(text, out _));

        public static PgnGame Read(string text)
        {
            var game = new PgnGame(ReadTags(text, out int movesStart));
            RuleSet rules = RulesFrom(game);
            string fen = game.Tag("FEN");
            var record = new GameRecord(rules, string.IsNullOrEmpty(fen) ? null : Fen.Parse(fen));

            foreach (var (san, comment) in MoveText(text.Substring(movesStart)))
            {
                if (record.Match.Status.IsOver) throw new FormatException($"Move {san} after the end of the game");
                Move m = FindMove(record.Match, san);
                if (record.Match.NeedsDuel(m)) PlayDuel(record, m, comment);
                else record.Play(m);
            }

            GameStatus end = game.Status;
            if (!record.Match.Status.IsOver && end.IsOver) record.Finish(end);
            game.Record = record;
            return game;
        }

        static Dictionary<string, string> ReadTags(string text, out int movesStart)
        {
            var tags = new Dictionary<string, string>();
            int pos = 0;
            while (pos < text.Length)
            {
                int end = text.IndexOf('\n', pos);
                if (end < 0) end = text.Length;
                string line = text.Substring(pos, end - pos).Trim();
                if (line.Length > 0 && line[0] != '[') break;
                // A line may hold several tags; anything else on a tag line is a broken header.
                int covered = 0;
                foreach (RxMatch m in TagPair.Matches(line))
                {
                    if (line.Substring(covered, m.Index - covered).Trim().Length > 0) throw new FormatException($"Bad tag line '{line}'");
                    tags[m.Groups[1].Value] = m.Groups[2].Value.Replace("\\\"", "\"").Replace("\\\\", "\\"); // Pgn.Tag's escapes
                    covered = m.Index + m.Length;
                }
                if (line.Substring(covered).Trim().Length > 0) throw new FormatException($"Bad tag line '{line}'");
                pos = end + 1;
            }
            movesStart = Math.Min(pos, text.Length);
            return tags;
        }

        /// <summary>Rules from the PS_* tags; a PGN from elsewhere is classic chess (no duels).</summary>
        static RuleSet RulesFrom(PgnGame game)
        {
            var r = new RuleSet();
            if (game.Tag("Variant") != Pgn.VariantName)
            {
                r.DuelsEnabled = false;
                return r;
            }
            foreach (FieldInfo f in typeof(RuleSet).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                string v = game.Tag("PS_" + f.Name);
                if (v == null) continue; // a rule added after this game was saved keeps its default
                try
                {
                    object value = f.FieldType.IsEnum ? Enum.Parse(f.FieldType, v) : Convert.ChangeType(v, f.FieldType, CultureInfo.InvariantCulture);
                    f.SetValue(r, value);
                }
                catch (Exception e) when (e is FormatException || e is ArgumentException || e is InvalidCastException || e is OverflowException)
                {
                    // An unreadable value keeps the default.
                }
            }
            return r.Sanitize();
        }

        /// <summary>(SAN, comment after it) in order; move numbers, NAGs, variations and the result are skipped.</summary>
        static List<(string san, string comment)> MoveText(string text)
        {
            var moves = new List<(string, string)>();
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '{')
                {
                    int end = text.IndexOf('}', i + 1);
                    if (end < 0) end = text.Length;
                    string comment = text.Substring(i + 1, end - i - 1);
                    // Every comment after a move belongs to it (an annotation may come before the duel comment).
                    if (moves.Count > 0)
                    {
                        var (san, before) = moves[moves.Count - 1];
                        moves[moves.Count - 1] = (san, before == null ? comment : before + " " + comment);
                    }
                    i = end + 1;
                    continue;
                }
                if (c == ';')
                {
                    i = SkipLineComment(text, i);
                    continue;
                }
                if (c == '(')
                {
                    i = SkipVariation(text, i);
                    continue;
                }
                int start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != '{' && text[i] != '(' && text[i] != ';') i++;
                string token = MoveNumber.Replace(text.Substring(start, i - start), "");
                if (token.Length == 0 || token[0] == '$') continue;
                if (token == "1-0" || token == "0-1" || token == "1/2-1/2" || token == "*") break;
                moves.Add((token, null));
            }
            return moves;
        }

        static int SkipLineComment(string text, int i)
        {
            int end = text.IndexOf('\n', i);
            return end < 0 ? text.Length : end + 1;
        }

        /// <summary>Index after the variation opened at <paramref name="i"/>; brackets inside its comments do not count.</summary>
        static int SkipVariation(string text, int i)
        {
            int depth = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '{')
                {
                    int end = text.IndexOf('}', i + 1);
                    i = end < 0 ? text.Length : end + 1;
                    continue;
                }
                if (c == ';') { i = SkipLineComment(text, i); continue; }
                i++;
                if (c == '(') depth++;
                else if (c == ')' && --depth == 0) break;
            }
            return i;
        }

        static Move FindMove(Match match, string san)
        {
            string wanted = Clean(san);
            foreach (Move m in match.LegalMoves)
                if (Clean(San.Core(match.Position, m, match.LegalMoves)) == wanted) return m;
            throw new FormatException($"Move {san} is not legal in {Fen.Write(match.Position)}");
        }

        /// <summary>SAN without check marks and annotations; zero-castling ("0-0") as letters.</summary>
        internal static string Clean(string san)
        {
            var sb = new StringBuilder(san.Length);
            foreach (char ch in san)
                if (ch != '+' && ch != '#' && ch != '!' && ch != '?') sb.Append(ch == '0' ? 'O' : ch);
            return sb.ToString();
        }

        /// <summary>A capture that needed a duel: outcome, defender promotion, odds and dice from its comment.</summary>
        static void PlayDuel(GameRecord record, Move m, string comment)
        {
            comment ??= "";
            DuelVerdict verdict = comment.Contains("% fail") ? DuelVerdict.Fail
                : comment.Contains("% tie") ? DuelVerdict.Draw
                : DuelVerdict.Success;

            PieceType promotion = PieceType.Queen;
            RxMatch p = DefenderPromotion.Match(comment);
            if (p.Success) promotion = p.Groups[1].Value switch { "N" => PieceType.Knight, "B" => PieceType.Bishop, "R" => PieceType.Rook, _ => PieceType.Queen };

            float? chance = null;
            float draw = 0f;
            DuelTrace trace = null;
            foreach (RxMatch c in Command.Matches(comment))
            {
                string[] args = c.Groups[2].Value.Trim().Split(' ');
                switch (c.Groups[1].Value)
                {
                    case "odds":
                        string[] odds = args[0].Split(',');
                        if (float.TryParse(odds[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float a)) chance = a;
                        if (odds.Length > 1) float.TryParse(odds[1], NumberStyles.Float, CultureInfo.InvariantCulture, out draw);
                        break;
                    case "dice":
                        trace ??= new DuelTrace();
                        trace.Rolls = Ints(args[0]);
                        if (args.Length > 1) trace.Sides = Ints(args[1]);
                        break;
                    case "game":
                        trace ??= new DuelTrace();
                        trace.ResolverId = args[0];
                        break;
                    case "replayed":
                        trace ??= new DuelTrace();
                        trace.Replayed = true;
                        break;
                }
            }
            record.Play(m, verdict, promotion, chance, null, draw, trace);
        }

        static int[] Ints(string csv)
        {
            string[] parts = csv.Split(',');
            var values = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]))
                    throw new FormatException($"Bad number list '{csv}'");
            return values;
        }
    }
}
