using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace MapMaker.Data
{
    /// <summary>Something seen straight from above, north up. A pixel is a number: 0 is empty, n is colour n - 1.</summary>
    /// <param name="Wide">Metres from west to east.</param>
    public sealed record TopPicture(int Width, int Height, float Wide, float High, byte[] Colours, byte[] Pixels, int Start)
    {
        /// <summary>The number of a colour in <see cref="Colours"/>, or -1 where it is empty.</summary>
        public int At(int x, int y) => (uint)x < (uint)Width && (uint)y < (uint)Height ? (Pixels[Start + y * Width + x] - 1) * 3 : -1;
    }

    /// <summary>
    /// topview.bin: every asset and floor from above, drawn with the game's own models. Made and described in
    /// Tools/catalog/topview.py. It is unpacked when a map is drawn, and forgotten when the memory is needed.
    /// </summary>
    public sealed class TopView
    {
        private const int Biggest = 64 * 1024 * 1024;
        private static readonly object Lock = new();
        private static WeakReference<TopView> _last;
        private readonly Dictionary<string, TopPicture> _all = new(StringComparer.Ordinal);

        public int Count => _all.Count;
        public TopPicture Get(string id) => id != null && _all.TryGetValue(id, out TopPicture picture) ? picture : null;

        public static TopView Open()
        {
            lock (Lock)
            {
                if (_last != null && _last.TryGetTarget(out TopView kept)) return kept;
                using Stream packed = typeof(TopView).Assembly.GetManifestResourceStream("MapMaker.topview.bin") ?? throw new InvalidOperationException("topview.bin isn't in the mod");
                var read = new TopView(packed);
                _last = new WeakReference<TopView>(read);
                return read;
            }
        }

        public TopView(Stream packed)
        {
            using var unpack = new BrotliStream(packed, CompressionMode.Decompress);
            using var all = new MemoryStream(12 * 1024 * 1024);
            unpack.CopyTo(all);
            if (all.Length > Biggest) throw new InvalidDataException("too big for pictures from above");
            byte[] data = all.GetBuffer();
            all.Position = 0;
            using var reader = new BinaryReader(all, Encoding.ASCII);
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "MMT1") throw new InvalidDataException("not a file with pictures from above");
            var heads = new (string id, int width, int height, float wide, float high, byte[] colours)[reader.ReadInt32()];
            for (int n = 0; n < heads.Length; n++)
                heads[n] = (Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte())), reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadBytes(reader.ReadByte() * 3));
            int at = (int)all.Position;
            foreach (var (id, width, height, wide, high, colours) in heads)
            {
                if (at + width * height > all.Length) throw new InvalidDataException("the pictures from above are cut off");
                _all[id] = new TopPicture(width, height, wide, high, colours, data, at);
                at += width * height;
            }
        }
    }
}
