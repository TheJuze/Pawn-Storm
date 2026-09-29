using System;
using System.Collections.Generic;

namespace PawnStorm.Core
{
    /// <summary>
    /// A small opening book: main lines in SAN, indexed by position hash (so transpositions are found).
    /// Built lazily once, a few hundred positions (tens of KB). The AI plays a random book move while one fits;
    /// a book capture that needs a duel is left to the search, since the book knows nothing about duel odds.
    /// A position altered by a duel simply falls out of the book.
    /// </summary>
    public sealed class OpeningBook
    {

        static readonly Lazy<OpeningBook> _default = new Lazy<OpeningBook>(() => Parse(Lines));
        public static OpeningBook Default => _default.Value;

        readonly Dictionary<ulong, List<Move>> _nodes = new Dictionary<ulong, List<Move>>();

        public int PositionCount => _nodes.Count;

        /// <summary>
        /// One line per opening: "name: moves"; every move of the line becomes a book move, the name is only for
        /// reading the list. Blank lines and "#" comments are skipped. Throws <see cref="FormatException"/> on an illegal move.
        /// </summary>
        public static OpeningBook Parse(string text)
        {
            var book = new OpeningBook();
            var classic = new RuleSet { DuelsEnabled = false };
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                int colon = line.IndexOf(':');
                if (colon <= 0) throw new FormatException($"Opening line without a name: {line}");

                Position pos = Position.Start();
                foreach (string san in line.Substring(colon + 1).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    Move m = FindMove(pos, san, classic);
                    if (!book._nodes.TryGetValue(pos.Hash, out List<Move> moves)) book._nodes.Add(pos.Hash, moves = new List<Move>(1));
                    if (!moves.Contains(m)) moves.Add(m);
                    pos.MakeMove(m);
                }
            }
            return book;
        }

        static Move FindMove(Position pos, string san, RuleSet classic)
        {
            string wanted = PgnReader.Clean(san);
            List<Move> legal = LegalMoves.Generate(pos, classic);
            foreach (Move m in legal)
                if (San.Core(pos, m, legal) == wanted) return m;
            throw new FormatException($"Book move {san} is not legal in {Fen.Write(pos)}");
        }

        /// <summary>
        /// A random book move among <paramref name="candidates"/> (the legal moves). Captures that need a duel are skipped.
        /// False when the position is out of book.
        /// </summary>
        public bool TryPick(Position pos, IReadOnlyList<Move> candidates, RuleSet rules, IRandom random, out Move move)
        {
            move = default;
            if (!_nodes.TryGetValue(pos.Hash, out List<Move> book)) return false;
            var fits = new List<Move>(book.Count);
            foreach (Move c in candidates)
            {
                if (c.IsCapture && !DuelMath.IsAutoSuccess(pos, c, rules)) continue;
                foreach (Move b in book)
                    if (b.From == c.From && b.To == c.To && b.Promotion == c.Promotion) { fits.Add(c); break; }
            }
            if (fits.Count == 0) return false;
            move = fits[random.NextInt(fits.Count)];
            return true;
        }

        // Main lines of the common openings.
        const string Lines = @"
kings_pawn: e4
open_game: e4 e5
italian: e4 e5 Nf3 Nc6 Bc4 Bc5 c3 Nf6 d3 d6 O-O O-O
two_knights: e4 e5 Nf3 Nc6 Bc4 Nf6 d3 Be7 O-O O-O Re1 d6
ruy_lopez: e4 e5 Nf3 Nc6 Bb5 a6 Ba4 Nf6 O-O Be7 Re1 b5 Bb3 d6 c3 O-O
ruy_berlin: e4 e5 Nf3 Nc6 Bb5 Nf6 d3 Bc5 c3 d6 O-O O-O
scotch: e4 e5 Nf3 Nc6 d4 exd4 Nxd4 Nf6 Nc3 Bb4
four_knights: e4 e5 Nf3 Nc6 Nc3 Nf6 Bb5 Bb4 O-O O-O d3 d6
petrov: e4 e5 Nf3 Nf6 Nxe5 d6 Nf3 Nxe4 d4 d5 Bd3
philidor: e4 e5 Nf3 d6 d4 Nf6 Nc3 Nbd7
kings_gambit: e4 e5 f4 exf4 Nf3 g5
vienna: e4 e5 Nc3 Nf6 f4 d5
sicilian: e4 c5 Nf3
sicilian_najdorf: e4 c5 Nf3 d6 d4 cxd4 Nxd4 Nf6 Nc3 a6 Be3 e5 Nb3 Be6
sicilian_dragon: e4 c5 Nf3 d6 d4 cxd4 Nxd4 Nf6 Nc3 g6 Be3 Bg7 f3 O-O Qd2 Nc6
sicilian_sveshnikov: e4 c5 Nf3 Nc6 d4 cxd4 Nxd4 Nf6 Nc3 e5 Ndb5 d6 Bg5 a6 Na3 b5
sicilian_taimanov: e4 c5 Nf3 e6 d4 cxd4 Nxd4 Nc6 Nc3 Qc7 Be2 a6 O-O Nf6
sicilian_alapin: e4 c5 c3 Nf6 e5 Nd5 d4 cxd4 Nf3 Nc6
french: e4 e6 d4 d5 Nc3 Nf6 Bg5 Be7 e5 Nfd7 Bxe7 Qxe7 f4
french_winawer: e4 e6 d4 d5 Nc3 Bb4 e5 c5 a3 Bxc3+ bxc3 Ne7
french_advance: e4 e6 d4 d5 e5 c5 c3 Nc6 Nf3 Qb6
caro_kann: e4 c6 d4 d5 Nc3 dxe4 Nxe4 Bf5 Ng3 Bg6 h4 h6 Nf3 Nd7
caro_kann_advance: e4 c6 d4 d5 e5 Bf5 Nf3 e6 Be2
pirc: e4 d6 d4 Nf6 Nc3 g6 Nf3 Bg7 Be2 O-O O-O
modern: e4 g6 d4 Bg7 Nc3 d6
scandinavian: e4 d5 exd5 Qxd5 Nc3 Qa5 d4 Nf6 Nf3 c6
alekhine: e4 Nf6 e5 Nd5 d4 d6 Nf3 Bg4 Be2 e6
queens_pawn: d4
queens_gambit: d4 d5 c4
qgd: d4 d5 c4 e6 Nc3 Nf6 Bg5 Be7 e3 O-O Nf3 h6 Bh4 b6
qga: d4 d5 c4 dxc4 Nf3 Nf6 e3 e6 Bxc4 c5 O-O a6
slav: d4 d5 c4 c6 Nf3 Nf6 Nc3 dxc4 a4 Bf5 e3 e6 Bxc4 Bb4 O-O
semi_slav: d4 d5 c4 c6 Nf3 Nf6 Nc3 e6 e3 Nbd7 Bd3 dxc4 Bxc4 b5 Bd3
london: d4 d5 Bf4 Nf6 e3 e6 Nf3 c5 c3 Nc6 Nbd2 Bd6 Bg3 O-O Bd3
indian: d4 Nf6
kings_indian: d4 Nf6 c4 g6 Nc3 Bg7 e4 d6 Nf3 O-O Be2 e5 O-O Nc6 d5 Ne7
grunfeld: d4 Nf6 c4 g6 Nc3 d5 cxd5 Nxd5 e4 Nxc3 bxc3 Bg7 Nf3 c5
nimzo_indian: d4 Nf6 c4 e6 Nc3 Bb4 e3 O-O Bd3 d5 Nf3 c5 O-O
queens_indian: d4 Nf6 c4 e6 Nf3 b6 g3 Ba6 b3 Bb4+ Bd2 Be7
catalan: d4 Nf6 c4 e6 g3 d5 Bg2 Be7 Nf3 O-O O-O dxc4 Qc2 a6
benoni: d4 Nf6 c4 c5 d5 e6 Nc3 exd5 cxd5 d6 e4 g6 Nf3 Bg7
dutch: d4 f5 g3 Nf6 Bg2 e6 Nf3 Be7 O-O O-O c4 d6
english: c4
english_symmetrical: c4 c5 Nc3 Nc6 g3 g6 Bg2 Bg7
english_reversed_sicilian: c4 e5 Nc3 Nf6 g3 d5 cxd5 Nxd5 Bg2 Nb6 Nf3 Nc6
reti: Nf3 d5 c4
kings_indian_attack: Nf3 Nf6 g3 g6 Bg2 Bg7 O-O O-O d3 d6
";
    }
}
