using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// How maps were before: UserData/MapMaker/older/NAME/yyyyMMdd-HHmmss.json, in the time of this PC. Written each time a map is
    /// saved over an older one, and now and then while somebody works. The map's own file is only read here.
    /// </summary>
    public sealed class OlderMaps
    {
        /// <summary>Of each map. With more the one goes that is closest in time to the one before it, so that some old ones stay.</summary>
        public const int Most = 20;
        private const string Stamp = "yyyyMMdd-HHmmss";
        private readonly string _folder;

        public OlderMaps(string folder) => _folder = folder;

        public string FolderOf(string name) => Path.Combine(_folder, MapStore.FileName(name));

        /// <summary>From new to old.</summary>
        public List<DateTime> Of(string name)
        {
            string folder = FolderOf(name);
            if (!Directory.Exists(folder)) return new List<DateTime>();
            var all = new List<DateTime>();
            foreach (string file in Directory.GetFiles(folder, "*.json"))
                if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime at)) all.Add(at);
            all.Sort((a, b) => b.CompareTo(a));
            return all;
        }

        private string PathOf(string name, DateTime at) => Path.Combine(FolderOf(name), at.ToString(Stamp, CultureInfo.InvariantCulture) + ".json");

        /// <param name="text">The map as it is in a file.</param>
        /// <param name="at">When it was like that.</param>
        /// <returns>False when the newest one is the same already.</returns>
        public bool Keep(string name, string text, DateTime at)
        {
            List<DateTime> all = Of(name);
            if (all.Count > 0 && File.ReadAllText(PathOf(name, all[0])) == text) return false;
            Directory.CreateDirectory(FolderOf(name));
            string path = PathOf(name, at);
            File.WriteAllText(path + ".new", text);
            File.Move(path + ".new", path, true);
            Thin(name);
            return true;
        }

        /// <summary>What is in the map's file now, before something else is written there.</summary>
        public void KeepFileOf(MapStore maps, string name)
        {
            string path = Path.Combine(maps.Folder, MapStore.FileName(name) + ".json");
            if (File.Exists(path) && new FileInfo(path).Length <= MapFile.MaxBytes) Keep(name, File.ReadAllText(path), File.GetLastWriteTime(path));
        }

        private void Thin(string name)
        {
            List<DateTime> all = Of(name);
            while (all.Count > Most)
            {
                // Never the newest three, nor the oldest.
                int worst = Enumerable.Range(3, all.Count - 4).MinBy(n => all[n - 1] - all[n + 1]);
                File.Delete(PathOf(name, all[worst]));
                all.RemoveAt(worst);
            }
        }

        public MapData Load(string name, DateTime at)
        {
            string path = PathOf(name, at);
            if (!File.Exists(path)) throw new MapFileException("It isn't there any more");
            if (new FileInfo(path).Length > MapFile.MaxBytes) throw new MapFileException("The file is too big for a map");
            MapData map = MapFile.Read(File.ReadAllText(path));
            map.Name = MapFile.CleanName(name, "Map");
            return map;
        }

        /// <summary>They follow when the map gets another name; not into the folder of a map that was called so before.</summary>
        public void Rename(string from, string to)
        {
            if (Directory.Exists(FolderOf(from)) && !Directory.Exists(FolderOf(to))) Directory.Move(FolderOf(from), FolderOf(to));
        }
    }
}
