using System.Collections.Generic;

namespace PawnStorm.Core
{
    /// <summary>
    /// Pseudo-legal move generation plus classic legality (own king not left attacked).
    /// Never generates a capture of a king: kings cannot be taken in Pawn Storm.
    /// </summary>
    public static class MoveGenerator
    {
        static readonly PieceType[] PromotionTypes = { PieceType.Queen, PieceType.Rook, PieceType.Bishop, PieceType.Knight };

        public static void GeneratePseudoLegal(Position pos, List<Move> moves)
        {
            Side us = pos.SideToMove;
            for (int sq = 0; sq < 64; sq++)
            {
                Piece p = pos[sq];
                if (p.IsNone || p.Side != us) continue;
                switch (p.Type)
                {
                    case PieceType.Pawn: GenPawn(pos, sq, us, moves); break;
                    case PieceType.Knight: GenLeaper(pos, sq, us, Attacks.KnightTargets[sq], moves); break;
                    case PieceType.Bishop: GenSlider(pos, sq, us, Attacks.BishopDirs, moves); break;
                    case PieceType.Rook: GenSlider(pos, sq, us, Attacks.RookDirs, moves); break;
                    case PieceType.Queen:
                        GenSlider(pos, sq, us, Attacks.RookDirs, moves);
                        GenSlider(pos, sq, us, Attacks.BishopDirs, moves);
                        break;
                    case PieceType.King:
                        GenLeaper(pos, sq, us, Attacks.KingTargets[sq], moves);
                        GenCastles(pos, sq, us, moves);
                        break;
                }
            }
        }

        /// <summary>Classic chess legal moves: every capture is assumed to succeed.</summary>
        public static void GenerateLegalClassic(Position pos, List<Move> moves)
        {
            var pseudo = new List<Move>(64);
            GeneratePseudoLegal(pos, pseudo);
            foreach (Move m in pseudo)
                if (IsSafeAfterSuccess(pos, m)) moves.Add(m);
        }

        /// <summary>True if playing <paramref name="m"/> as a won duel/normal move leaves the mover's king safe.</summary>
        public static bool IsSafeAfterSuccess(Position pos, Move m)
        {
            Side us = pos.SideToMove;
            Position next = pos.Clone();
            next.MakeMove(m);
            return !Attacks.InCheck(next, us);
        }

        static void GenPawn(Position pos, int from, Side us, List<Move> moves)
        {
            int fwd = us.Forward();
            int f = Squares.File(from), r = Squares.Rank(from);
            int r1 = r + fwd;
            if ((uint)r1 >= 8) return;

            int one = Squares.Make(f, r1);
            if (pos[one].IsNone)
            {
                AddPawnMove(from, one, us, MoveFlags.None, moves);
                // Double push only from the starting rank. A pawn pushed back onto its own first rank
                // by a duel (WinnerTakesSquare, special case 3) moves one square at a time.
                if (r == us.PawnStartRank())
                {
                    int two = Squares.Make(f, r1 + fwd);
                    if (pos[two].IsNone) moves.Add(new Move(from, two, MoveFlags.DoublePush));
                }
            }

            for (int df = -1; df <= 1; df += 2)
            {
                int tf = f + df;
                if ((uint)tf >= 8) continue;
                int to = Squares.Make(tf, r1);
                Piece target = pos[to];
                if (!target.IsNone && target.Side != us && target.Type != PieceType.King)
                    AddPawnMove(from, to, us, MoveFlags.Capture, moves);
                else if (to == pos.EpSquare && target.IsNone)
                {
                    int victim = Squares.Make(tf, r);
                    if (pos[victim].Is(us.Opponent(), PieceType.Pawn))
                        moves.Add(new Move(from, to, MoveFlags.Capture | MoveFlags.EnPassant));
                }
            }
        }

        static void AddPawnMove(int from, int to, Side us, MoveFlags flags, List<Move> moves)
        {
            if (Squares.Rank(to) == us.PromotionRank())
                foreach (PieceType t in PromotionTypes) moves.Add(new Move(from, to, flags, t));
            else
                moves.Add(new Move(from, to, flags));
        }

        static void GenLeaper(Position pos, int from, Side us, int[] targets, List<Move> moves)
        {
            foreach (int to in targets)
            {
                Piece t = pos[to];
                if (t.IsNone) moves.Add(new Move(from, to));
                else if (t.Side != us && t.Type != PieceType.King) moves.Add(new Move(from, to, MoveFlags.Capture));
            }
        }

        static void GenSlider(Position pos, int from, Side us, (int df, int dr)[] dirs, List<Move> moves)
        {
            int f0 = Squares.File(from), r0 = Squares.Rank(from);
            foreach (var (df, dr) in dirs)
            {
                int f = f0 + df, r = r0 + dr;
                while (Squares.OnBoard(f, r))
                {
                    int to = Squares.Make(f, r);
                    Piece t = pos[to];
                    if (t.IsNone) moves.Add(new Move(from, to));
                    else
                    {
                        if (t.Side != us && t.Type != PieceType.King) moves.Add(new Move(from, to, MoveFlags.Capture));
                        break;
                    }
                    f += df;
                    r += dr;
                }
            }
        }

        static void GenCastles(Position pos, int kingSq, Side us, List<Move> moves)
        {
            int back = us.BackRank();
            if (kingSq != Squares.Make(4, back)) return;
            Side them = us.Opponent();

            if ((pos.Castling & CastlingRightsExtensions.KingSide(us)) != 0
                && pos[Squares.Make(7, back)].Is(us, PieceType.Rook)
                && pos[Squares.Make(5, back)].IsNone && pos[Squares.Make(6, back)].IsNone
                && !Attacks.IsAttacked(pos, kingSq, them)
                && !Attacks.IsAttacked(pos, Squares.Make(5, back), them)
                && !Attacks.IsAttacked(pos, Squares.Make(6, back), them))
                moves.Add(new Move(kingSq, Squares.Make(6, back), MoveFlags.CastleKing));

            if ((pos.Castling & CastlingRightsExtensions.QueenSide(us)) != 0
                && pos[Squares.Make(0, back)].Is(us, PieceType.Rook)
                && pos[Squares.Make(1, back)].IsNone && pos[Squares.Make(2, back)].IsNone && pos[Squares.Make(3, back)].IsNone
                && !Attacks.IsAttacked(pos, kingSq, them)
                && !Attacks.IsAttacked(pos, Squares.Make(3, back), them)
                && !Attacks.IsAttacked(pos, Squares.Make(2, back), them))
                moves.Add(new Move(kingSq, Squares.Make(2, back), MoveFlags.CastleQueen));
        }
    }
}
