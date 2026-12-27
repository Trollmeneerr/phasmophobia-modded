using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MapMaker.Data
{
    /// <summary>
    /// A map as one small file, to give to somebody else or to send to the other players: the text of the map, made
    /// smaller, with a fingerprint. No code and no pictures, only names from the catalogue. It may come from a stranger,
    /// so nothing in it is believed before it is checked.
    /// </summary>
    public sealed class MapPack
    {
        public const string Ending = ".phasmap";
        /// <summary>A house with everything that fits in it takes about 30 kB.</summary>
        public const int MaxPacked = 256 * 1024;
        public const int HashBytes = 32;
        private const byte Format = 1;
        private static readonly byte[] Magic = { (byte)'P', (byte)'H', (byte)'M', (byte)'P' };

        /// <summary>The same map has the same one on every PC: of its text, as the smaller form can differ.</summary>
        public string Hash { get; private init; }
        public byte[] Bytes { get; private init; }
        public MapData Map { get; private init; }
        /// <summary>Which Map Maker made it. Only to tell the player; the map's own format decides whether it can be read.</summary>
        public string Mod { get; private init; }
        /// <summary>It was made with the same furniture as this Map Maker has.</summary>
        public bool SameCatalogue { get; private init; }

        /// <summary>What furniture, looks and doors this Map Maker knows. Players with another one would build another house.</summary>
        public static readonly ulong Catalogue = Fingerprint(string.Join("\n",
            Data.Catalog.All.Concat(Data.Catalog.Outside).Select(a => $"{a.Id}|{a.Pack}|{a.Views}").Concat(Looks.All.Select(l => l.Id + "|" + l.Material)).Concat(Doors.Assets.Select(a => a.Id)).Concat(Windows.All.Select(w => $"window {w.Id}")).Concat(SwitchStyles.Assets.Concat(BreakerStyles.Assets).Select(a => a.Id))));

        private static ulong Fingerprint(string text) => BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0);

        public static MapPack Of(MapData map, string mod)
        {
            MapData clean = MapFile.Copy(map); // numbered from 1, as everybody will read it
            byte[] text = Encoding.UTF8.GetBytes(MapFile.Write(clean)), hash = SHA256.HashData(text);
            using var made = new MemoryStream();
            using (var w = new BinaryWriter(made, Encoding.UTF8, true))
            {
                w.Write(Magic);
                w.Write(Format);
                w.Write(MapFile.CleanName(mod, "?"));
                w.Write(Catalogue);
                w.Write(hash);
            }
            using (var small = new DeflateStream(made, CompressionLevel.Optimal, true)) small.Write(text);
            if (made.Length > MaxPacked) throw new MapFileException("The map is too big to share");
            return new MapPack { Hash = Convert.ToHexString(hash), Bytes = made.ToArray(), Map = clean, Mod = mod, SameCatalogue = true };
        }

        public static MapPack Read(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) throw new MapFileException("The file is empty");
            if (bytes.Length > MaxPacked) throw new MapFileException("The file is too big for a shared map");
            try
            {
                using var from = new MemoryStream(bytes, false);
                using var r = new BinaryReader(from, Encoding.UTF8, true);
                if (!r.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic)) throw new MapFileException("This isn't a shared map");
                if (r.ReadByte() != Format) throw new MapFileException("This map was shared with a newer Map Maker");
                string mod = MapFile.CleanName(r.ReadString(), "?");
                ulong catalogue = r.ReadUInt64();
                byte[] hash = r.ReadBytes(HashBytes), text = Unpack(from);
                if (!SHA256.HashData(text).AsSpan().SequenceEqual(hash)) throw new MapFileException("The shared map is damaged");
                return new MapPack { Hash = Convert.ToHexString(hash), Bytes = bytes, Map = MapFile.Read(Encoding.UTF8.GetString(text)), Mod = mod, SameCatalogue = catalogue == Catalogue };
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or ArgumentException) { throw new MapFileException("The shared map is damaged"); }
        }

        /// <summary>Stops at the size of the biggest map: a few bytes can be made to unpack to gigabytes.</summary>
        private static byte[] Unpack(Stream from)
        {
            using var big = new DeflateStream(from, CompressionMode.Decompress, true);
            using var text = new MemoryStream();
            var part = new byte[16 * 1024];
            for (int n; (n = big.Read(part, 0, part.Length)) > 0;)
            {
                text.Write(part, 0, n);
                if (text.Length > MapFile.MaxBytes) throw new MapFileException("The shared map is too big");
            }
            return text.ToArray();
        }
    }
}
