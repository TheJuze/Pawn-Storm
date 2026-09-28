using System.Collections.Generic;

namespace PawnStorm.Core
{
    /// <summary>
    /// Captures any piece could make, whoever's turn it is: for inspecting enemy pieces (and your own while the
    /// opponent thinks). A piece whose side is not to move is looked at in a copy of the position where it is.
    /// </summary>
    public static class PieceThreats
    {
        /// <summary>
        /// Legal captures of the piece on <paramref name="from"/> into <paramref name="legal"/>, forbidden ones into
        /// <paramref name="blocked"/>. <paramref name="asMover"/> is the position they are valid in (for duel previews).
        /// </summary>
        public static void Captures(Match match, int from, List<Move> legal, List<Move> blocked, out Position asMover)
        {
            legal.Clear();
            blocked.Clear();
            Position pos = match.Position;
            Piece p = pos[from];
            asMover = pos;
            if (p.IsNone) return;

            IReadOnlyList<Move> legalAll;
            if (p.Side == pos.SideToMove && !match.Status.IsOver)
                legalAll = match.LegalMoves; // respects the retry exclusions of this turn
            else
            {
                if (p.Side != pos.SideToMove)
                {
                    asMover = pos.Clone();
                    asMover.SideToMove = p.Side;
                    asMover.EpSquare = Squares.None; // en passant belongs to the side to move
                }
                legalAll = LegalMoves.Generate(asMover, match.Rules);
            }

            foreach (Move m in legalAll)
                if (m.From == from && m.IsCapture) legal.Add(m);

            var pseudo = new List<Move>(64);
            MoveGenerator.GeneratePseudoLegal(asMover, pseudo);
            foreach (Move m in pseudo)
                if (m.From == from && m.IsCapture && !legal.Contains(m)) blocked.Add(m);
        }
    }
}
