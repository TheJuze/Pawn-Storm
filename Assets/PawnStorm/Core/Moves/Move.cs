using System;

namespace PawnStorm.Core
{
    [Flags]
    public enum MoveFlags : byte
    {
        None = 0,
        Capture = 1,
        EnPassant = 2,
        DoublePush = 4,
        CastleKing = 8,
        CastleQueen = 16,
    }

    /// <summary>
    /// A move as the player intends it. For captures this is the attempt; the duel outcome
    /// is applied separately.
    /// </summary>
    public readonly struct Move : IEquatable<Move>
    {
        public readonly byte From;
        public readonly byte To;
        public readonly PieceType Promotion;
        public readonly MoveFlags Flags;

        public Move(int from, int to, MoveFlags flags = MoveFlags.None, PieceType promotion = PieceType.None)
        {
            From = (byte)from;
            To = (byte)to;
            Flags = flags;
            Promotion = promotion;
        }

        public bool IsCapture => (Flags & MoveFlags.Capture) != 0;
        public bool IsEnPassant => (Flags & MoveFlags.EnPassant) != 0;
        public bool IsCastle => (Flags & (MoveFlags.CastleKing | MoveFlags.CastleQueen)) != 0;
        public bool IsPromotion => Promotion != PieceType.None;

        /// <summary>Square of the piece being captured (differs from <see cref="To"/> only for en passant).</summary>
        public int VictimSquare => IsEnPassant ? Squares.Make(Squares.File(To), Squares.Rank(From)) : To;

        public string ToUci()
        {
            string s = Squares.Name(From) + Squares.Name(To);
            if (IsPromotion) s += char.ToLowerInvariant(new Piece(Promotion, Side.Black).FenChar);
            return s;
        }

        public bool Equals(Move o) => From == o.From && To == o.To && Promotion == o.Promotion && Flags == o.Flags;
        public override bool Equals(object obj) => obj is Move m && Equals(m);
        public override int GetHashCode() => From | (To << 6) | ((int)Promotion << 12) | ((int)Flags << 16);
        public static bool operator ==(Move a, Move b) => a.Equals(b);
        public static bool operator !=(Move a, Move b) => !a.Equals(b);
        public override string ToString() => ToUci();
    }
}
