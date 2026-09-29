using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PawnStorm.Core;
using UnityEngine;

namespace PawnStorm.Game
{
    /// <summary>A saved game in the history list: its file and its PGN tags (the moves are read when it is opened).</summary>
    public sealed class HistoryEntry
    {
        public string Path;
        public PgnGame Header;
    }

    /// <summary>
    /// Local game history: one PGN file per finished game in a folder under Application.persistentDataPath (in a
    /// browser, Unity keeps that folder in IndexedDB). Newest first; only the last <see cref="Limit"/> games are kept.
    /// </summary>
    public sealed class GameHistoryStore
    {
        public const int Limit = 100;

        readonly string _dir;

        public GameHistoryStore(string dir) => _dir = dir;

        public static string DefaultDir => Path.Combine(Application.persistentDataPath, "games");

        /// <summary>Writes the game and drops the oldest games over the limit. Failures are logged, not thrown.</summary>
        public void Save(string pgn, DateTime playedAt)
        {
            try
            {
                Directory.CreateDirectory(_dir);
                // Sortable by name: the end time with milliseconds.
                File.WriteAllText(Path.Combine(_dir, playedAt.ToString("yyyyMMdd_HHmmss_fff") + ".pgn"), pgn);
                foreach (string old in Files().Skip(Limit)) File.Delete(old);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Pawn Storm] Could not save the game to the history: {e.Message}");
            }
        }

        /// <summary>Saved games, newest first, with their tags only. Unreadable files are skipped.</summary>
        public List<HistoryEntry> List()
        {
            var list = new List<HistoryEntry>();
            foreach (string file in Files())
            {
                try { list.Add(new HistoryEntry { Path = file, Header = PgnReader.ReadHeader(File.ReadAllText(file)) }); }
                catch (Exception e) { Debug.LogWarning($"[Pawn Storm] Skipping unreadable history file {Path.GetFileName(file)}: {e.Message}"); }
            }
            return list;
        }

        /// <summary>The whole game of <paramref name="entry"/>; throws <see cref="FormatException"/> for a damaged file.</summary>
        public PgnGame Load(HistoryEntry entry) => PgnReader.Read(File.ReadAllText(entry.Path));

        /// <summary>History files, newest first (the names sort by time).</summary>
        IEnumerable<string> Files() =>
            Directory.Exists(_dir) ? Directory.GetFiles(_dir, "*.pgn").OrderByDescending(Path.GetFileName, StringComparer.Ordinal) : Enumerable.Empty<string>();
    }
}
