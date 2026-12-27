using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MapMaker.Editor
{
    /// <summary>The favourites and the things that were used last, in a small text file next to the maps. A damaged file only costs the lines that are wrong.</summary>
    internal sealed class Kept
    {
        public const int MostRecent = 24;
        private const int MostStars = 1000, MostBytes = 256 * 1024;
        private readonly string _path;
        private readonly List<string> _recent = new();
        private readonly HashSet<string> _stars = new(StringComparer.Ordinal);

        /// <summary>What the player switched off or folded away.</summary>
        private readonly HashSet<string> _off = new(StringComparer.Ordinal);
        /// <summary>The names of the rooms over the 3D picture.</summary>
        public bool Names => !IsOff("names");
        public bool IsOff(string what) => _off.Contains(what);
        public void Switch(string what)
        {
            if (!_off.Remove(what)) _off.Add(what);
            Write();
        }

        /// <summary>The last one used comes first.</summary>
        public IReadOnlyList<string> Recent => _recent;
        public IReadOnlyCollection<string> Stars => _stars;
        public bool HasStar(string key) => _stars.Contains(key);

        public Kept(string path)
        {
            _path = path;
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length > MostBytes) return;
                foreach (string line in File.ReadLines(path))
                {
                    int space = line.IndexOf(' ');
                    string key = space < 0 ? "" : line[(space + 1)..].Trim();
                    if (key.Length is 0 or > 80 || key.Any(char.IsControl)) continue;
                    if (line.StartsWith("star ") && _stars.Count < MostStars) _stars.Add(key);
                    else if (line.StartsWith("off ") && _off.Count < 100) _off.Add(key);
                    else if (line.StartsWith("recent ") && _recent.Count < MostRecent && !_recent.Contains(key)) _recent.Add(key);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        public void Used(string key)
        {
            if (_recent.Count > 0 && _recent[0] == key) return;
            _recent.Remove(key);
            _recent.Insert(0, key);
            if (_recent.Count > MostRecent) _recent.RemoveAt(MostRecent);
            Write();
        }

        public void Star(string key)
        {
            if (!_stars.Remove(key) && _stars.Count < MostStars) _stars.Add(key);
            Write();
        }

        private void Write()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                File.WriteAllLines(_path + ".new", _stars.Select(k => "star " + k).Concat(_off.Select(k => "off " + k)).Concat(_recent.Select(k => "recent " + k)));
                File.Move(_path + ".new", _path, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // it's still remembered until the game stops
        }
    }
}
