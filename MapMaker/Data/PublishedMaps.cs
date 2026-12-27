using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace MapMaker.Data
{
    public enum PublishState { No, Published, Changed }

    /// <summary>
    /// The maps that the player chose to play with others: a frozen copy of each, with its pictures, in the folder
    /// "published". Only these come on the board in the lobby. Nothing leaves this PC here: uploading them to a private
    /// server is done by <see cref="Net.Uploads"/>.
    /// </summary>
    public sealed class PublishedMaps
    {
        private readonly string _folder, _mod;
        private readonly Func<string> _maker;

        public string Folder => _folder;

        /// <param name="maker">The player's name to put with a map; empty: none.</param>
        public PublishedMaps(string folder, string mod, Func<string> maker) => (_folder, _mod, _maker) = (folder, mod, maker);

        /// <summary>The names of the files, newest first.</summary>
        public List<string> Names() => !Directory.Exists(_folder) ? new List<string>()
            : new DirectoryInfo(_folder).GetFiles("*" + MapPack.Ending).OrderByDescending(f => f.LastWriteTimeUtc).Select(f => Path.GetFileNameWithoutExtension(f.Name)).ToList();

        public bool Has(string name) => File.Exists(PathOf(name));
        public DateTime ChangedAt(string name) => File.GetLastWriteTimeUtc(PathOf(name));

        public MapPack Load(string name)
        {
            string path = PathOf(name);
            if (!File.Exists(path)) throw new MapFileException($"\"{name}\" isn't published");
            if (new FileInfo(path).Length > MapPack.MaxPacked) throw new MapFileException("The file is too big for a shared map");
            MapPack pack = MapPack.Read(File.ReadAllBytes(path));
            // The furniture list of an older version: the map itself is the same, so only its label is renewed.
            return pack.SameCatalogue ? pack : MapPack.Of(pack.Map, _mod);
        }

        /// <summary>Freezes the map as it is now, and draws its pictures. On another thread, as that takes a second or so.</summary>
        public Task<MapPack> Publish(MapData map)
        {
            map = map.Clone(); // the player may go on building
            return Task.Run(async () =>
            {
                if (MapCheck.Run(map).FirstOrDefault(f => f.Fault) is { } fault) throw new MapFileException(fault.Text);
                if (string.IsNullOrEmpty(map.Maker) && _maker() is { Length: > 0 } maker) map.Maker = maker;
                MapPack pack = MapPack.Of(map, _mod);
                await PublishedPictures.Save(pack.Map, _folder);
                if (NameIn(map.Name) is { } old && MapStore.FileName(old) != MapStore.FileName(map.Name)) PublishedPictures.Remove(old, _folder);
                Write(PathOf(map.Name), pack.Bytes); // last: from now on it is the published one
                return pack;
            });
        }

        /// <summary>A map that came back from the server is published as it was there. On another thread, as its pictures are drawn again.</summary>
        /// <param name="name">Of the player's own map.</param>
        public Task Take(MapPack pack, string name) => Task.Run(async () =>
        {
            Unpublish(name); // a left-over isn't lost
            await PublishedPictures.Save(pack.Map, _folder);
            Write(PathOf(name), pack.Bytes);
        });

        /// <summary>Off the board. The file goes to the folder "removed"; its pictures can be drawn again.</summary>
        public void Unpublish(string name)
        {
            string path = PathOf(name);
            if (!File.Exists(path)) return;
            string named = NameIn(name) ?? name, bin = Path.Combine(_folder, "removed");
            Directory.CreateDirectory(bin);
            File.Move(path, Path.Combine(bin, $"{Path.GetFileNameWithoutExtension(path)} {DateTime.Now:yyyyMMdd-HHmmss}{MapPack.Ending}"), true);
            PublishedPictures.Remove(named, _folder);
        }

        /// <summary>The player's own map got another name. For the others it keeps the old one until it is published again.</summary>
        public void Rename(string from, string to)
        {
            if (Has(from)) File.Move(PathOf(from), PathOf(to), true);
        }

        /// <param name="map">The player's own map with that name, as it is now. Only looked at when it is published.</param>
        public PublishState StateOf(string name, MapData map) => StateOf(name, map, out _);

        /// <param name="hash">Of what is published; null when that is nothing, or damaged.</param>
        public PublishState StateOf(string name, MapData map, out string hash)
        {
            hash = null;
            if (!Has(name)) return PublishState.No;
            try
            {
                MapPack pack = Load(name);
                hash = pack.Hash;
                if (map == null || MapStore.FileName(pack.Map.Name) != MapStore.FileName(map.Name)) return PublishState.Changed;
                MapData same = map.Clone();
                (same.Name, same.Maker) = (pack.Map.Name, pack.Map.Maker);
                return PublishedPictures.HashOf(same) == pack.Hash ? PublishState.Published : PublishState.Changed;
            }
            catch (MapFileException) { return PublishState.Changed; } // damaged: publishing again puts it right
        }

        /// <returns>What the map in the file is called: another name than the file when the player renamed theirs. Null when there is none, or it is damaged.</returns>
        private string NameIn(string name)
        {
            try { return Has(name) ? Load(name).Map.Name : null; }
            catch (MapFileException) { return null; }
        }

        /// <summary>Beside the old file first, so that a crash never leaves half a file.</summary>
        private static void Write(string path, byte[] bytes)
        {
            File.WriteAllBytes(path + ".new", bytes);
            File.Move(path + ".new", path, true);
        }

        private string PathOf(string name) => Path.Combine(_folder, MapStore.FileName(name) + MapPack.Ending);
    }
}
