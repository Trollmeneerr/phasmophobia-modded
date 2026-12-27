using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;

namespace MapMaker.Data
{
    /// <summary>
    /// Takes a few pieces of furniture out of one of the game's levels and writes them to a small file of their own, that
    /// the engine opens in a moment. The level itself, with its ghost, rooms and thousands of scripts, stays closed.
    /// Pictures, shapes and sounds aren't copied: the small file points at the game's own files, as the level does.
    /// Works next to the game's own thread. Tools/HOW-PACKS.md
    /// </summary>
    public sealed class PackWriter : IDisposable
    {
        /// <summary>A piece, or with Look the wall, floor or ceiling with that name.</summary>
        public sealed record Wish(string Id, string Path, Vector3? Place, bool Look);
        /// <param name="Shapes">How many shapes and materials its parts have, to compare with what the engine made of it.</param>
        public sealed record Got(string Id, float Away, int Shapes, int Materials);

        private const int Object = 1, Place = 4, Material = 21, Drawn = 23, Shape = 33, Script = 114, Bundle = 142, FlatPlace = 224;
        private const int MaterialsAt = 72; // in a MeshRenderer; checked for all of the game's
        private const string BundleType = "97da5f4688e45a57c8b42d4f42497297"; // the engine's code for how a bundle is written

        // What has no references worth following: places, simple colliders, bodies.
        private static readonly HashSet<int> Plain = new() { Object, Place, FlatPlace, 54, 65, 135, 136, 108, 205, 208, 222 };
        // What may come along when something points at it: materials, pictures, shapes, sounds, animations, effects, shaders, settings.
        private static readonly HashSet<int> Things = new() { Material, 28, 43, 48, 74, 83, 84, 86, 89, 90, 91, 221, 115, 117, 128, 134, 187, 188, 213, 241, 243, 245, 273, Script, 2058629509 };
        // Those of them that point at others again.
        private static readonly HashSet<int> Deep = new() { Material, 91, 221, 213, Script, 2058629509 };

        private readonly string _folder;
        private readonly GameFile _level;
        private readonly Dictionary<string, GameFile> _files = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<int>> _named; // of the level's objects with a name in the catalogue
        private readonly Dictionary<string, int> _looks; // the object that wears it

        /// <param name="names">All names that may ever be asked for.</param>
        /// <param name="looks">And all materials.</param>
        public PackWriter(string folder, int level, IEnumerable<string> names, IEnumerable<string> looks)
        {
            _folder = folder;
            _level = new GameFile(Path.Combine(folder, "level" + level));
            try
            {
                _named = names.Distinct().ToDictionary(n => n, _ => new List<int>(), StringComparer.Ordinal);
                var wanted = looks.ToHashSet(StringComparer.Ordinal);
                _looks = new Dictionary<string, int>(StringComparer.Ordinal);
                var known = new HashSet<(int, long)>();
                for (int n = 0; n < _level.Count; n++)
                {
                    int kind = _level.ClassOf(n);
                    if (kind == Object)
                    {
                        if (_named.TryGetValue(PieceSearch.NameOf(NameOf(n)), out var list)) list.Add(n);
                    }
                    else if (kind == Drawn && wanted.Count > 0)
                    {
                        ReadOnlySpan<byte> bytes = _level[n];
                        for (int m = 0; m < BitConverter.ToInt32(bytes[MaterialsAt..]); m++)
                        {
                            var (file, id) = Reference(bytes, MaterialsAt + 4 + 12 * m);
                            if (id == 0 || !known.Add((file, id)) || Other(_level, file) is not { } other || other.Find(id) is not (>= 0 and var at) || other.ClassOf(at) != Material) continue;
                            string name = GameFile.TextAt(other[at], 0);
                            if (wanted.Contains(name)) _looks.TryAdd(name, n);
                        }
                    }
                }
            }
            catch { Dispose(); throw; }
        }

        // ── Reading ─────────────────────────────────────────────────────────────

        private static (int file, long id) Reference(ReadOnlySpan<byte> bytes, int at) => (BitConverter.ToInt32(bytes[at..]), BitConverter.ToInt64(bytes[(at + 4)..]));
        private static int Parts(ReadOnlySpan<byte> thing) => BitConverter.ToInt32(thing);
        private string NameOf(int thing) { var bytes = _level[thing]; return GameFile.TextAt(bytes, 8 + 12 * Parts(bytes)); }

        /// <summary>One of the same file.</summary>
        private int Near(ReadOnlySpan<byte> bytes, int at)
        {
            var (file, id) = Reference(bytes, at);
            return file == 0 && id != 0 ? _level.Find(id) : -1;
        }

        private int PlaceOf(int thing)
        {
            ReadOnlySpan<byte> bytes = _level[thing];
            for (int n = 0; n < Parts(bytes); n++) if (Near(bytes, 4 + 12 * n) is >= 0 and var part && _level.ClassOf(part) is Place or FlatPlace) return part;
            throw new InvalidDataException($"\"{NameOf(thing)}\" has no place");
        }

        // A place: its object 12, rotation 16, position 12, scale 12, how many children 4, the children, the parent 12.
        private const int ChildrenAt = 52;
        private int ThingOf(int place) => Near(_level[place], 0);
        private int ParentOf(int place) { var bytes = _level[place]; return Near(bytes, ChildrenAt + 4 + 12 * BitConverter.ToInt32(bytes[ChildrenAt..])); }

        private Vector3 Where(int place)
        {
            var at = Vector3.Zero;
            for (int depth = 0; place >= 0 && depth < 200; place = ParentOf(place), depth++)
            {
                ReadOnlySpan<byte> b = _level[place];
                float F(ReadOnlySpan<byte> bytes, int n) => BitConverter.ToSingle(bytes[(12 + 4 * n)..]);
                at = Vector3.Transform(at * new Vector3(F(b, 7), F(b, 8), F(b, 9)), new Quaternion(F(b, 0), F(b, 1), F(b, 2), F(b, 3))) + new Vector3(F(b, 4), F(b, 5), F(b, 6));
            }
            return at;
        }

        private GameFile Other(GameFile of, int number) => number < 1 || number > of.Others.Length ? null : Open(of.Others[number - 1]);

        /// <returns>Null for what is always in memory, or isn't a file of the game.</returns>
        private GameFile Open(string name)
        {
            if (name.Contains("unity ", StringComparison.OrdinalIgnoreCase) || name.Contains("unity_") || name.StartsWith("globalgamemanagers")) return null;
            if (!_files.TryGetValue(name, out GameFile file))
            {
                string path = Path.Combine(_folder, name);
                _files[name] = file = File.Exists(path) ? new GameFile(path) : null;
            }
            return file;
        }

        // ── Choosing ────────────────────────────────────────────────────────────

        private int Search(Wish wish, out float away)
        {
            away = 0f;
            if (!_named.TryGetValue(PieceSearch.NameOf(wish.Path), out var list) || list.Count == 0) return -1;
            var found = list.ConvertAll(n =>
            {
                int place = PlaceOf(n), parent = ParentOf(place);
                return new PieceSearch.Candidate(Where(place), parent < 0 ? null : PieceSearch.NameOf(NameOf(ThingOf(parent))));
            });
            (int index, away) = PieceSearch.Best(found, wish.Path, wish.Place);
            return index < 0 ? -1 : list[index];
        }

        /// <summary>Writes a file with all of the wishes that this level has.</summary>
        /// <returns>What is in it; empty: nothing was written.</returns>
        public List<Got> Write(string path, string name, IEnumerable<Wish> wishes)
        {
            var got = new List<Got>();
            var whole = new HashSet<int>(); // objects with everything on them and under them
            var worn = new Dictionary<int, int>(); // objects that only wear a look, and with what part
            foreach (Wish wish in wishes)
            {
                if (wish.Look)
                {
                    if (!_looks.TryGetValue(wish.Path, out int look)) continue;
                    worn[Near(_level[look], 0)] = look;
                    got.Add(new Got(wish.Id, 0f, 0, 0));
                    continue;
                }
                int thing = Search(wish, out float away);
                if (thing < 0) continue;
                var (shapes, materials) = TakeWhole(thing, whole);
                got.Add(new Got(wish.Id, away, shapes, materials));
            }
            if (got.Count == 0) return got;

            // What they stand in comes along as bare places, so that each piece is where it was, as big and turned as it was.
            var bare = new HashSet<int>();
            foreach (int thing in whole.Concat(worn.Keys))
                for (int place = ParentOf(PlaceOf(thing)); place >= 0; place = ParentOf(place))
                    if (ThingOf(place) is var over && !whole.Contains(over)) { if (!bare.Add(over)) break; }
            foreach (int thing in whole) worn.Remove(thing);
            bare.ExceptWith(worn.Keys);

            var taken = new SortedSet<int>(whole.Concat(bare).Concat(worn.Keys));
            foreach (int thing in taken.ToArray())
            {
                if (whole.Contains(thing))
                {
                    ReadOnlySpan<byte> bytes = _level[thing];
                    for (int n = 0; n < Parts(bytes); n++) if (Near(bytes, 4 + 12 * n) is >= 0 and var part) taken.Add(part);
                }
                else taken.Add(PlaceOf(thing));
                if (worn.TryGetValue(thing, out int look)) taken.Add(look);
            }
            var outside = new List<(string file, long id)>();
            Follow(taken, outside);
            // The engine looks for the list of contents at number 1.
            if (_level.Find(1) is >= 0 and var first && taken.Contains(first)) throw new InvalidDataException("the first object of the level can't come along");

            Save(path, name, taken, whole, worn, outside);
            return got;
        }

        /// <summary>It points at something that is in one of the game's files. What Unity itself brings isn't counted.</summary>
        private bool IsThere(ReadOnlySpan<byte> bytes, int at)
        {
            var (file, id) = Reference(bytes, at);
            return id != 0 && (file == 0 ? _level.Find(id) >= 0 : Other(_level, file)?.Find(id) >= 0);
        }

        private (int shapes, int materials) TakeWhole(int root, HashSet<int> whole)
        {
            var (shapes, materials) = (0, 0);
            var next = new Stack<int>();
            next.Push(root);
            while (next.Count > 0)
            {
                int thing = next.Pop();
                whole.Add(thing);
                ReadOnlySpan<byte> bytes = _level[thing];
                for (int n = 0; n < Parts(bytes); n++)
                {
                    int part = Near(bytes, 4 + 12 * n);
                    if (part < 0) continue;
                    ReadOnlySpan<byte> its = _level[part];
                    switch (_level.ClassOf(part))
                    {
                        case Place or FlatPlace:
                            for (int c = 0; c < BitConverter.ToInt32(its[ChildrenAt..]); c++) if (Near(its, ChildrenAt + 4 + 12 * c) is >= 0 and var child) next.Push(ThingOf(child));
                            break;
                        case Shape:
                            if (IsThere(its, 12)) shapes++;
                            break;
                        case Drawn:
                            for (int m = 0; m < BitConverter.ToInt32(its[MaterialsAt..]); m++) if (IsThere(its, MaterialsAt + 4 + 12 * m)) materials++;
                            break;
                    }
                }
            }
            return (shapes, materials);
        }

        /// <summary>Finds what the taken parts point at: in the level itself, that has to come along; in other files, so that the engine can read it ahead.</summary>
        private void Follow(SortedSet<int> taken, List<(string, long)> outside)
        {
            var next = new Queue<int>(taken);
            var known = new HashSet<(string, long)>();
            var far = new Queue<(GameFile file, int n)>();
            void Point(GameFile from, int number, long id)
            {
                if (Other(from, number) is not { } other || other.Find(id) is not (>= 0 and var at) || !Things.Contains(other.ClassOf(at)) || !known.Add((other.Name, id))) return;
                outside.Add((from.Others[number - 1], id));
                if (Deep.Contains(other.ClassOf(at))) far.Enqueue((other, at));
            }
            while (next.Count > 0)
            {
                int n = next.Dequeue(), kind = _level.ClassOf(n);
                if (Plain.Contains(kind)) continue;
                ReadOnlySpan<byte> bytes = _level[n];
                for (int at = 0; at + 12 <= bytes.Length; at += 4)
                {
                    var (file, id) = Reference(bytes, at);
                    if (id <= 0 || file < 0 || file > _level.Others.Length) continue;
                    if (file > 0) Point(_level, file, id);
                    else if (_level.Find(id) is > 0 and var near && Things.Contains(_level.ClassOf(near)) && (_level.ClassOf(near) != Script || Reference(_level[near], 0).id == 0) && taken.Add(near)) next.Enqueue(near);
                }
            }
            while (far.Count > 0)
            {
                var (file, n) = far.Dequeue();
                ReadOnlySpan<byte> bytes = file[n];
                for (int at = 0; at + 12 <= bytes.Length; at += 4)
                {
                    var (number, id) = Reference(bytes, at);
                    if (id <= 0 || number < 0 || number > file.Others.Length) continue;
                    if (number > 0) Point(file, number, id);
                    else if (file.Find(id) is >= 0 and var near && Things.Contains(file.ClassOf(near)) && known.Add((file.Name, id)))
                    {
                        outside.Add((file.Name, id));
                        if (Deep.Contains(file.ClassOf(near))) far.Enqueue((file, near));
                    }
                }
            }
        }

        // ── Writing ─────────────────────────────────────────────────────────────

        private sealed class Bytes : BinaryWriter
        {
            public Bytes() : base(new MemoryStream()) { }
            public long At => BaseStream.Position;
            public void Fill(int to) { while (At % to != 0) Write((byte)0); }
            public void Name(string text) { Write(Encoding.UTF8.GetBytes(text)); Write((byte)0); }
            public void Text(string text) { byte[] bytes = Encoding.UTF8.GetBytes(text); Write(bytes.Length); Write(bytes); Fill(4); }
            public void Point(int file, long id) { Write(file); Write(id); }
            public void Big(int value) => Write(BinaryPrimitives.ReverseEndianness(value));
            public void Big(long value) => Write(BinaryPrimitives.ReverseEndianness(value));
            public byte[] All() { Flush(); return ((MemoryStream)BaseStream).ToArray(); }
        }

        private void Save(string path, string name, SortedSet<int> taken, HashSet<int> whole, Dictionary<int, int> worn, List<(string file, long id)> outside)
        {
            var others = new List<string>(_level.Others);
            int NumberOf(string file)
            {
                int n = others.FindIndex(o => string.Equals(o, file, StringComparison.OrdinalIgnoreCase));
                if (n < 0) { n = others.Count; others.Add(file); }
                return n + 1;
            }
            var pointers = outside.Select(o => (NumberOf(o.file), o.id)).Distinct().ToList();

            // The objects.
            using var data = new Bytes();
            var list = new List<(long id, long at, int size, int type)>();
            void Add(long id, int type, Action write)
            {
                data.Fill(16);
                long from = data.At;
                write();
                list.Add((id, from, (int)(data.At - from), type));
            }
            var tops = new List<long>();
            foreach (int n in taken) if (_level.ClassOf(n) is Place or FlatPlace && ParentOf(n) < 0) tops.Add(_level.IdOf(ThingOf(n)));
            Add(1, _level.Types, () =>
            {
                data.Text(name);
                data.Write(taken.Count + pointers.Count);
                foreach (int n in taken) data.Point(0, _level.IdOf(n));
                foreach (var (file, id) in pointers) data.Point(file, id);
                data.Write(tops.Count);
                for (int n = 0; n < tops.Count; n++)
                {
                    data.Text($"{name}/{n:0000}");
                    data.Write(0);
                    data.Write(n == 0 ? taken.Count + pointers.Count : 0); // all of it with the first one: they are always opened together
                    data.Point(0, tops[n]);
                }
                data.Write(0); data.Write(0); data.Point(0, 0); // no main one
                data.Write(1);
                data.Text(name);
                data.Write(0);
                data.Write(0); // it isn't a level
                data.Write(0);
                data.Write(7);
                data.Write(0);
            });
            foreach (int n in taken) Add(_level.IdOf(n), _level.TypeOf(n), () => WriteOne(data, n, taken, whole, worn));
            byte[] objects = data.All();

            // What the engine reads first.
            using var head = new Bytes();
            head.Name(_level.Unity);
            head.Write(_level.Platform);
            head.Write((byte)0);
            head.Write(_level.Types + 1);
            head.Write(_level.TypeBytes);
            head.Write(Bundle);
            head.Write((byte)0);
            head.Write((short)-1);
            head.Write(Convert.FromHexString(BundleType));
            head.Write(list.Count);
            head.Fill(4); // the same as in the file: the 48 bytes before it are a multiple of 4
            foreach (var (id, at, size, type) in list) { head.Write(id); head.Write(at); head.Write(size); head.Write(type); }
            head.Write(_level.ScriptBytes);
            head.Write(others.Count);
            head.Write(_level.OtherBytes);
            foreach (string other in others.Skip(_level.Others.Length)) { head.Name(""); head.Write(new byte[20]); head.Name(other); }
            head.Write(_level.LastBytes);
            byte[] first = head.All();

            using var file = new Bytes();
            long begins = 48 + first.Length + 15 & ~15L, all = begins + objects.Length;
            file.Big(0); file.Big(0); file.Big(22); file.Big(0);
            file.Write(0);
            file.Big(first.Length); file.Big(all); file.Big(begins); file.Big(0L);
            file.Write(first);
            file.Fill(16);
            file.Write(objects);
            byte[] inside = file.All();

            // Around that, the file that holds it.
            using var index = new Bytes();
            index.Write(new byte[16]);
            index.Big(1); index.Big(inside.Length); index.Big(inside.Length); index.Write((short)0);
            index.Big(1); index.Big(0L); index.Big((long)inside.Length); index.Big(4); index.Name("CAB-" + name);
            byte[] about = index.All();
            using var bundle = new Bytes();
            bundle.Name("UnityFS");
            bundle.Big(8);
            bundle.Name("5.x.x");
            bundle.Name(_level.Unity);
            long sizeAt = bundle.At;
            bundle.Big(0L);
            bundle.Big(about.Length); bundle.Big(about.Length);
            bundle.Big(0x40 | 0x200); // nothing is packed, and the contents begin at a multiple of 16
            bundle.Fill(16);
            bundle.Write(about);
            bundle.Fill(16);
            bundle.Write(inside);
            long total = bundle.At;
            bundle.BaseStream.Position = sizeAt;
            bundle.Big(total);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, bundle.All());
        }

        /// <summary>As it is in the level, but nothing knows of children or parts that stay behind.</summary>
        private void WriteOne(Bytes to, int n, SortedSet<int> taken, HashSet<int> whole, Dictionary<int, int> worn)
        {
            ReadOnlySpan<byte> bytes = _level[n];
            int kind = _level.ClassOf(n);
            if (kind == Object && !whole.Contains(n))
            {
                int place = PlaceOf(n);
                bool look = worn.TryGetValue(n, out int part);
                to.Write(look ? 2 : 1);
                to.Point(0, _level.IdOf(place));
                if (look) to.Point(0, _level.IdOf(part));
                to.Write(bytes[(4 + 12 * Parts(bytes))..]);
                return;
            }
            if (kind is Place or FlatPlace && !whole.Contains(ThingOf(n)))
            {
                int count = BitConverter.ToInt32(bytes[ChildrenAt..]);
                var kept = new List<long>();
                for (int c = 0; c < count; c++) if (Near(bytes, ChildrenAt + 4 + 12 * c) is >= 0 and var child && taken.Contains(child)) kept.Add(_level.IdOf(child));
                to.Write(bytes[..ChildrenAt]);
                to.Write(kept.Count);
                foreach (long id in kept) to.Point(0, id);
                to.Write(bytes[(ChildrenAt + 4 + 12 * count)..]);
                return;
            }
            to.Write(bytes);
        }

        public void Dispose()
        {
            _level.Dispose();
            foreach (GameFile file in _files.Values) file?.Dispose();
        }
    }
}
