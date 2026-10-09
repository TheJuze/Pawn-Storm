using System;

namespace PawnStorm.Core
{
    public enum SupportMode { Flat, Proportional }

    public enum FailedAttackOutcome { WinnerTakesSquare, Bounce, AttackerDies, Wounded }

    /// <summary>
    /// What a capture may risk if its duel fails. LoseOnCheck (default): anything, but a failure that leaves the
    /// attacker's king in check loses the game at once (the UI asks for confirmation). ForbidCheck: a failure must not
    /// even check the attacker. WarnMate: anything, but the UI asks for confirmation when a failure could checkmate the
    /// attacker. Allow: anything, no warning.
    /// </summary>
    public enum RiskyCapturePolicy { WarnMate = 0, Allow = 1, ForbidCheck = 2, LoseOnCheck = 3 }

    public enum CheckEscapeRule { AutoSuccess, MustMoveAgain }

    public enum MiniGameMode { Specific, RandomEachDuel }

    public enum ClockDuringDuel { Paused, ActorPays }

    public enum TakebackDuelPolicy { ReplayRecorded, ForbidAfterDuel, Reroll }

    /// <summary>
    /// Every tunable rule of Pawn Storm. Plain serializable fields so both Unity's JsonUtility
    /// (user settings, RulesConfig asset) and the tests can use it. Defaults = the standard "Chanchess" preset.
    /// </summary>
    [Serializable]
    public sealed class RuleSet
    {
        public float PawnPower = 1f;
        public float KnightPower = 3f;
        public float BishopPower = 3f;
        public float RookPower = 5f;
        public float QueenPower = 9f;
        public float KingAttackPower = 4f;

        /// <summary>A weaker attacker's bonus: UnderdogK·(d − a) added to its power when a &lt; d.</summary>
        public float UnderdogK = 0.5f;
        /// <summary>The defender's mirror of UnderdogK: DefenderUnderdogK·(a − d) added to its power when d &lt; a.</summary>
        public float DefenderUnderdogK = 0.5f;
        public float DefenderSupportPerPiece = 1f;
        public float DefenderSupportCap = 3f;
        public float PressurePerPiece = 1f;
        public float PressureCap = 3f;
        /// <summary>Proportional (default): every extra defender or attacker adds SupportFactor × its base power, the sum rounded down.</summary>
        public SupportMode SupportMode = SupportMode.Proportional;
        public float SupportFactor = 0.5f;
        public bool IgnorePinsForSupport = true;
        public float MinChance = 0.05f;

        public FailedAttackOutcome FailedAttackOutcome = FailedAttackOutcome.WinnerTakesSquare;
        public RiskyCapturePolicy RiskyCapturePolicy = RiskyCapturePolicy.LoseOnCheck;
        public CheckEscapeRule CheckEscapeRule = CheckEscapeRule.AutoSuccess;

        public MiniGameMode MiniGameMode = MiniGameMode.Specific;
        public string MiniGameId = "instant";
        /// <summary>Hide-and-seek: a human defender's hiding spots are placed automatically instead of picked.</summary>
        public bool HideSeekAutoPlaceForHuman = false;
        /// <summary>Normal length of the main duel animation (the dice roll), seconds.</summary>
        public const float DefaultDuelAnimation = 1.2f;
        /// <summary>
        /// Length of the main duel animation (the dice roll), 0 = instant … 2 s; every other duel animation and pause
        /// scales with it.
        /// </summary>
        public float DuelAnimationSeconds = DefaultDuelAnimation;
        /// <summary>A human attacker's duel starts by itself after <see cref="DuelAutoStartPause"/> instead of waiting for the button.</summary>
        public bool DuelAutoStart = false;
        /// <summary>Seconds before an auto-started duel begins (time to withdraw), 0 … 2.</summary>
        public float DuelAutoStartPause = 0.6f;

        public ClockDuringDuel ClockDuringDuel = ClockDuringDuel.Paused;
        public TakebackDuelPolicy TakebackDuelPolicy = TakebackDuelPolicy.ReplayRecorded;
        /// <summary>Takebacks allowed per game against the AI; negative = unlimited.</summary>
        public int TakebackLimitVsAI = -1;
        public bool MaterialCountsWounds = false;

        /// <summary>Off = classic chess: every capture succeeds with no duel (perft, debugging).</summary>
        public bool DuelsEnabled = true;

        /// <summary>Can a duel end in a tie that kills both pieces (the dice mini-game may be played)?</summary>
        public bool DrawsPossible => DuelsEnabled && (MiniGameMode == MiniGameMode.RandomEachDuel || MiniGameId == InstantResolver.IdValue);

        public RuleSet Clone() => (RuleSet)MemberwiseClone();

        /// <summary>Clamps every value into a sane range (user input, old or hand-edited settings files).</summary>
        public RuleSet Sanitize()
        {
            PawnPower = Clamp(PawnPower, 0.1f, 100f);
            KnightPower = Clamp(KnightPower, 0.1f, 100f);
            BishopPower = Clamp(BishopPower, 0.1f, 100f);
            RookPower = Clamp(RookPower, 0.1f, 100f);
            QueenPower = Clamp(QueenPower, 0.1f, 100f);
            KingAttackPower = Clamp(KingAttackPower, 0.1f, 100f);
            UnderdogK = Clamp(UnderdogK, 0f, 1f);
            DefenderUnderdogK = Clamp(DefenderUnderdogK, 0f, 1f);
            DefenderSupportPerPiece = Clamp(DefenderSupportPerPiece, 0f, 100f);
            DefenderSupportCap = Clamp(DefenderSupportCap, 0f, 100f);
            PressurePerPiece = Clamp(PressurePerPiece, 0f, 100f);
            PressureCap = Clamp(PressureCap, 0f, 100f);
            SupportFactor = Clamp(SupportFactor, 0f, 10f);
            MinChance = Clamp(MinChance, 0f, 0.49f);
            DuelAnimationSeconds = Clamp(DuelAnimationSeconds, 0f, 2f);
            DuelAutoStartPause = Clamp(DuelAutoStartPause, 0f, 2f);
            if (string.IsNullOrEmpty(MiniGameId)) MiniGameId = InstantResolver.IdValue;
            if (TakebackLimitVsAI < -1) TakebackLimitVsAI = -1;
            SupportMode = Defined(SupportMode, SupportMode.Proportional);
            FailedAttackOutcome = Defined(FailedAttackOutcome, FailedAttackOutcome.WinnerTakesSquare);
            RiskyCapturePolicy = Defined(RiskyCapturePolicy, RiskyCapturePolicy.LoseOnCheck);
            CheckEscapeRule = Defined(CheckEscapeRule, CheckEscapeRule.AutoSuccess);
            MiniGameMode = Defined(MiniGameMode, MiniGameMode.Specific);
            ClockDuringDuel = Defined(ClockDuringDuel, ClockDuringDuel.Paused);
            TakebackDuelPolicy = Defined(TakebackDuelPolicy, TakebackDuelPolicy.ReplayRecorded);
            return this;
        }

        static float Clamp(float v, float min, float max) => float.IsNaN(v) ? min : Math.Min(max, Math.Max(min, v));
        static T Defined<T>(T value, T fallback) where T : struct, Enum => Enum.IsDefined(typeof(T), value) ? value : fallback;

        public float BasePower(PieceType t) => t switch
        {
            PieceType.Pawn => PawnPower,
            PieceType.Knight => KnightPower,
            PieceType.Bishop => BishopPower,
            PieceType.Rook => RookPower,
            PieceType.Queen => QueenPower,
            PieceType.King => KingAttackPower,
            _ => 0f
        };

        /// <summary>Duel power of a piece after wounds. Wounds are only ever applied while power stays at least 1.</summary>
        public float Power(Piece p) => BasePower(p.Type) - p.Wounds;

        /// <summary>True if one more wound would still leave the piece at power 1 or more.</summary>
        public bool CanWound(Piece p) => p.Type != PieceType.King && Power(p) - 1f >= 1f;
    }

    /// <summary>Stable preset ids (never persisted, never shown as-is — the UI shows <see cref="NameKey"/>).</summary>
    public static class RulePresets
    {
        public const string PawnStormName = "pawnstorm";
        public const string ClassicPlusName = "classic_plus";
        public const string HardName = "hard";
        public const string ChaosName = "chaos";

        public static readonly string[] Names = { PawnStormName, ClassicPlusName, HardName, ChaosName };

        /// <summary>Translation key for a preset id, e.g. "preset.classic_plus".</summary>
        public static string NameKey(string id) => "preset." + id;

        public static RuleSet PawnStorm() => new RuleSet();

        public static RuleSet ClassicPlus()
        {
            var r = new RuleSet();
            r.FailedAttackOutcome = FailedAttackOutcome.Bounce;
            return r;
        }

        public static RuleSet Hard()
        {
            var r = new RuleSet();
            r.FailedAttackOutcome = FailedAttackOutcome.AttackerDies;
            r.CheckEscapeRule = CheckEscapeRule.MustMoveAgain;
            return r;
        }

        public static RuleSet Chaos()
        {
            var r = new RuleSet();
            r.UnderdogK = 1f;
            r.MiniGameMode = MiniGameMode.RandomEachDuel;
            return r;
        }

        public static RuleSet ByName(string name) => name switch
        {
            ClassicPlusName => ClassicPlus(),
            HardName => Hard(),
            ChaosName => Chaos(),
            _ => PawnStorm()
        };
    }
}
