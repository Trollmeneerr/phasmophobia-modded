using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using MelonLoader;
using UnityEngine;

namespace GhostHuntingSong
{
    /// <summary>The lights of one song, from lights.json in the songs folder. ADD-A-SONG.md there explains the format.</summary>
    public sealed class SongColors
    {
        private static readonly Color Default = new(0.55f, 0.35f, 1f);

        public bool Rainbow { get; private set; }
        public Color[] Colors { get; private set; } = { Default };

        public override string ToString() => Rainbow ? "rainbow" : $"{Colors.Length} flashing colour(s)";

        public static SongColors Load(string title)
        {
            string file = Path.Combine(SongLibrary.Folder, "lights.json");
            try
            {
                if (File.Exists(file))
                {
                    var options = new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
                    var songs = JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(file), options);
                    string[] colors = songs.FirstOrDefault(s => string.Equals(s.Key, title, StringComparison.OrdinalIgnoreCase)).Value;
                    if (colors is { Length: > 0 })
                        return colors[0] == "rainbow" ? new SongColors { Rainbow = true } : new SongColors { Colors = colors.Select(Parse).ToArray() };
                }
                ModLog.Msg($"'{title}' has no colours in lights.json, so it gets purple lights.");
            }
            catch (Exception ex)
            {
                ModLog.Error($"Could not read the colours of '{title}' from {file}: {ex.Message}");
            }
            return new SongColors();
        }

        private static Color Parse(string hex)
        {
            int value = int.Parse(hex.TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return new Color((value >> 16 & 255) / 255f, (value >> 8 & 255) / 255f, (value & 255) / 255f);
        }
    }
}
