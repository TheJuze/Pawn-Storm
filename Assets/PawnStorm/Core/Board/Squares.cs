using System;

namespace PawnStorm.Core
{
    /// <summary>Squares are ints 0..63: a1 = 0, h1 = 7, a8 = 56, h8 = 63. -1 means "no square".</summary>
    public static class Squares
    {
        public const int None = -1;

        public static int File(int sq) => sq & 7;
        public static int Rank(int sq) => sq >> 3;
        public static int Make(int file, int rank) => rank * 8 + file;
        public static bool OnBoard(int file, int rank) => (uint)file < 8 && (uint)rank < 8;
        public static bool IsLight(int sq) => ((File(sq) + Rank(sq)) & 1) == 1;

        public static string Name(int sq) =>
            sq < 0 ? "-" : new string(new[] { (char)('a' + File(sq)), (char)('1' + Rank(sq)) });

        public static int Parse(string name)
        {
            if (TryParse(name, out int sq)) return sq;
            throw new FormatException($"Bad square '{name}'");
        }

        public static bool TryParse(string name, out int sq)
        {
            sq = None;
            if (string.IsNullOrEmpty(name) || name.Length != 2) return false;
            int f = name[0] - 'a', r = name[1] - '1';
            if (!OnBoard(f, r)) return false;
            sq = Make(f, r);
            return true;
        }

        public const int A1 = 0, B1 = 1, C1 = 2, D1 = 3, E1 = 4, F1 = 5, G1 = 6, H1 = 7;
        public const int A8 = 56, B8 = 57, C8 = 58, D8 = 59, E8 = 60, F8 = 61, G8 = 62, H8 = 63;
    }
}
