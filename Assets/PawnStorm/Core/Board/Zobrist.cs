namespace PawnStorm.Core
{
    /// <summary>Zobrist keys, generated from a fixed seed so hashes are stable across runs.</summary>
    public static class Zobrist
    {
        public const int MaxWoundKey = byte.MaxValue;

        static readonly ulong[,] PieceKeys = new ulong[12, 64];
        static readonly ulong[,] WoundKeys = new ulong[64, MaxWoundKey + 1];
        static readonly ulong[] CastlingKeys = new ulong[16];
        static readonly ulong[] EpFileKeys = new ulong[8];
        static readonly ulong BlackToMoveKey;

        static Zobrist()
        {
            ulong x = 0x5041574E53544F52UL; // "PAWNSTOR"
            for (int p = 0; p < 12; p++)
                for (int s = 0; s < 64; s++)
                    PieceKeys[p, s] = SeededRandom.SplitMix64(ref x);
            for (int s = 0; s < 64; s++)
                for (int w = 1; w <= MaxWoundKey; w++)
                    WoundKeys[s, w] = SeededRandom.SplitMix64(ref x);
            for (int i = 0; i < 16; i++) CastlingKeys[i] = SeededRandom.SplitMix64(ref x);
            for (int i = 0; i < 8; i++) EpFileKeys[i] = SeededRandom.SplitMix64(ref x);
            BlackToMoveKey = SeededRandom.SplitMix64(ref x);
        }

        public static ulong Compute(Position pos)
        {
            ulong h = 0;
            for (int sq = 0; sq < 64; sq++)
            {
                Piece p = pos[sq];
                if (p.IsNone) continue;
                h ^= PieceKeys[(int)p.Side * 6 + (int)p.Type - 1, sq];
                if (p.Wounds > 0) h ^= WoundKeys[sq, p.Wounds];
            }
            h ^= CastlingKeys[(int)pos.Castling];
            if (pos.EpSquare >= 0) h ^= EpFileKeys[Squares.File(pos.EpSquare)];
            if (pos.SideToMove == Side.Black) h ^= BlackToMoveKey;
            return h;
        }
    }
}
