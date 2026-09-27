using System;

namespace PawnStorm.Core
{
    [Flags]
    public enum CastlingRights : byte
    {
        None = 0,
        WhiteKing = 1,
        WhiteQueen = 2,
        BlackKing = 4,
        BlackQueen = 8,
        All = 15
    }

    public static class CastlingRightsExtensions
    {
        static readonly CastlingRights[] KeepMask = BuildKeepMask();

        static CastlingRights[] BuildKeepMask()
        {
            var m = new CastlingRights[64];
            for (int i = 0; i < 64; i++) m[i] = CastlingRights.All;
            m[Squares.E1] = ~(CastlingRights.WhiteKing | CastlingRights.WhiteQueen) & CastlingRights.All;
            m[Squares.H1] = ~CastlingRights.WhiteKing & CastlingRights.All;
            m[Squares.A1] = ~CastlingRights.WhiteQueen & CastlingRights.All;
            m[Squares.E8] = ~(CastlingRights.BlackKing | CastlingRights.BlackQueen) & CastlingRights.All;
            m[Squares.H8] = ~CastlingRights.BlackKing & CastlingRights.All;
            m[Squares.A8] = ~CastlingRights.BlackQueen & CastlingRights.All;
            return m;
        }

        /// <summary>
        /// Rights left after the occupant of <paramref name="sq"/> changes in any way
        /// (piece moved away, captured, killed in a duel or displaced by one).
        /// Covers special case 4 of WinnerTakesSquare for free.
        /// </summary>
        public static CastlingRights Touch(this CastlingRights r, int sq) => r & KeepMask[sq];

        public static CastlingRights KingSide(Side s) => s == Side.White ? CastlingRights.WhiteKing : CastlingRights.BlackKing;
        public static CastlingRights QueenSide(Side s) => s == Side.White ? CastlingRights.WhiteQueen : CastlingRights.BlackQueen;
    }
}
