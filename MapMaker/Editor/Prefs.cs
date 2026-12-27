using System;
using System.Globalization;
using System.IO;
using MapMaker.Data;
using ModShared;

namespace MapMaker.Editor
{
    /// <summary>What the second split button of the tool bar can take.</summary>
    internal enum Placeable { Closet, Breaker, Switch, HidingSpot, Barrier }

    /// <summary>Where the panels of the editor are.</summary>
    internal enum PanelLayout { Usual, TallSettings, TallBoth, SettingsLeft }

    /// <summary>What the player chose in the settings of the editor, in a small text file next to the maps. A damaged file only costs the lines that are wrong.</summary>
    internal sealed class Prefs
    {
        public const int LeastCards = 70, MostCards = 170, LeastSize = 75, MostSize = 150;
        private const int MostBytes = 64 * 1024;
        private readonly string _path;
        private int _cards = 100, _size = 100;
        private bool _expert;
        private PanelLayout _panels;
        private WallKind _opening = WallKind.Door;
        private Placeable _place;

        /// <summary>All settings of the chosen thing, or only the usual ones.</summary>
        public bool Expert { get => _expert; set { if (value != _expert) { _expert = value; Write(); } } }
        public PanelLayout Panels { get => _panels; set { if (value != _panels && Enum.IsDefined(value)) { _panels = value; Write(); } } }

        /// <summary>What the two split buttons of the tool bar take: what was used last.</summary>
        public WallKind Opening { get => _opening; set { if (value != _opening && IsOpening(value)) { _opening = value; Write(); } } }
        public Placeable Place { get => _place; set { if (value != _place && Enum.IsDefined(value)) { _place = value; Write(); } } }
        private static bool IsOpening(WallKind kind) => kind is WallKind.Door or WallKind.Passage or WallKind.Window or WallKind.Open;

        /// <summary>By its number in <see cref="Editor.Theme.All"/>. One choice with the launcher and the other mods, so it isn't in the editor's own file.</summary>
        public int Theme
        {
            get => Math.Max(0, Array.IndexOf(ModTheme.Ids, ModTheme.Id));
            set
            {
                string id = ModTheme.Ids[Math.Clamp(value, 0, ModTheme.Ids.Length - 1)];
                if (id == ModTheme.Id) return;
                try { ModTheme.Set(id); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // it's still remembered until the game stops
            }
        }
        /// <summary>The cards of the asset browser, in percent.</summary>
        public int Cards { get => _cards; set { if (value != _cards) { _cards = Math.Clamp(value, LeastCards, MostCards); Write(); } } }
        /// <summary>The whole editor, in percent.</summary>
        public int Size { get => _size; set { if (value != _size) { _size = Math.Clamp(value, LeastSize, MostSize); Write(); } } }

        public Prefs(string path)
        {
            _path = path;
            try
            {
                // A new player starts with the usual settings only; who was here before keeps all of them.
                _expert = File.Exists(path);
                if (!_expert || new FileInfo(path).Length > MostBytes) return;
                foreach (string line in File.ReadLines(path))
                {
                    int space = line.IndexOf(' ');
                    if (space < 0) continue;
                    string value = line[(space + 1)..].Trim();
                    switch (line[..space])
                    {
                        case "cards": Take(value, LeastCards, MostCards, ref _cards); break;
                        case "size": Take(value, LeastSize, MostSize, ref _size); break;
                        case "expert": _expert = value != "no"; break;
                        case "opening": if (Named(value, out WallKind kind) && IsOpening(kind)) _opening = kind; break;
                        case "place": if (Named(value, out Placeable what)) _place = what; break;
                        case "panels": if (Enum.TryParse(value, out PanelLayout at) && Enum.IsDefined(at)) _panels = at; break;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        /// <summary>Only by its name: a number in a damaged file means nothing.</summary>
        private static bool Named<T>(string text, out T value) where T : struct, Enum => Enum.TryParse(text, out value) && value.ToString() == text;

        private static void Take(string text, int least, int most, ref int into)
        {
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value >= least && value <= most) into = value;
        }

        private void Write()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                File.WriteAllLines(_path + ".new", new[] { FormattableString.Invariant($"cards {_cards}"), FormattableString.Invariant($"size {_size}"),
                    "expert " + (_expert ? "yes" : "no"), "panels " + _panels, "opening " + _opening, "place " + _place });
                File.Move(_path + ".new", _path, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // it's still remembered until the game stops
        }
    }
}
