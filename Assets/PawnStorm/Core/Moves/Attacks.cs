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

        public static bool IsAttacked(Position pos, int sq, Side by) => Scan(pos, sq, by, null, true) > 0;

        /// <summary>Adds the squares of all pieces of <paramref name="by"/> that attack <paramref name="sq"/>.</summary>
        public static int CollectAttackers(Position pos, int sq, Side by, List<int> into) => Scan(pos, sq, by, into, false);

        public static int CountAttackers(Position pos, int sq, Side by) => Scan(pos, sq, by, null, false);

        /// <summary>
        /// True if <paramref name="after"/> has an enemy piece attacking <paramref name="side"/>'s king that did not
        /// attack it in <paramref name="before"/>. Compares attacker sets, not counts: closing one line while
        /// opening another still counts as exposing the king. The king must stand on the same square in both.
        /// </summary>
        public static bool AddsKingAttacker(Position before, Position after, Side side)
        {
            int king = after.KingSquare(side);
            if (king < 0) return false;
            Side enemy = side.Opponent();
            var was = new List<int>(4);
            var now = new List<int>(4);
            CollectAttackers(before, king, enemy, was);
            CollectAttackers(after, king, enemy, now);
            foreach (int sq in now)
                if (!was.Contains(sq)) return true;
            return false;
        }

        public static bool InCheck(Position pos, Side side)
        {
            int k = pos.KingSquare(side);
            return k >= 0 && IsAttacked(pos, k, side.Opponent());
        }

        /// <summary>Counts attackers of <paramref name="sq"/>, optionally listing them; can stop at the first.</summary>
        static int Scan(Position pos, int sq, Side by, List<int> into, bool stopAtFirst)
        {
            int count = 0;
            int f = Squares.File(sq), r = Squares.Rank(sq);

            // Pawns of `by` attack diagonally forward, so they sit one rank behind sq.
            int pr = r - by.Forward();
            if ((uint)pr < 8)
            {
                if (f > 0 && pos[Squares.Make(f - 1, pr)].Is(by, PieceType.Pawn) && Hit(Squares.Make(f - 1, pr), into, stopAtFirst, ref count)) return count;
                if (f < 7 && pos[Squares.Make(f + 1, pr)].Is(by, PieceType.Pawn) && Hit(Squares.Make(f + 1, pr), into, stopAtFirst, ref count)) return count;
            }

            foreach (int t in KnightTargets[sq])
                if (pos[t].Is(by, PieceType.Knight) && Hit(t, into, stopAtFirst, ref count)) return count;

            foreach (int t in KingTargets[sq])
                if (pos[t].Is(by, PieceType.King) && Hit(t, into, stopAtFirst, ref count)) return count;

            if (Slide(pos, sq, by, RookDirs, PieceType.Rook, into, stopAtFirst, ref count)) return count;
            if (Slide(pos, sq, by, BishopDirs, PieceType.Bishop, into, stopAtFirst, ref count)) return count;
            return count;
        }

        static bool Slide(Position pos, int sq, Side by, (int df, int dr)[] dirs, PieceType slider, List<int> into, bool stopAtFirst, ref int count)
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
                        if (p.Side == by && (p.Type == slider || p.Type == PieceType.Queen) && Hit(t, into, stopAtFirst, ref count)) return true;
                        break;
                    }
                    f += df;
                    r += dr;
                }
            }
            return false;
        }

        /// <summary>Records an attacker; returns true when the scan can stop (existence query).</summary>
        static bool Hit(int sq, List<int> into, bool stopAtFirst, ref int count)
        {
            count++;
            into?.Add(sq);
            return stopAtFirst;
        }
    }
}
