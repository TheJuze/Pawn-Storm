using System.Collections.Generic;
using System.Globalization;

namespace PawnStorm.Core
{
    /// <summary>How the attack chance of one capture was computed. Shown before the duel and in move history.</summary>
    public sealed class DuelBreakdown
    {
        public PieceType AttackerType;
        public PieceType DefenderType;
        public int AttackerSquare;
        public int VictimSquare;

        /// <summary>a: attacker power after wounds (KingAttackPower for a king).</summary>
        public float AttackerBase;
        /// <summary>d: defender power after wounds.</summary>
        public float DefenderBase;
        /// <summary>Underdog bonus UnderdogK·(d − a) when a &lt; d.</summary>
        public float Underdog;
        /// <summary>Defender's mirror of the underdog bonus: DefenderUnderdogK·(a − d) when d &lt; a.</summary>
        public float DefenderUnderdog;
        public int SupportCount;
        /// <summary>Added to d, already capped.</summary>
        public float Support;
        public int PressureCount;
        /// <summary>Subtracted from D, already capped.</summary>
        public float Pressure;
        /// <summary>Each defender's helper and what it adds, before the rounding and the cap.</summary>
        public readonly List<(PieceType Type, float Share)> Supporters = new List<(PieceType, float)>();
        /// <summary>Each attacker's helper and what it takes off, before the rounding and the cap.</summary>
        public readonly List<(PieceType Type, float Share)> Pressers = new List<(PieceType, float)>();
        /// <summary>A = a + underdog.</summary>
        public float Attack;
        /// <summary>D, never below 0.</summary>
        public float Defense;
        /// <summary>(A + 1) / (A + D + 2) before the MinChance clamp.</summary>
        public float RawChance;
        /// <summary>Final attack success chance; 1 for an automatic success.</summary>
        public float Chance;
        /// <summary>MinChance of the rules it was computed with (mini-games apply the same floor).</summary>
        public float MinChance;
        /// <summary>No duel: the capture takes the checking piece (CheckEscapeRule.AutoSuccess) or duels are off.</summary>
        public bool IsAutoSuccess;

        public int ChancePercent => (int)System.Math.Round(Chance * 100f);

        /// <summary>
        /// Language-neutral debug text (logs, test messages):
        /// "Pawn 1 + underdog 4 → 5  |  Queen 9 + support 2 − pressure 1 → 10  |  attack 35%".
        /// </summary>
        public override string ToString()
        {
            if (IsAutoSuccess) return $"{PieceNames.En(AttackerType)} takes {PieceNames.En(DefenderType)} without a duel";

            string att = $"{PieceNames.En(AttackerType)} {F(AttackerBase)}";
            if (Underdog > 0f) att += $" + underdog {F(Underdog)}";
            att += $" → {F(Attack)}";

            string def = $"{PieceNames.En(DefenderType)} {F(DefenderBase)}";
            if (DefenderUnderdog > 0f) def += $" + resilience {F(DefenderUnderdog)}";
            if (Support > 0f) def += $" + support {F(Support)}";
            if (Pressure > 0f) def += $" − pressure {F(Pressure)}";
            def += $" → {F(Defense)}";

            return $"{att}  |  {def}  |  attack {ChancePercent}%";
        }

        static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>Piece names as translation keys: capitalised ("Queen"), inside a sentence ("queen"), and the object form (Russian needs a separate accusative).</summary>
    public static class PieceNames
    {
        public static Msg Name(PieceType t) => new Msg(t switch
        {
            PieceType.Pawn => "piece.pawn", PieceType.Knight => "piece.knight", PieceType.Bishop => "piece.bishop",
            PieceType.Rook => "piece.rook", PieceType.Queen => "piece.queen", _ => "piece.king"
        });

        public static Msg Lower(PieceType t) => new Msg(t switch
        {
            PieceType.Pawn => "piece.pawn.lower", PieceType.Knight => "piece.knight.lower", PieceType.Bishop => "piece.bishop.lower",
            PieceType.Rook => "piece.rook.lower", PieceType.Queen => "piece.queen.lower", _ => "piece.king.lower"
        });

        public static Msg Accusative(PieceType t) => new Msg(t switch
        {
            PieceType.Pawn => "piece.pawn.acc", PieceType.Knight => "piece.knight.acc", PieceType.Bishop => "piece.bishop.acc",
            PieceType.Rook => "piece.rook.acc", PieceType.Queen => "piece.queen.acc", _ => "piece.king.acc"
        });

        /// <summary>English name, for debug text only.</summary>
        public static string En(PieceType t) => t switch
        {
            PieceType.Pawn => "Pawn", PieceType.Knight => "Knight", PieceType.Bishop => "Bishop",
            PieceType.Rook => "Rook", PieceType.Queen => "Queen", PieceType.King => "King", _ => "?"
        };
    }
}
