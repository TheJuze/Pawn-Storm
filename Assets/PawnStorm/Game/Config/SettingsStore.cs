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
        public int version = 1;
        public RuleSet rules;
        public bool sound = true;
        public bool coordinates = true;
        public int timeControlIndex = 3;
        public int customMinutes = 7;
        public int customIncrement = 3;
        public int aiLevel = 2;
        /// <summary>0 = white, 1 = black, 2 = random.</summary>
        public int aiColor = 0;
        /// <summary>Locale identifier code ("ru", "en"); empty = detect from Application.systemLanguage.</summary>
        public string language = "";
        /// <summary>The first-launch welcome screen has been dismissed.</summary>
        public bool welcomeSeen = false;
        /// <summary>Settings show every tuning parameter, not only the release ones.</summary>
        public bool devMode = false;
    }

    public static class SettingsStore
    {
        public static string DefaultPath => Path.Combine(Application.persistentDataPath, "settings.json");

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
                JsonUtility.FromJsonOverwrite(File.ReadAllText(path), s);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Pawn Storm] Settings file is unreadable, using defaults: {e.Message}");
                s = new UserSettings { rules = defaultRules.Clone() };
            }
            s.rules = (s.rules ?? defaultRules.Clone()).Sanitize();
            return s;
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
