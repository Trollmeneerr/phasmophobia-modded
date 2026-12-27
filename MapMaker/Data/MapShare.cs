using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// The folder "shared": a shared map that is dropped in it comes among the player's own maps, and is then moved to
    /// "shared/added". Published maps to give away are written to "shared/for others".
    /// </summary>
    public sealed class MapShare
    {
        private const int MostAtOnce = 50;
        private readonly MapStore _maps;
        private readonly string _folder;
        private readonly HashSet<string> _refused = new(StringComparer.OrdinalIgnoreCase);

        public string Folder => _folder;
        public string ForOthers => Path.Combine(_folder, "for others");
        private string NameFile => Path.Combine(_folder, "my name.txt");

        public MapShare(MapStore maps, string folder) => (_maps, _folder) = (maps, folder);

        /// <summary>The name that goes with the player's own maps; empty as long as they haven't filled it in.</summary>
        public string Maker
        {
            get => File.Exists(NameFile) && new FileInfo(NameFile).Length < 1000 ? MapFile.CleanName(File.ReadAllText(NameFile), "") : "";
            set { Directory.CreateDirectory(_folder); File.WriteAllText(NameFile, MapFile.CleanName(value, "")); }
        }

        /// <returns>The file that was written.</returns>
        public string Export(MapPack pack)
        {
            Directory.CreateDirectory(ForOthers);
            string path = Path.Combine(ForOthers, MapStore.FileName(pack.Map.Name) + MapPack.Ending);
            File.WriteAllBytes(path, pack.Bytes);
            return path;
        }

        /// <summary>Takes in what was dropped in the folder.</summary>
        /// <returns>The names of the maps that came, and what is wrong with the others; each of those is only told once.</returns>
        public (List<string> added, List<string> problems) TakeIn()
        {
            var (added, problems) = (new List<string>(), new List<string>());
            Directory.CreateDirectory(_folder); // so that the player can find it
            foreach (string path in Directory.EnumerateFiles(_folder, "*" + MapPack.Ending).Where(p => !_refused.Contains(p)).Take(MostAtOnce).ToList())
                try
                {
                    if (new FileInfo(path).Length > MapPack.MaxPacked) throw new MapFileException("The file is too big for a shared map");
                    MapPack pack = MapPack.Read(File.ReadAllBytes(path));
                    pack.Map.Name = _maps.FreeName(pack.Map.Name);
                    _maps.Save(pack.Map);
                    added.Add(pack.Map.Name);
                    string done = Path.Combine(_folder, "added");
                    Directory.CreateDirectory(done);
                    File.Move(path, Path.Combine(done, Path.GetFileName(path)), true);
                }
                catch (Exception ex) when (ex is MapFileException or IOException or UnauthorizedAccessException)
                {
                    _refused.Add(path);
                    problems.Add($"{Path.GetFileName(path)}: {ex.Message}");
                }
            return (added, problems);
        }
    }
}
