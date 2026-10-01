using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor.Localization;
using UnityEngine.Localization.Tables;

namespace PawnStorm.Game.Tests
{
    /// <summary>
    /// Catches "No translation found" before it reaches a build: every key the UI asks for must exist in the
    /// PawnStorm table with text in every locale. Keys built at runtime ("duel.result." + x) are not checked.
    /// </summary>
    public class LocalizationKeysTests
    {
        const string Root = "Assets/PawnStorm";

        static readonly Regex UxmlBinding = new Regex(@"<UnityEngine\.Localization\.LocalizedString\b[^>]*>");
        static readonly Regex Attr = new Regex(@"\b(table|entry)=""([^""]*)""");
        // A string literal shaped like a key: lower-case dotted segments, e.g. "settings.nickname".
        // A literal followed by "+" is only the start of a key built at runtime ("fail.tie_destroyed" + tail): not checked.
        static readonly Regex KeyLiteral = new Regex(@"(?<![\w@$])""([a-z][a-z0-9_]*(?:\.[a-z0-9_]+)+)""(?!\s*\+)");

        StringTableCollection _collection;
        HashSet<string> _keys;

        [OneTimeSetUp]
        public void LoadTable()
        {
            _collection = LocalizationEditorSettings.GetStringTableCollection(L.Table);
            Assert.IsNotNull(_collection, $"String table collection '{L.Table}' not found");
            _keys = new HashSet<string>(_collection.SharedData.Entries.Select(e => e.Key));
        }

        [Test]
        public void EveryUxmlBinding_PointsToExistingKey()
        {
            var problems = new List<string>();
            foreach (string file in Directory.GetFiles(Root, "*.uxml", SearchOption.AllDirectories))
            {
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                    foreach (Match tag in UxmlBinding.Matches(lines[i]))
                    {
                        var attrs = Attr.Matches(tag.Value).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
                        attrs.TryGetValue("table", out string table);
                        attrs.TryGetValue("entry", out string entry);
                        if (table != L.Table) problems.Add($"{file}:{i + 1} table '{table}'");
                        else if (!_keys.Contains(entry)) problems.Add($"{file}:{i + 1} '{entry}'");
                    }
            }
            Assert.IsEmpty(problems, "UXML bindings to missing keys:\n" + string.Join("\n", problems));
        }

        [Test]
        public void EveryKeyLiteralInCode_Exists()
        {
            // Only literals whose first segment is a table prefix count, so "strings.csv" and the like are skipped.
            var prefixes = new HashSet<string>(_keys.Select(k => k.Split('.')[0]));
            var problems = new List<string>();
            foreach (string dir in new[] { "Core", "Game" })
                foreach (string file in Directory.GetFiles(Path.Combine(Root, dir), "*.cs", SearchOption.AllDirectories))
                {
                    string[] lines = File.ReadAllLines(file);
                    for (int i = 0; i < lines.Length; i++)
                        foreach (Match m in KeyLiteral.Matches(lines[i]))
                        {
                            string key = m.Groups[1].Value;
                            if (key.EndsWith(".json") || key.EndsWith(".csv")) continue; // file names
                            if (prefixes.Contains(key.Split('.')[0]) && !_keys.Contains(key))
                                problems.Add($"{file}:{i + 1} '{key}'");
                        }
                }
            Assert.IsEmpty(problems, "Code uses missing keys:\n" + string.Join("\n", problems));
        }

        [Test]
        public void EveryKey_HasTextInEveryLocale()
        {
            var problems = new List<string>();
            foreach (StringTable table in _collection.StringTables)
                foreach (string key in _keys)
                    if (string.IsNullOrEmpty(table.GetEntry(key)?.Value))
                        problems.Add($"{table.LocaleIdentifier.Code}: '{key}'");
            Assert.IsEmpty(problems, "Keys without text:\n" + string.Join("\n", problems));
        }
    }
}
