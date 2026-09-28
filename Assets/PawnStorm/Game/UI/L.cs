using System.Collections;
using PawnStorm.Core;
using UnityEngine.Localization.Settings;

namespace PawnStorm.Game
{
    /// <summary>
    /// Localized text lookup against the "PawnStorm" string table. <see cref="Load"/> must finish before any
    /// <see cref="T(string,object[])"/> call, and again after every locale change (the database drops its tables
    /// on a locale switch). Loading is async-only: WebGL does not allow WaitForCompletion on Addressables.
    /// </summary>
    public static class L
    {
        public const string Table = "PawnStorm";

        /// <summary>Waits for Localization to initialize and the table of the selected locale to load.</summary>
        public static IEnumerator Load()
        {
            yield return LocalizationSettings.InitializationOperation;
            yield return LocalizationSettings.StringDatabase.GetTableAsync(Table);
        }

        /// <summary>Looks up <paramref name="key"/> in the current locale, formatting Smart String {0}, {1}… args.</summary>
        public static string T(string key, params object[] args) => Resolve(key, args);

        /// <summary>Resolves a Core <see cref="Msg"/>; nested Msg arguments are resolved first.</summary>
        public static string T(Msg m) => m == null ? "" : Resolve(m.Key, m.Args);

        static string Resolve(string key, object[] args)
        {
            if (string.IsNullOrEmpty(key)) return "";
            object[] resolved = args;
            if (args != null && args.Length > 0)
            {
                resolved = new object[args.Length];
                for (int i = 0; i < args.Length; i++)
                    resolved[i] = args[i] is Msg nested ? (object)T(nested) : args[i];
            }
            string s = LocalizationSettings.StringDatabase.GetLocalizedString(Table, key, arguments: resolved);
            return string.IsNullOrEmpty(s) ? key : s;
        }
    }
}
