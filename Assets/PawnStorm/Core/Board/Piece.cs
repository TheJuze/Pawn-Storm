using System;

namespace PawnStorm.Core
{
    public enum Side : byte { White = 0, Black = 1 }

    public enum PieceType : byte { None = 0, Pawn = 1, Knight = 2, Bishop = 3, Rook = 4, Queen = 5, King = 6 }

    public static class SideExtensions
    {
        public static Side Opponent(this Side s) => s == Side.White ? Side.Black : Side.White;

        /// <summary>+1 for white (up the board), -1 for black.</summary>
        public static int Forward(this Side s) => s == Side.White ? 1 : -1;

        /// <summary>Rank a pawn of this side double-pushes from.</summary>
        public static int PawnStartRank(this Side s) => s == Side.White ? 1 : 6;

        /// <summary>Rank a pawn of this side promotes on.</summary>
        public static int PromotionRank(this Side s) => s == Side.White ? 7 : 0;

        /// <summary>This side's first (back) rank.</summary>
        public static int BackRank(this Side s) => s == Side.White ? 0 : 7;
    }

    /// <summary>
    /// A piece on a square. <see cref="Wounds"/> is the power lost to failed attacks
    /// (FailedAttackOutcome.Wounded); it travels with the piece.
    /// </summary>
    public readonly struct Piece : IEquatable<Piece>
    {
        public readonly PieceType Type;
        public readonly Side Side;
        public readonly byte Wounds;

        public static readonly Piece None = default;

        public Piece(PieceType type, Side side, byte wounds = 0)
        {
            Type = type;
            Side = side;
            Wounds = wounds;
        }

        public bool IsNone => Type == PieceType.None;
        public bool Is(Side side, PieceType type) => Type == type && Side == side;
        public Piece WithWounds(int wounds) => new Piece(Type, Side, (byte)wounds);
        public Piece WithType(PieceType type) => new Piece(type, Side, 0);

        public char FenChar
        {
            get
            {
                char c = Type switch
                {
                    PieceType.Pawn => 'p', PieceType.Knight => 'n', PieceType.Bishop => 'b',
                    PieceType.Rook => 'r', PieceType.Queen => 'q', PieceType.King => 'k', _ => '.'
                };
                return Side == Side.White ? char.ToUpperInvariant(c) : c;
            }
        }

        public static bool TryFromFenChar(char c, out Piece piece)
        {
            PieceType t = char.ToLowerInvariant(c) switch
            {
                'p' => PieceType.Pawn, 'n' => PieceType.Knight, 'b' => PieceType.Bishop,
                'r' => PieceType.Rook, 'q' => PieceType.Queen, 'k' => PieceType.King, _ => PieceType.None
            };
            piece = t == PieceType.None ? None : new Piece(t, char.IsUpper(c) ? Side.White : Side.Black);
            return t != PieceType.None;
        }

        public bool Equals(Piece o) => Type == o.Type && Side == o.Side && Wounds == o.Wounds;
        public override bool Equals(object obj) => obj is Piece p && Equals(p);
        public override int GetHashCode() => (int)Type | ((int)Side << 4) | (Wounds << 8);
        public static bool operator ==(Piece a, Piece b) => a.Equals(b);
        public static bool operator !=(Piece a, Piece b) => !a.Equals(b);
        public override string ToString() => IsNone ? "." : FenChar + (Wounds > 0 ? "*" + Wounds : "");
    }
}
