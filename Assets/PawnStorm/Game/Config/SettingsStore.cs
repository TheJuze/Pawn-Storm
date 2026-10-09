using System;
using System.IO;
using PawnStorm.Core;
using UnityEngine;

namespace PawnStorm.Game
{
    /// <summary>User preferences saved as JSON in Application.persistentDataPath.</summary>
    [Serializable]
    public sealed class UserSettings
    {
        /// <summary>File format version, see <see cref="SettingsStore.CurrentVersion"/>.</summary>
        public int version = SettingsStore.CurrentVersion;
        public RuleSet rules;
        public bool sound = true;
        public bool coordinates = true;
        public int timeControlIndex = 3;
        /// <summary>Custom time control: base time and increment, seconds (the chips of TimeControl.CustomBaseSeconds / CustomIncrements).</summary>
        public int customSeconds = 600;
        public int customIncrement = 3;
        public int aiLevel = 2;
        /// <summary>0 = white, 1 = black, 2 = random.</summary>
        public int aiColor = 0;
        /// <summary>The game options window's last rules choice: classic chess (no duels) instead of Chanchess.</summary>
        public bool classicChess = false;
        /// <summary>Locale identifier code ("ru", "en"); empty = detect from Application.systemLanguage.</summary>
        public string language = "";
        /// <summary>The first-launch welcome screen has been dismissed.</summary>
        public bool welcomeSeen = false;
        /// <summary>Settings show every tuning parameter, not only the release ones.</summary>
        public bool devMode = false;
        /// <summary>The player's name (player panel, duel statistics); empty = the localized default "Player".</summary>
        public string nickname = "";
        /// <summary>The second player's name in a game on one device; empty = "Player 2".</summary>
        public string nickname2 = "";
    }

    public static class SettingsStore
    {
        /// <summary>2: support default became half base power, rounded down. 3: risky captures forbidden by default (ForbidCheck).
        /// 4: a failed capture that leaves the attacker in check loses the game by default (LoseOnCheck).</summary>
        public const int CurrentVersion = 4;

        public static string DefaultPath => Path.Combine(Application.persistentDataPath, "settings.json");

        /// <summary>The product name before the game became Chanchess; persistentDataPath ends with it.</summary>
        public const string OldProductFolder = "Pawnstorm";

        /// <summary>
        /// The data folder is named after the product, so after the rename a missing settings file is copied from the
        /// old product's sibling folder (…/Company/Pawnstorm/settings.json), if there is one. The old file is kept.
        /// </summary>
        public static void CopyFromOldProductFolder(string path)
        {
            try
            {
                if (File.Exists(path)) return;
                string dir = Path.GetDirectoryName(path);
                string company = Path.GetDirectoryName(dir);
                if (string.IsNullOrEmpty(company)) return;
                string old = Path.Combine(company, OldProductFolder, Path.GetFileName(path));
                if (!File.Exists(old)) return;
                Directory.CreateDirectory(dir);
                File.Copy(old, path);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Pawn Storm] Could not copy the old settings: {e.Message}");
            }
        }

        /// <summary>
        /// Loads settings; missing file → defaults. Fields absent from an older file keep their defaults,
        /// out-of-range values are clamped, a corrupt file is reported and replaced by defaults.
        /// </summary>
        public static UserSettings Load(string path, RuleSet defaultRules)
        {
            var s = new UserSettings { rules = defaultRules.Clone() };
            if (!File.Exists(path)) return s;
            try
            {
                string json = File.ReadAllText(path);
                JsonUtility.FromJsonOverwrite(json, s);
                MigrateLegacy(json, s);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Pawn Storm] Settings file is unreadable, using defaults: {e.Message}");
                s = new UserSettings { rules = defaultRules.Clone() };
            }
            s.rules = (s.rules ?? defaultRules.Clone()).Sanitize();
            s.nickname = Name(s.nickname);
            s.nickname2 = Name(s.nickname2);
            return s;
        }

        /// <summary>Longest nickname (the settings field allows the same).</summary>
        public const int NicknameLength = 20;

        static string Name(string n)
        {
            n = (n ?? "").Trim();
            return n.Length > NicknameLength ? n.Substring(0, NicknameLength) : n;
        }

        [Serializable] sealed class LegacyFile { public LegacyRules rules; public int customMinutes; }
        [Serializable] sealed class LegacyRules { public bool AnimationsFast; }

        /// <summary>
        /// Older files: customMinutes (whole minutes) → customSeconds; AnimationsFast (bool, ×0.35 durations) →
        /// DuelAnimationSeconds 0.42; before version 2 the untouched support default (flat, factor 0.25) → the new
        /// default (proportional, factor 0.5).
        /// </summary>
        static void MigrateLegacy(string json, UserSettings s)
        {
            if (!json.Contains("\"customSeconds\"") && json.Contains("\"customMinutes\""))
            {
                int minutes = JsonUtility.FromJson<LegacyFile>(json).customMinutes;
                if (minutes > 0) s.customSeconds = minutes * 60;
            }
            if (s.rules == null) return;
            RuleSet r = s.rules;
            if (s.version < 2 && r.SupportMode == SupportMode.Flat && Mathf.Approximately(r.SupportFactor, 0.25f)
                && Mathf.Approximately(r.DefenderSupportPerPiece, 1f) && Mathf.Approximately(r.PressurePerPiece, 1f))
            {
                var fresh = new RuleSet();
                s.rules.SupportMode = fresh.SupportMode;
                s.rules.SupportFactor = fresh.SupportFactor;
            }
            // Before version 3 WarnMate was the default, so a saved WarnMate is the old default: move it to the strict rule.
            if (s.version < 3 && r.RiskyCapturePolicy == RiskyCapturePolicy.WarnMate) r.RiskyCapturePolicy = RiskyCapturePolicy.ForbidCheck;
            // Before version 4 ForbidCheck was the default (other choices only in developer mode): move it to LoseOnCheck.
            if (s.version < 4 && r.RiskyCapturePolicy == RiskyCapturePolicy.ForbidCheck) r.RiskyCapturePolicy = RiskyCapturePolicy.LoseOnCheck;
            s.version = CurrentVersion;
            if (json.Contains("\"DuelAnimationSeconds\"")) return;
            LegacyRules old = JsonUtility.FromJson<LegacyFile>(json)?.rules;
            if (old != null && old.AnimationsFast) s.rules.DuelAnimationSeconds = 0.35f * RuleSet.DefaultDuelAnimation;
        }

        public static void Save(string path, UserSettings s)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonUtility.ToJson(s, true));
            // Atomic swap: at every moment either the old or the new complete file exists.
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
    }
}
