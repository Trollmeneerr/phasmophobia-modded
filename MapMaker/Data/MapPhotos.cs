using System;
using System.IO;

namespace MapMaker.Data
{
    /// <summary>The player's own pictures of a map: on its card, the large one on the loading board, and the small one there.</summary>
    public enum MapPhoto { Cover, Loading, Support }

    /// <summary>The pictures the player took of a map. They are in the folder of that map, beside map.json.</summary>
    public static class MapPhotos
    {
        public static readonly MapPhoto[] All = { MapPhoto.Cover, MapPhoto.Loading, MapPhoto.Support };

        /// <summary>Of the finished picture, in pixels.</summary>
        public static (int width, int height) SizeOf(MapPhoto kind) => kind switch { MapPhoto.Cover => (512, 512), MapPhoto.Loading => (1920, 1132), _ => (960, 566) };

        public static string PathOf(MapStore maps, string name, MapPhoto kind) => Path.Combine(maps.FolderOf(name), kind.ToString().ToLowerInvariant() + ".jpg");

        public static bool Has(MapStore maps, string name, MapPhoto kind) => File.Exists(PathOf(maps, name, kind));

        /// <summary>Written beside the old one first. The map must have been saved.</summary>
        public static void Save(MapStore maps, string name, MapPhoto kind, byte[] jpg)
        {
            if (!maps.Exists(name)) throw new MapFileException("Save the map first");
            string path = PathOf(maps, name, kind);
            Directory.CreateDirectory(maps.FolderOf(name)); // an old map that couldn't be moved into its folder yet
            File.WriteAllBytes(path + ".new", jpg);
            File.Move(path + ".new", path, true);
        }

        public static void Remove(MapStore maps, string name, MapPhoto kind)
        {
            if (Has(maps, name, kind)) File.Delete(PathOf(maps, name, kind));
        }
    }
}
