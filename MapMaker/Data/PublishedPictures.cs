using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace MapMaker.Data
{
    /// <summary>
    /// The pictures of a published map: one for each floor of the truck's map, and a square card. They are made only when
    /// the player publishes that map. In each file is of which version of the map it is; for any other version it isn't used.
    /// </summary>
    public static class PublishedPictures
    {
        public const int CardSize = 512;
        private const string Key = "MapMaker";
        private const int MostBytes = 16 * 1024 * 1024;

        /// <summary>The same for the same map, also after it was saved, read or sent; another one after any change.</summary>
        public static string HashOf(MapData map) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(MapFile.Write(MapFile.Copy(map)))));

        /// <summary>For "Publish": draws and saves all pictures of this one map, on another thread. A failure is in the task.</summary>
        public static Task Save(MapData map, string folder)
        {
            MapData copy = map.Clone(); // the player may go on building
            return Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                string hash = HashOf(copy);
                Remove(copy.Name, folder);
                foreach (int floor in MapPicture.Floors(copy)) Write(PathOf(copy.Name, folder, floor), MapPicture.Draw(copy, floor), hash);
                Write(PathOf(copy.Name, folder, null), MapPicture.Card(copy, CardSize), hash);
            });
        }

        /// <summary>All floors from low to high; null when they aren't there, are damaged, or are of another version of the map.</summary>
        public static List<MapImage> Read(MapData map, string folder)
        {
            int[] floors = MapPicture.Floors(map);
            if (!floors.All(f => File.Exists(PathOf(map.Name, folder, f)))) return null;
            string hash = HashOf(map);
            var all = new List<MapImage>();
            foreach (int floor in floors)
            {
                if (Read(PathOf(map.Name, folder, floor), floor, MapPicture.ViewOf(map), hash) is not { } image) return null;
                all.Add(image);
            }
            return all;
        }

        /// <summary>The card, or null as with <see cref="Read(MapData, string)"/>.</summary>
        public static MapImage ReadCard(MapData map, string folder)
        {
            string path = PathOf(map.Name, folder, null);
            return File.Exists(path) ? Read(path, 0, MapPicture.ViewOf(map, CardSize, CardSize), HashOf(map)) : null;
        }

        /// <summary>For a map that isn't published any more.</summary>
        public static void Remove(string name, string folder)
        {
            for (int floor = -1; floor <= 2; floor++) File.Delete(PathOf(name, folder, floor));
            File.Delete(PathOf(name, folder, null));
        }

        private static string PathOf(string name, string folder, int? floor) => Path.Combine(folder, $"{MapStore.FileName(name)}.{(floor is { } f ? "floor" + (f + 1) : "card")}.png");

        private static void Write(string path, MapImage image, string hash)
        {
            File.WriteAllBytes(path + ".new", image.Png(Key + "\0" + hash));
            File.Move(path + ".new", path, true);
        }

        /// <summary>Reads only what <see cref="MapImage.Png"/> writes, of exactly this size.</summary>
        private static MapImage Read(string path, int floor, MapView view, string hash)
        {
            try
            {
                if (new FileInfo(path).Length > MostBytes) return null;
                byte[] file = File.ReadAllBytes(path);
                if (!MapImage.PngStart.AsSpan().SequenceEqual(file.AsSpan(0, 8))) return null;
                bool size = false, mine = false;
                byte[] packed = null;
                for (int at = 8; at < file.Length;)
                {
                    int length = Number(file, at);
                    if (length < 0 || length > file.Length - at - 12 || (uint)Number(file, at + 8 + length) != MapImage.Sum(file, at + 4, length + 4)) return null;
                    ReadOnlySpan<byte> data = file.AsSpan(at + 8, length);
                    switch (Encoding.ASCII.GetString(file, at + 4, 4))
                    {
                        case "IHDR": size = length == 13 && Number(file, at + 8) == view.Width && Number(file, at + 12) == view.Height && data[8..].SequenceEqual(new byte[] { 8, 2, 0, 0, 0 }); break;
                        case "tEXt": mine = Encoding.ASCII.GetString(data) == Key + "\0" + hash; break;
                        case "IDAT": packed = data.ToArray(); break;
                    }
                    at += length + 12;
                }
                if (!size || !mine || packed == null) return null;

                int row = view.Width * 3 + 1;
                var rows = new byte[row * view.Height];
                using (var zip = new ZLibStream(new MemoryStream(packed), CompressionMode.Decompress))
                {
                    int got = 0;
                    for (int n; got < rows.Length && (n = zip.Read(rows, got, rows.Length - got)) > 0;) got += n;
                    if (got < rows.Length || zip.ReadByte() >= 0) return null;
                }
                var rgba = new byte[view.Width * view.Height * 4];
                for (int y = 0, from = 0, to = 0; y < view.Height; y++)
                {
                    if (rows[from++] != 1) return null;
                    for (int x = 0; x < view.Width; x++, to += 4)
                    {
                        for (int c = 0; c < 3; c++) rgba[to + c] = (byte)(rows[from++] + (x > 0 ? rgba[to + c - 4] : 0));
                        rgba[to + 3] = 255;
                    }
                }
                return new MapImage(floor, view, rgba);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { return null; }
        }

        private static int Number(byte[] from, int at) => from[at] << 24 | from[at + 1] << 16 | from[at + 2] << 8 | from[at + 3];
    }
}
