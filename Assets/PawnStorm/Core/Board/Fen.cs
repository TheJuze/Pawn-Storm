using System;
using System.Collections.Generic;
using System.Text;

namespace PawnStorm.Core
{
    /// <summary>
    /// FEN read/write. Pawn Storm extension: an optional 7th field lists wounds, e.g. "e4:2,d5:1".
    /// </summary>
    public static class Fen
    {
        public const string StartPosition = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";

        public static Position Parse(string fen)
        {
            if (fen == null) throw new ArgumentNullException(nameof(fen));
            string[] parts = fen.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4) throw new FormatException($"FEN needs at least 4 fields: '{fen}'");

            var pos = Position.Empty();

            string[] rows = parts[0].Split('/');
            if (rows.Length != 8) throw new FormatException($"FEN needs 8 ranks: '{fen}'");
            for (int i = 0; i < 8; i++)
            {
                int rank = 7 - i, file = 0;
                foreach (char c in rows[i])
                {
                    if (char.IsDigit(c)) { file += c - '0'; continue; }
                    if (!Piece.TryFromFenChar(c, out Piece p) || file > 7) throw new FormatException($"Bad FEN rank '{rows[i]}'");
                    pos.Set(Squares.Make(file, rank), p);
                    file++;
                }
                if (file != 8) throw new FormatException($"FEN rank '{rows[i]}' is not 8 squares");
            }

            pos.SideToMove = parts[1] == "b" ? Side.Black : parts[1] == "w" ? Side.White : throw new FormatException($"Bad side '{parts[1]}'");

            var cr = CastlingRights.None;
            if (parts[2] != "-")
                foreach (char c in parts[2])
                    cr |= c switch
                    {
                        'K' => CastlingRights.WhiteKing, 'Q' => CastlingRights.WhiteQueen,
                        'k' => CastlingRights.BlackKing, 'q' => CastlingRights.BlackQueen,
                        _ => throw new FormatException($"Bad castling '{parts[2]}'")
                    };
            pos.Castling = cr;

            pos.EpSquare = parts[3] == "-" ? Squares.None : Squares.Parse(parts[3]);
            pos.HalfmoveClock = parts.Length > 4 ? int.Parse(parts[4]) : 0;
            pos.FullmoveNumber = parts.Length > 5 ? int.Parse(parts[5]) : 1;

            if (parts.Length > 6)
                foreach (string entry in parts[6].Split(','))
                {
                    string[] kv = entry.Split(':');
                    if (kv.Length != 2) throw new FormatException($"Bad wound entry '{entry}'");
                    int sq = Squares.Parse(kv[0]);
                    if (pos[sq].IsNone) throw new FormatException($"Wound on empty square '{entry}'");
                    int wounds = int.Parse(kv[1]);
                    if (wounds < 0 || wounds > byte.MaxValue) throw new FormatException($"Wound count out of range '{entry}'");
                    pos.Set(sq, pos[sq].WithWounds(wounds));
                }

            pos.NormalizeEpSquare();
            return pos;
        }

        public static string Write(Position pos)
        {
            var sb = new StringBuilder();
            for (int rank = 7; rank >= 0; rank--)
            {
                int empty = 0;
                for (int file = 0; file < 8; file++)
                {
                    Piece p = pos[Squares.Make(file, rank)];
                    if (p.IsNone) { empty++; continue; }
                    if (empty > 0) { sb.Append(empty); empty = 0; }
                    sb.Append(p.FenChar);
                }
                if (empty > 0) sb.Append(empty);
                if (rank > 0) sb.Append('/');
            }

            sb.Append(pos.SideToMove == Side.White ? " w " : " b ");

            CastlingRights cr = pos.Castling;
            if (cr == CastlingRights.None) sb.Append('-');
            else
            {
                if ((cr & CastlingRights.WhiteKing) != 0) sb.Append('K');
                if ((cr & CastlingRights.WhiteQueen) != 0) sb.Append('Q');
                if ((cr & CastlingRights.BlackKing) != 0) sb.Append('k');
                if ((cr & CastlingRights.BlackQueen) != 0) sb.Append('q');
            }

            sb.Append(' ').Append(Squares.Name(pos.EpSquare))
              .Append(' ').Append(pos.HalfmoveClock)
              .Append(' ').Append(pos.FullmoveNumber);

            var wounds = new List<string>();
            for (int sq = 0; sq < 64; sq++)
                if (pos[sq].Wounds > 0) wounds.Add(Squares.Name(sq) + ":" + pos[sq].Wounds);
            if (wounds.Count > 0) sb.Append(' ').Append(string.Join(",", wounds));

            return sb.ToString();
        }
    }
}
