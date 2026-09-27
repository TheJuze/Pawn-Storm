using System.Collections.Generic;

namespace PawnStorm.Core
{
    /// <summary>Leaf-node counter for validating move generation against known reference numbers.</summary>
    public static class Perft
    {
        public static long Count(Position pos, int depth)
        {
            if (depth == 0) return 1;
            var moves = new List<Move>(64);
            MoveGenerator.GenerateLegalClassic(pos, moves);
            if (depth == 1) return moves.Count;
            long total = 0;
            foreach (Move m in moves)
            {
                Position next = pos.Clone();
                next.MakeMove(m);
                total += Count(next, depth - 1);
            }
            return total;
        }
    }
}
