using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MapMaker.Data;
using ModShared;

namespace MapMaker.Editor
{
    /// <summary>What the tool bar can put on the mouse, beside doors and other openings.</summary>
    internal enum Placeable { Closet, Breaker, Switch, HidingSpot, Barrier, Stairs }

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
        private bool _manyButtons;

        /// <summary>All settings of the chosen thing, or only the usual ones.</summary>
        public bool Expert { get => _expert; set { if (value != _expert) { _expert = value; Write(); } } }
        public PanelLayout Panels { get => _panels; set { if (value != _panels && Enum.IsDefined(value)) { _panels = value; Write(); } } }

        /// <summary>The old tool bar, with a button for everything, instead of the one with menus.</summary>
        public bool ManyButtons { get => _manyButtons; set { if (value != _manyButtons) { _manyButtons = value; Write(); } } }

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

        public const int MostColours = 10;
        private readonly List<string> _colours = new();
        /// <summary>Own colours, the one that was mixed last first.</summary>
        public IReadOnlyList<string> Colours => _colours;
        public void AddColour(string colour)
        {
            if (!Paints.IsOwn(colour) || _colours.Count > 0 && _colours[0] == colour) return;
            _colours.Remove(colour);
            _colours.Insert(0, colour);
            if (_colours.Count > MostColours) _colours.RemoveAt(MostColours);
            Write();
        }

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
                        case "toolbar": _manyButtons = value == "old"; break;
                        case "colours":
                            foreach (string colour in value.Split(' ')) if (_colours.Count < MostColours && Paints.Clean(colour) is { } clean && Paints.IsOwn(clean) && !_colours.Contains(clean)) _colours.Add(clean);
                            break;
                        case "panels": if (Enum.TryParse(value, out PanelLayout at) && Enum.IsDefined(at)) _panels = at; break;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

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
                    "expert " + (_expert ? "yes" : "no"), "panels " + _panels, "toolbar " + (_manyButtons ? "old" : "new"), "colours " + string.Join(' ', _colours) });
                File.Move(_path + ".new", _path, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // it's still remembered until the game stops
        }
    }
}
