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

        /// <summary>Perft through the Pawn Storm legality filter; every capture is played as a success.</summary>
        public static long Count(Position pos, int depth, RuleSet rules)
        {
            if (depth == 0) return 1;
            List<Move> moves = LegalMoves.Generate(pos, rules);
            if (depth == 1) return moves.Count;
            long total = 0;
            foreach (Move m in moves)
            {
                Position next = pos.Clone();
                next.MakeMove(m);
                total += Count(next, depth - 1, rules);
            }
            return total;
        }
    }
}
