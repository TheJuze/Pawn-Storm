using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;

namespace PawnStorm.EditorTools
{
    /// <summary>
    /// (Re)builds the "PawnStorm" string table collection (locales en, ru) from the checked-in
    /// Assets/PawnStorm/Localization/strings.csv. Idempotent: safe to run again after editing the CSV.
    /// Menu: Pawn Storm ▸ Import Localization. Also run by Pawn Storm ▸ Setup Project Assets.
    /// </summary>
    public static class LocalizationSetup
    {
        const string CsvPath = "Assets/PawnStorm/Localization/strings.csv";
        const string CollectionName = "PawnStorm";
        const string TablesDir = "Assets/PawnStorm/Localization";
        static readonly (string code, string name)[] Locales = { ("en", "English"), ("ru", "Russian") };

        [MenuItem("Pawn Storm/Import Localization")]
        public static void Run()
        {
            if (!Directory.Exists(TablesDir)) Directory.CreateDirectory(TablesDir);

            var settings = LocalizationEditorSettings.ActiveLocalizationSettings;
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<LocalizationSettings>();
                AssetDatabase.CreateAsset(settings, "Assets/PawnStorm/Localization/LocalizationSettings.asset");
                LocalizationEditorSettings.ActiveLocalizationSettings = settings;
            }

            foreach (var (code, name) in Locales)
                EnsureLocale(code, name);
            List<Locale> locales = Locales.Select(l => LocalizationEditorSettings.GetLocales().First(x => x.Identifier.Code == l.code)).ToList();

            StringTableCollection collection = LocalizationEditorSettings.GetStringTableCollection(CollectionName)
                ?? LocalizationEditorSettings.CreateStringTableCollection(CollectionName, TablesDir, locales);

            foreach (Locale locale in locales)
                if (collection.GetTable(locale.Identifier) == null)
                    collection.AddNewTable(locale.Identifier);

            List<(string key, string en, string ru)> rows = ParseCsv(File.ReadAllText(CsvPath));
            var en = (StringTable)collection.GetTable(new LocaleIdentifier("en"));
            var ru = (StringTable)collection.GetTable(new LocaleIdentifier("ru"));

            foreach (var (key, enText, ruText) in rows)
            {
                if (collection.SharedData.GetId(key) < 0) collection.SharedData.AddKey(key);
                SetEntry(en, key, enText);
                SetEntry(ru, key, ruText);
            }

            EditorUtility.SetDirty(collection.SharedData);
            EditorUtility.SetDirty(en);
            EditorUtility.SetDirty(ru);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Pawn Storm] Localization: {rows.Count} keys × {Locales.Length} locales imported into '{CollectionName}'.");
        }

        static void SetEntry(StringTable table, string key, string text)
        {
            var entry = table.GetEntry(key) ?? table.AddEntry(key, text);
            entry.Value = text;
        }

        static void EnsureLocale(string code, string englishName)
        {
            if (LocalizationEditorSettings.GetLocales().Any(l => l.Identifier.Code == code)) return;
            var locale = Locale.CreateLocale(new LocaleIdentifier(code));
            locale.name = englishName;
            string path = $"{TablesDir}/Locale-{code}.asset";
            AssetDatabase.CreateAsset(locale, path);
            LocalizationEditorSettings.AddLocale(locale);
        }

        /// <summary>Minimal RFC4180 CSV parser: quoted fields, "" escapes, embedded newlines.</summary>
        static List<(string, string, string)> ParseCsv(string text)
        {
            var rows = new List<List<string>>();
            var field = new StringBuilder();
            var row = new List<string>();
            bool inQuotes = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else field.Append(c);
                }
                else if (c == '"') inQuotes = true;
                else if (c == ',') { row.Add(field.ToString()); field.Clear(); }
                else if (c == '\r') { }
                else if (c == '\n') { row.Add(field.ToString()); field.Clear(); rows.Add(row); row = new List<string>(); }
                else field.Append(c);
            }
            if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row); }

            var result = new List<(string, string, string)>();
            for (int i = 1; i < rows.Count; i++) // skip header
            {
                if (rows[i].Count < 3 || string.IsNullOrEmpty(rows[i][0])) continue;
                result.Add((rows[i][0], rows[i][1], rows[i][2]));
            }
            return result;
        }
    }
}
