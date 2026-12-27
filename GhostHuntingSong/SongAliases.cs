using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace GhostHuntingSong
{
    /// <summary>
    /// Finds the song a viewer means, from aliases.json next to the songs, the words of the title, or the closest
    /// spelling. "caramel", "caramelldansen" and "carameldansen" all find "Caramelldansen".
    /// </summary>
    public static class SongAliases
    {
        private static readonly string FilePath = Path.Combine(SongLibrary.Folder, "aliases.json");
        private static DateTime _loadedStamp;
        private static Dictionary<string, string[]> _aliases = new();

        /// <summary>The exact title, or null when nothing is close enough.</summary>
        public static string Resolve(string input, string[] titles)
        {
            string wanted = Key(input);
            if (wanted == "" || titles.Length == 0) return null;

            // Every name a song goes by: its title, its aliases, and the parts of "Song - Artist".
            var names = new List<(string Name, string Title)>();
            foreach (string title in titles)
            {
                names.Add((Key(title), title));
                foreach (string part in title.Split(" - ")) names.Add((Key(part), title));
                foreach (string alias in AliasesOf(title)) names.Add((Key(alias), title));
            }
            names.RemoveAll(n => n.Name == "");

            var exact = names.FirstOrDefault(n => n.Name == wanted);
            if (exact.Title != null) return exact.Title;
            if (wanted.Length >= 3)
            {
                // "carame" or "slipkno": the start of a name, if only one song has it.
                string[] starts = names.Where(n => n.Name.StartsWith(wanted)).Select(n => n.Title).Distinct().ToArray();
                if (starts.Length == 1) return starts[0];
            }

            // Misspelled: the fewest letters different, allowed one per four letters.
            var best = names.Select(n => (n.Title, Distance: Distance(wanted, n.Name), n.Name)).OrderBy(n => n.Distance).First();
            return best.Distance <= Math.Max(1, Math.Min(wanted.Length, best.Name.Length) / 4) ? best.Title : null;
        }

        public static string[] AliasesOf(string title)
        {
            Reload();
            return _aliases.FirstOrDefault(a => string.Equals(a.Key, title, StringComparison.OrdinalIgnoreCase)).Value ?? Array.Empty<string>();
        }

        private static void Reload()
        {
            try
            {
                DateTime stamp = File.Exists(FilePath) ? File.GetLastWriteTimeUtc(FilePath) : DateTime.MinValue;
                if (stamp == _loadedStamp) return;
                _loadedStamp = stamp;
                _aliases = stamp == DateTime.MinValue ? new() : JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(FilePath)) ?? new();
            }
            catch (Exception ex)
            {
                _aliases = new(); // a broken file only means no aliases
                ModLog.Error($"Could not read {FilePath}, so !huntmusic only knows the song titles: {ex.Message}");
            }
        }

        /// <summary>Only letters and digits, lower case: "Nell's Diner!" becomes "nellsdiner".</summary>
        private static string Key(string text)
        {
            var key = new StringBuilder();
            foreach (char c in (text ?? "").ToLowerInvariant())
                if (char.IsLetterOrDigit(c)) key.Append(c);
            return key.ToString();
        }

        /// <summary>How many letters must change, be added or removed to go from one word to the other.</summary>
        private static int Distance(string a, string b)
        {
            var previous = new int[b.Length + 1];
            var current = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) previous[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                current[0] = i;
                for (int j = 1; j <= b.Length; j++)
                    current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                (previous, current) = (current, previous);
            }
            return previous[b.Length];
        }
    }
}
