using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>The maps and own rooms on this PC: one small text file each.</summary>
    public sealed class MapStore
    {
        private readonly string _folder;
        public string Folder => _folder;

        public MapStore(string folder) => _folder = folder;

        public List<string> Names()
        {
            if (!Directory.Exists(_folder)) return new List<string>();
            return new DirectoryInfo(_folder).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Select(f => Path.GetFileNameWithoutExtension(f.Name)).ToList();
        }

        public bool Exists(string name) => File.Exists(PathOf(name));

        public DateTime ChangedAt(string name) => File.GetLastWriteTimeUtc(PathOf(name));

        /// <summary>Written beside the old file first, so a crash while saving never costs the map.</summary>
        public void Save(MapData map)
        {
            Directory.CreateDirectory(_folder);
            string path = PathOf(map.Name), fresh = path + ".new";
            File.WriteAllText(fresh, MapFile.Write(map));
            File.Move(fresh, path, true);
        }

        public MapData Load(string name)
        {
            string path = PathOf(name);
            if (!File.Exists(path)) throw new MapFileException($"\"{name}\" isn't there any more");
            if (new FileInfo(path).Length > MapFile.MaxBytes) throw new MapFileException("The file is too big for a map");
            MapData map = MapFile.Read(File.ReadAllText(path));
            map.Name = MapFile.CleanName(name, "Map"); // the file's name is what the player sees and may have changed
            return map;
        }

        /// <summary>The file gets the new name; never over another map.</summary>
        public void Rename(string from, string to)
        {
            if (Exists(to) && !string.Equals(FileName(from), FileName(to), StringComparison.OrdinalIgnoreCase)) throw new MapFileException($"There is already a map \"{to}\"");
            File.Move(PathOf(from), PathOf(to));
        }

        /// <summary>Not really deleted: moved to the folder "removed", so a wrong click can be undone by hand.</summary>
        public void Remove(string name)
        {
            string path = PathOf(name);
            if (!File.Exists(path)) return;
            string bin = Path.Combine(_folder, "removed");
            Directory.CreateDirectory(bin);
            File.Move(path, Path.Combine(bin, $"{Path.GetFileNameWithoutExtension(path)} {DateTime.Now:yyyyMMdd-HHmmss}.json"), true);
        }

        /// <returns>The name, with a number behind it when there is already a map called so.</returns>
        public string FreeName(string name)
        {
            string free = name;
            for (int n = 2; Exists(free); n++)
            {
                string end = $" ({n})";
                free = name[..Math.Min(name.Length, MapFile.MaxName - end.Length)] + end;
            }
            return free;
        }

        /// <summary>Really gone: only for a copy that isn't needed any more.</summary>
        public void Delete(string name) => File.Delete(PathOf(name));

        private string PathOf(string name) => Path.Combine(_folder, FileName(name) + ".json");

        public static string FileName(string name)
        {
            char[] bad = Path.GetInvalidFileNameChars();
            string clean = new string(MapFile.CleanName(name, "Map").Select(c => bad.Contains(c) || c == '.' ? '_' : c).ToArray()).Trim();
            // Windows keeps these names for itself.
            return clean.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" || (clean.Length == 4 && (clean.ToUpperInvariant().StartsWith("COM") || clean.ToUpperInvariant().StartsWith("LPT"))) ? "_" + clean : clean;
        }
    }
}
