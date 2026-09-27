using System;
using System.Text;

namespace PawnStorm.Core
{
    /// <summary>
    /// Mutable board state. Search and legality checks work copy-make style:
    /// <see cref="Clone"/> then mutate the copy.
    /// </summary>
    public sealed class Position
    {
        readonly Piece[] _board = new Piece[64];
        readonly int[] _kingSq = { Squares.None, Squares.None };
        ulong _hash;
        bool _hashValid;

        Side _sideToMove;
        CastlingRights _castling;
        int _epSquare = Squares.None;

        public int HalfmoveClock { get; set; }
        public int FullmoveNumber { get; set; } = 1;

        public Side SideToMove
        {
            get => _sideToMove;
            set { _sideToMove = value; _hashValid = false; }
        }

        public CastlingRights Castling
        {
            get => _castling;
            set { _castling = value; _hashValid = false; }
        }

        /// <summary>En passant target square, set only when an enemy pawn could actually capture there.</summary>
        public int EpSquare
        {
            get => _epSquare;
            set { _epSquare = value; _hashValid = false; }
        }

        public Piece this[int sq] => _board[sq];

        public int KingSquare(Side side) => _kingSq[(int)side];

        /// <summary>Hash of everything that matters for repetition: pieces, wounds, side, castling, ep.</summary>
        public ulong Hash
        {
            get
            {
                if (!_hashValid)
                {
                    _hash = Zobrist.Compute(this);
                    _hashValid = true;
                }
                return _hash;
            }
        }

        public static Position Empty() => new Position();

        public static Position Start() => Fen.Parse(Fen.StartPosition);

        public Position Clone()
        {
            var c = new Position();
            Array.Copy(_board, c._board, 64);
            c._kingSq[0] = _kingSq[0];
            c._kingSq[1] = _kingSq[1];
            c._sideToMove = _sideToMove;
            c._castling = _castling;
            c._epSquare = _epSquare;
            c.HalfmoveClock = HalfmoveClock;
            c.FullmoveNumber = FullmoveNumber;
            c._hash = _hash;
            c._hashValid = _hashValid;
            return c;
        }

        /// <summary>Low-level board write. Does not touch castling rights or clocks.</summary>
        public void Set(int sq, Piece p)
        {
            Piece old = _board[sq];
            if (old.Type == PieceType.King && _kingSq[(int)old.Side] == sq) _kingSq[(int)old.Side] = Squares.None;
            _board[sq] = p;
            if (p.Type == PieceType.King) _kingSq[(int)p.Side] = sq;
            _hashValid = false;
        }

        public void Clear(int sq) => Set(sq, Piece.None);

        /// <summary>Removes the piece on <paramref name="sq"/> and drops any castling right tied to it.</summary>
        public void Remove(int sq)
        {
            Clear(sq);
            Castling = Castling.Touch(sq);
        }

        /// <summary>Moves a piece between squares (target must be empty or is overwritten) and updates castling rights.</summary>
        public void Relocate(int from, int to)
        {
            Piece p = _board[from];
            Clear(from);
            Set(to, p);
            Castling = Castling.Touch(from).Touch(to);
        }

        /// <summary>Ends the current side's turn: flips side, bumps fullmove after black.</summary>
        public void PassTurn()
        {
            if (_sideToMove == Side.Black) FullmoveNumber++;
            SideToMove = _sideToMove.Opponent();
        }

        /// <summary>
        /// Plays a move the classic way (a capture always succeeds). This is also the "duel won" outcome.
        /// Does not check legality.
        /// </summary>
        public void MakeMove(Move m)
        {
            int from = m.From, to = m.To;
            Piece mover = _board[from];
            Side us = mover.Side;

            bool resetsClock = mover.Type == PieceType.Pawn || m.IsCapture;
            HalfmoveClock = resetsClock ? 0 : HalfmoveClock + 1;

            if (m.IsEnPassant)
                Remove(m.VictimSquare);

            Relocate(from, to);

            if (m.IsPromotion)
                Set(to, new Piece(m.Promotion, us));

            if ((m.Flags & MoveFlags.CastleKing) != 0)
            {
                int r = Squares.Rank(from);
                Relocate(Squares.Make(7, r), Squares.Make(5, r));
            }
            else if ((m.Flags & MoveFlags.CastleQueen) != 0)
            {
                int r = Squares.Rank(from);
                Relocate(Squares.Make(0, r), Squares.Make(3, r));
            }

            EpSquare = (m.Flags & MoveFlags.DoublePush) != 0
                ? Squares.Make(Squares.File(to), (Squares.Rank(from) + Squares.Rank(to)) / 2)
                : Squares.None;
            PassTurn();
            NormalizeEpSquare();
        }

        /// <summary>
        /// Drops the en passant square unless the side to move has a capture there that is legal
        /// (classic legality: a pinned pawn cannot take). Keeps repetition hashes honest.
        /// </summary>
        public void NormalizeEpSquare()
        {
            int ep = _epSquare;
            if (ep < 0) return;
            Side us = _sideToMove;
            int victimRank = Squares.Rank(ep) - us.Forward();
            int f = Squares.File(ep);
            bool rankOk = Squares.Rank(ep) == (us == Side.White ? 5 : 2);
            if (rankOk && _board[ep].IsNone && _board[Squares.Make(f, victimRank)].Is(us.Opponent(), PieceType.Pawn))
                for (int df = -1; df <= 1; df += 2)
                {
                    int pf = f + df;
                    if ((uint)pf >= 8) continue;
                    int pawnSq = Squares.Make(pf, victimRank);
                    if (_board[pawnSq].Is(us, PieceType.Pawn)
                        && MoveGenerator.IsSafeAfterSuccess(this, new Move(pawnSq, ep, MoveFlags.Capture | MoveFlags.EnPassant)))
                        return;
                }
            EpSquare = Squares.None;
        }

        public override string ToString()
        {
            var sb = new StringBuilder();
            for (int r = 7; r >= 0; r--)
            {
                for (int f = 0; f < 8; f++) sb.Append(_board[Squares.Make(f, r)].IsNone ? '.' : _board[Squares.Make(f, r)].FenChar);
                sb.Append('\n');
            }
            sb.Append(Fen.Write(this));
            return sb.ToString();
        }
    }
}
