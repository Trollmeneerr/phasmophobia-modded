using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;

namespace MapMaker.Data
{
    /// <summary>
    /// One of the game's own files with objects (level6, sharedassets6.assets), only for reading. Nothing is copied to
    /// memory but the list of objects; Windows reads the parts that are looked at. Tools/HOW-PACKS.md
    /// </summary>
    public sealed unsafe class GameFile : IDisposable
    {
        private const int Version = 22; // of the file format, from Unity 2022 to 6

        private readonly MemoryMappedFile _file;
        private readonly MemoryMappedViewAccessor _view;
        private readonly byte* _start;
        private readonly long _length, _data;
        private readonly long[] _ids; // null when they are 1, 2, 3...
        private readonly long[] _at;
        private readonly int[] _size, _type, _classes;

        public string Name { get; }
        /// <summary>The version of Unity it was made with.</summary>
        public string Unity { get; }
        public int Platform { get; }
        public int Types => _classes.Length;
        public int Count => _at.Length;
        /// <summary>The names of the files its references point to; the first one is number 1.</summary>
        public string[] Others { get; }
        /// <summary>The descriptions of its types, and all that comes after the list of objects, as they are in the file.</summary>
        public byte[] TypeBytes { get; }
        public byte[] ScriptBytes { get; }
        public byte[] OtherBytes { get; }
        public byte[] LastBytes { get; }

        public GameFile(string path)
        {
            Name = Path.GetFileName(path);
            _length = new FileInfo(path).Length;
            _file = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
            try
            {
                _view = _file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                _view.SafeMemoryMappedViewHandle.AcquirePointer(ref _start);
                if (_length < 48 || Big32(8) != Version || _start[16] != 0) throw new InvalidDataException($"{Name} has another format");
                _data = Big64(32);
                long p = 48;
                Unity = Text(ref p);
                Platform = Int(ref p);
                if (Byte(ref p) != 0) throw new InvalidDataException($"{Name} describes its types in another way");
                _classes = new int[Amount(ref p)];
                long from = p;
                for (int n = 0; n < _classes.Length; n++)
                {
                    _classes[n] = Int(ref p);
                    p += 3 + (_classes[n] == 114 ? 32 : 16);
                }
                TypeBytes = Copy(from, p);
                int count = Amount(ref p);
                (_at, _size, _type) = (new long[count], new int[count], new int[count]);
                var ids = new long[count];
                bool plain = true;
                p = p + 3 & ~3L;
                Need(p, count * 24L);
                for (int n = 0; n < count; n++, p += 24)
                {
                    ids[n] = *(long*)(_start + p);
                    _at[n] = _data + *(long*)(_start + p + 8);
                    _size[n] = *(int*)(_start + p + 16);
                    _type[n] = *(int*)(_start + p + 20);
                    if (_size[n] < 0 || _at[n] < 0 || _at[n] + _size[n] > _length || (uint)_type[n] >= _classes.Length || n > 0 && ids[n] <= ids[n - 1]) throw new InvalidDataException($"{Name} is damaged");
                    plain &= ids[n] == n + 1;
                }
                _ids = plain ? null : ids;
                from = p;
                for (int n = Amount(ref p); n > 0; n--) p = (p + 4 + 3 & ~3L) + 8;
                ScriptBytes = Copy(from, p);
                Others = new string[Amount(ref p)];
                from = p;
                for (int n = 0; n < Others.Length; n++)
                {
                    Text(ref p);
                    p += 20;
                    Others[n] = Text(ref p);
                }
                OtherBytes = Copy(from, p);
                LastBytes = Copy(p, 48 + Big32(20));
            }
            catch { Dispose(); throw; }
        }

        /// <returns>Its place in the list, -1 when the file has no object with that number.</returns>
        public int Find(long id)
        {
            if (_ids == null) return id >= 1 && id <= _at.Length ? (int)id - 1 : -1;
            int n = Array.BinarySearch(_ids, id);
            return n < 0 ? -1 : n;
        }

        public long IdOf(int n) => _ids == null ? n + 1 : _ids[n];
        public int TypeOf(int n) => _type[n];
        public int ClassOf(int n) => _classes[_type[n]];
        public ReadOnlySpan<byte> this[int n] => new(_start + _at[n], _size[n]);

        /// <summary>The text at the start of most things that have a name.</summary>
        public static string TextAt(ReadOnlySpan<byte> bytes, int at)
        {
            int length = BitConverter.ToInt32(bytes[at..]);
            return Encoding.UTF8.GetString(bytes.Slice(at + 4, length));
        }

        /// <summary>The game's levels by name, in the order of their numbers: the first one is level0.</summary>
        public static Dictionary<string, int> Levels(string folder)
        {
            using var file = new GameFile(Path.Combine(folder, "globalgamemanagers"));
            var levels = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int n = 0; n < file.Count; n++)
            {
                if (file.ClassOf(n) != 141) continue; // BuildSettings
                ReadOnlySpan<byte> bytes = file[n];
                int count = BitConverter.ToInt32(bytes);
                for (int level = 0, p = 4; level < count; level++)
                {
                    string scene = TextAt(bytes, p);
                    levels.TryAdd(Path.GetFileNameWithoutExtension(scene), level);
                    p += 4 + (BitConverter.ToInt32(bytes[p..]) + 3 & ~3);
                }
            }
            return levels;
        }

        private void Need(long at, long bytes) { if (at < 0 || bytes < 0 || at + bytes > _length) throw new InvalidDataException($"{Name} is damaged"); }
        private byte Byte(ref long p) { Need(p, 1); return _start[p++]; }
        private int Int(ref long p) { Need(p, 4); int value = *(int*)(_start + p); p += 4; return value; }
        private int Amount(ref long p) { int value = Int(ref p); if (value < 0 || value > _length) throw new InvalidDataException($"{Name} is damaged"); return value; }
        private int Big32(long p) => System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(new ReadOnlySpan<byte>(_start + p, 4));
        private long Big64(long p) => System.Buffers.Binary.BinaryPrimitives.ReadInt64BigEndian(new ReadOnlySpan<byte>(_start + p, 8));
        private byte[] Copy(long from, long to) { Need(from, to - from); return new ReadOnlySpan<byte>(_start + from, (int)(to - from)).ToArray(); }

        private string Text(ref long p)
        {
            long from = p;
            while (Byte(ref p) != 0) { }
            return Encoding.UTF8.GetString(_start + from, (int)(p - 1 - from));
        }

        public void Dispose()
        {
            if (_start != null) _view.SafeMemoryMappedViewHandle.ReleasePointer();
            _view?.Dispose();
            _file.Dispose();
        }
    }
}
