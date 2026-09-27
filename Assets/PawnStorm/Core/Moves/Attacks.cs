using System.Collections.Generic;

namespace PawnStorm.Core
{
    /// <summary>Square attack queries on a mailbox board.</summary>
    public static class Attacks
    {
        public static readonly int[][] KnightTargets = BuildLeaper(new[] { (1, 2), (2, 1), (2, -1), (1, -2), (-1, -2), (-2, -1), (-2, 1), (-1, 2) });
        public static readonly int[][] KingTargets = BuildLeaper(new[] { (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1), (0, -1), (1, -1) });

        public static readonly (int df, int dr)[] RookDirs = { (1, 0), (-1, 0), (0, 1), (0, -1) };
        public static readonly (int df, int dr)[] BishopDirs = { (1, 1), (1, -1), (-1, 1), (-1, -1) };

        static int[][] BuildLeaper((int df, int dr)[] deltas)
        {
            var t = new int[64][];
            for (int sq = 0; sq < 64; sq++)
            {
                var list = new List<int>(8);
                int f = Squares.File(sq), r = Squares.Rank(sq);
                foreach (var (df, dr) in deltas)
                    if (Squares.OnBoard(f + df, r + dr)) list.Add(Squares.Make(f + df, r + dr));
                t[sq] = list.ToArray();
            }
            return t;
        }

        public static bool IsAttacked(Position pos, int sq, Side by) => Scan(pos, sq, by, null) > 0;

        /// <summary>Adds the squares of all pieces of <paramref name="by"/> that attack <paramref name="sq"/>.</summary>
        public static int CollectAttackers(Position pos, int sq, Side by, List<int> into) => Scan(pos, sq, by, into);

        public static bool InCheck(Position pos, Side side)
        {
            int k = pos.KingSquare(side);
            return k >= 0 && IsAttacked(pos, k, side.Opponent());
        }

        /// <summary>Counts attackers; with <paramref name="into"/> == null it stops at the first one.</summary>
        static int Scan(Position pos, int sq, Side by, List<int> into)
        {
            int count = 0;
            int f = Squares.File(sq), r = Squares.Rank(sq);

            // Pawns of `by` attack diagonally forward, so they sit one rank behind sq.
            int pr = r - by.Forward();
            if ((uint)pr < 8)
            {
                if (f > 0 && pos[Squares.Make(f - 1, pr)].Is(by, PieceType.Pawn) && Hit(Squares.Make(f - 1, pr), into, ref count)) return count;
                if (f < 7 && pos[Squares.Make(f + 1, pr)].Is(by, PieceType.Pawn) && Hit(Squares.Make(f + 1, pr), into, ref count)) return count;
            }

            foreach (int t in KnightTargets[sq])
                if (pos[t].Is(by, PieceType.Knight) && Hit(t, into, ref count)) return count;

            foreach (int t in KingTargets[sq])
                if (pos[t].Is(by, PieceType.King) && Hit(t, into, ref count)) return count;

            if (Slide(pos, sq, by, RookDirs, PieceType.Rook, into, ref count)) return count;
            if (Slide(pos, sq, by, BishopDirs, PieceType.Bishop, into, ref count)) return count;
            return count;
        }

        static bool Slide(Position pos, int sq, Side by, (int df, int dr)[] dirs, PieceType slider, List<int> into, ref int count)
        {
            int f0 = Squares.File(sq), r0 = Squares.Rank(sq);
            foreach (var (df, dr) in dirs)
            {
                int f = f0 + df, r = r0 + dr;
                while (Squares.OnBoard(f, r))
                {
                    int t = Squares.Make(f, r);
                    Piece p = pos[t];
                    if (!p.IsNone)
                    {
                        if (p.Side == by && (p.Type == slider || p.Type == PieceType.Queen) && Hit(t, into, ref count)) return true;
                        break;
                    }
                    f += df;
                    r += dr;
                }
            }
            return false;
        }

        /// <summary>Records an attacker; returns true when the scan can stop (existence query).</summary>
        static bool Hit(int sq, List<int> into, ref int count)
        {
            count++;
            if (into == null) return true;
            into.Add(sq);
            return false;
        }
    }
}
