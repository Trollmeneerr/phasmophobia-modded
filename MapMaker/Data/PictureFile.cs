using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MapMaker.Data
{
    /// <summary>
    /// pictures.bin: "MMP1", the number of pictures, then for each a length and its asset's id, where it starts and how long
    /// it is; then the pictures, as JPG. Only the list is read at once.
    /// </summary>
    public sealed class PictureFile
    {
        private const int Biggest = 1024 * 1024;
        private readonly Stream _from;
        private readonly Dictionary<string, (int start, int length)> _list = new(StringComparer.Ordinal);

        public int Count => _list.Count;
        public bool Has(string id) => id != null && _list.ContainsKey(id);

        public PictureFile(Stream from)
        {
            _from = from;
            using var reader = new BinaryReader(from, Encoding.ASCII, true);
            if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "MMP1") throw new InvalidDataException("not a file with pictures");
            int count = reader.ReadInt32();
            if (count < 0 || count > from.Length / 9) throw new InvalidDataException("the number of pictures can't be right");
            for (int n = 0; n < count; n++)
            {
                string id = Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte()));
                _list[id] = (reader.ReadInt32(), reader.ReadInt32());
            }
        }

        /// <returns>The JPG; null when there is none of this asset.</returns>
        public byte[] Get(string id)
        {
            if (id == null || !_list.TryGetValue(id, out var place)) return null;
            if (place.start < 0 || place.length <= 0 || place.length > Biggest || place.start > _from.Length - place.length) return null;
            _from.Position = place.start;
            var picture = new byte[place.length];
            for (int done = 0, read; done < picture.Length; done += read)
                if ((read = _from.Read(picture, done, picture.Length - done)) <= 0) return null;
            return picture;
        }
    }
}
