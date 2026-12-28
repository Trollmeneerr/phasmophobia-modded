using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// The maps and own rooms on this PC: one small text file each, NAME.json. Maps have a folder of their own instead: NAME/map.json,
    /// with the player's pictures beside it (<see cref="MapPhotos"/>). A map from before that is moved into one when the list is read.
    /// </summary>
    public sealed class MapStore
    {
        private const string MapName = "map.json", Bin = "removed";
        private readonly string _folder;
        private readonly bool _folders;
        private readonly object _moving = new();
        public string Folder => _folder;
        /// <summary>Told about a map that couldn't be moved into its folder; it keeps working from its old file.</summary>
        public Action<string> Warn { get; init; }

        /// <param name="folders">A folder for each map instead of a file.</param>
        public MapStore(string folder, bool folders = false) => (_folder, _folders) = (folder, folders);

        /// <summary>From new to old.</summary>
        public List<string> Names()
        {
            if (!Directory.Exists(_folder)) return new List<string>();
            MoveOld();
            var all = new DirectoryInfo(_folder).GetFiles("*.json").Select(f => (Name: Path.GetFileNameWithoutExtension(f.Name), At: f.LastWriteTimeUtc));
            if (!_folders) return all.OrderByDescending(f => f.At).Select(f => f.Name).ToList();
            var maps = new DirectoryInfo(_folder).GetDirectories().Where(d => !Same(d.Name, Bin) && File.Exists(Path.Combine(d.FullName, MapName)))
                .Select(d => (Name: d.Name, At: File.GetLastWriteTimeUtc(Path.Combine(d.FullName, MapName))));
            return maps.Concat(all).OrderByDescending(f => f.At).Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public bool Exists(string name) => File.Exists(FileOf(name));

        public DateTime ChangedAt(string name) => File.GetLastWriteTimeUtc(FileOf(name));

        /// <summary>Written beside the old file first, so a crash while saving never costs the map.</summary>
        public void Save(MapData map)
        {
            Directory.CreateDirectory(_folder);
            MoveOld(map.Name);
            string path = FileOf(map.Name), text = MapFile.Write(map);
            if (_folders && path == FlatOf(map.Name))
            {
                try { Write(path, text); return; }
                catch (Exception ex) when (IsDisk(ex)) // something keeps the old file busy
                {
                    try { File.Delete(path + ".new"); } catch (Exception no) when (IsDisk(no)) { }
                    path = InFolder(map.Name);
                }
            }
            if (_folders) Directory.CreateDirectory(FolderOf(map.Name));
            Write(path, text);
            if (_folders) SpellAs(map.Name);
        }

        private static void Write(string path, string text)
        {
            string fresh = path + ".new";
            File.WriteAllText(fresh, text);
            File.Move(fresh, path, true);
        }

        public MapData Load(string name)
        {
            string path = FileOf(name);
            if (!File.Exists(path)) throw new MapFileException($"\"{name}\" isn't there any more");
            if (new FileInfo(path).Length > MapFile.MaxBytes) throw new MapFileException("The file is too big for a map");
            MapData map = MapFile.Read(File.ReadAllText(path));
            map.Name = MapFile.CleanName(name, "Map"); // the file's name is what the player sees and may have changed
            return map;
        }

        /// <summary>The file, or the whole folder with the pictures, gets the new name; never over another map.</summary>
        public void Rename(string from, string to)
        {
            if (Exists(to) && !Same(FileName(from), FileName(to))) throw new MapFileException($"There is already a map \"{to}\"");
            MoveOld(from);
            if (!_folders || FileOf(from) == FlatOf(from))
            {
                File.Move(FlatOf(from), FlatOf(to));
                if (_folders && Directory.Exists(FolderOf(from)) && !Directory.Exists(FolderOf(to))) Directory.Move(FolderOf(from), FolderOf(to));
                return;
            }
            if (Same(FolderOf(from), FolderOf(to))) { SpellAs(to); return; }
            // No map in it, or it would exist: only left-over pictures.
            if (Directory.Exists(FolderOf(to))) Directory.Move(FolderOf(to), InBin(Path.GetFileName(FolderOf(to)), ""));
            Directory.Move(FolderOf(from), FolderOf(to));
        }

        /// <summary>Gives a map's folder these capitals. Windows only does that by way of another name.</summary>
        private void SpellAs(string name)
        {
            string to = FolderOf(name), leaf = Path.GetFileName(to);
            string now = Directory.GetDirectories(_folder).FirstOrDefault(d => Same(Path.GetFileName(d), leaf));
            if (now == null || Path.GetFileName(now) == leaf) return;
            string between = FolderOf(FreeName(name)); // a normal name: after a crash here the map is still in the list
            try
            {
                Directory.Move(now, between);
                try { Directory.Move(between, to); }
                catch (Exception ex) when (IsDisk(ex)) { Directory.Move(between, now); }
            }
            catch (Exception ex) when (IsDisk(ex)) { Warn?.Invoke($"\"{name}\" keeps its old capitals: {ex.Message}"); }
        }

        /// <summary>Not really deleted: moved to the folder "removed", so a wrong click can be undone by hand.</summary>
        public void Remove(string name)
        {
            MoveOld(name);
            string path = FileOf(name);
            if (!File.Exists(path)) return;
            if (_folders && path == InFolder(name)) Directory.Move(FolderOf(name), InBin(Path.GetFileName(FolderOf(name)), ""));
            else File.Move(path, InBin(Path.GetFileNameWithoutExtension(path), ".json"));
        }

        /// <summary>A place in the folder "removed" that is still free.</summary>
        private string InBin(string name, string end)
        {
            string bin = Path.Combine(_folder, Bin);
            Directory.CreateDirectory(bin);
            return Free(Path.Combine(bin, $"{name} {DateTime.Now:yyyyMMdd-HHmmss}"), end);
        }

        private static string Free(string path, string end)
        {
            string free = path + end;
            for (int n = 2; File.Exists(free) || Directory.Exists(free); n++) free = $"{path} ({n}){end}";
            return free;
        }

        /// <returns>The name, with a number behind it when there is already a map called so.</returns>
        public string FreeName(string name)
        {
            string free = name;
            for (int n = 2; Exists(free); n++) free = Numbered(name, n);
            return free;
        }

        private static string Numbered(string name, int n)
        {
            string end = $" ({n})";
            return name[..Math.Min(name.Length, MapFile.MaxName - end.Length)] + end;
        }

        /// <summary>Really gone, with its pictures: only for a copy that isn't needed any more.</summary>
        public void Delete(string name)
        {
            File.Delete(FileOf(name));
            if (!_folders || Exists(name) || !Directory.Exists(FolderOf(name))) return;
            foreach (MapPhoto kind in MapPhotos.All) MapPhotos.Remove(this, name, kind);
            DeleteEmpty(FolderOf(name));
        }

        private static void DeleteEmpty(string folder)
        {
            if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }

        /// <summary>The folder of one map, with its pictures. Only for a store with folders.</summary>
        public string FolderOf(string name)
        {
            string leaf = FileName(name);
            return Path.Combine(_folder, _folders && Same(leaf, Bin) ? "_" + leaf : leaf);
        }

        /// <summary>The file a map is in now, or where it would come.</summary>
        public string FileOf(string name)
        {
            string flat = FlatOf(name);
            if (!_folders) return flat;
            string path = InFolder(name);
            return !File.Exists(path) && File.Exists(flat) ? flat : path;
        }

        private string InFolder(string name) => Path.Combine(FolderOf(name), MapName);

        private string FlatOf(string name) => Path.Combine(_folder, FileName(name) + ".json");

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static bool IsDisk(Exception ex) => ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;

        /// <summary>Maps from before the folders, and those the player put here by hand.</summary>
        /// <param name="only">Just this map; null for all of them.</param>
        private void MoveOld(string only = null)
        {
            if (!_folders || !Directory.Exists(_folder)) return;
            lock (_moving)
                foreach (string flat in only == null ? Directory.GetFiles(_folder, "*.json") : new[] { FlatOf(only) })
                {
                    // With a map of this name in a folder too, reading the list gives the newcomer another name.
                    if (only != null && (!File.Exists(flat) || File.Exists(InFolder(only)))) continue;
                    try { MoveOldFile(flat); }
                    catch (Exception ex) when (IsDisk(ex)) { Warn?.Invoke($"{Path.GetFileName(flat)} stays where it is: {ex.Message}"); }
                }
        }

        /// <summary>A copy comes in the folder and is compared; only then the old file goes to "maps-before-folders". It is never deleted.</summary>
        private void MoveOldFile(string flat)
        {
            string name = Path.GetFileNameWithoutExtension(flat), path = InFolder(name);
            byte[] bytes = File.ReadAllBytes(flat);
            bool made = false;
            // The same bytes: the game stopped halfway the last time.
            if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            {
                for (int n = 2; File.Exists(path); n++) path = InFolder(Numbered(name, n));
                string fresh = path + ".new";
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(fresh, bytes);
                if (!File.ReadAllBytes(fresh).AsSpan().SequenceEqual(bytes)) throw new IOException("the copy isn't the same");
                File.SetLastWriteTimeUtc(fresh, File.GetLastWriteTimeUtc(flat));
                File.Move(fresh, path);
                made = true;
            }
            try
            {
                string old = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_folder)), "maps-before-folders");
                Directory.CreateDirectory(old);
                File.Move(flat, Free(Path.Combine(old, name), ".json"));
            }
            catch (Exception ex) when (made && IsDisk(ex) && File.Exists(flat))
            {
                // The old file is still there: without the copy the map isn't in the list twice.
                File.Delete(path);
                DeleteEmpty(Path.GetDirectoryName(path));
                throw;
            }
        }

        public static string FileName(string name)
        {
            char[] bad = Path.GetInvalidFileNameChars();
            string clean = new string(MapFile.CleanName(name, "Map").Select(c => bad.Contains(c) || c == '.' ? '_' : c).ToArray()).Trim();
            // Windows keeps these names for itself.
            return clean.ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" || (clean.Length == 4 && (clean.ToUpperInvariant().StartsWith("COM") || clean.ToUpperInvariant().StartsWith("LPT"))) ? "_" + clean : clean;
        }
    }
}
