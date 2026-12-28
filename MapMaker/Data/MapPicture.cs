using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;

namespace MapMaker.Data
{
    /// <summary>Which part of the world a picture shows. North is up. All floors of a map have the same one, so that they lie exactly above each other.</summary>
    public readonly record struct MapView(float MiddleX, float MiddleZ, float PerMetre, int Width, int Height)
    {
        /// <summary>Where a place in the world is in the picture: pixels from the left and from the top.</summary>
        public (float x, float y) At(float x, float z) => ((x - MiddleX) * PerMetre + Width / 2f, Height / 2f - (z - MiddleZ) * PerMetre);
        /// <summary>And back.</summary>
        public (float x, float z) World(float x, float y) => ((x - Width / 2f) / PerMetre + MiddleX, (Height / 2f - y) / PerMetre + MiddleZ);
        public float MetresWide => Width / PerMetre;
        public float MetresHigh => Height / PerMetre;
    }

    /// <summary>A finished picture. Rgba: four bytes per pixel, the top row first.</summary>
    public sealed record MapImage(int Floor, MapView View, byte[] Rgba)
    {
        public int Width => View.Width;
        public int Height => View.Height;

        /// <summary>The same with the bottom row first, for Unity.</summary>
        public byte[] BottomFirst()
        {
            var turned = new byte[Rgba.Length];
            int row = Width * 4;
            for (int y = 0; y < Height; y++) Buffer.BlockCopy(Rgba, y * row, turned, (Height - 1 - y) * row, row);
            return turned;
        }

        private byte[] _levels;

        /// <summary>
        /// For a texture that is also seen small: as <see cref="BottomFirst"/>, and behind it the same picture half as big, a quarter as big and so on,
        /// down to one pixel. Made once; ask for it on the thread that drew it, and it is ready for the game's own.
        /// </summary>
        public byte[] Levels()
        {
            if (_levels != null) return _levels;
            int all = 0, w = Width, h = Height;
            for (int a = w, b = h; ; a = Math.Max(1, a / 2), b = Math.Max(1, b / 2)) { all += a * b * 4; if (a == 1 && b == 1) break; }
            var to = new byte[all];
            BottomFirst().CopyTo(to, 0);
            for (int from = 0, at = w * h * 4; w > 1 || h > 1;)
            {
                int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2), right = w > 1 ? 4 : 0, up = h > 1 ? w * 4 : 0;
                for (int y = 0; y < nh; y++)
                    for (int x = 0; x < nw; x++)
                        for (int c = 0; c < 4; c++)
                        {
                            int a = from + ((h > 1 ? y * 2 : 0) * w + (w > 1 ? x * 2 : 0)) * 4 + c;
                            to[at + (y * nw + x) * 4 + c] = (byte)((to[a] + to[a + right] + to[a + up] + to[a + right + up] + 2) / 4);
                        }
                (from, at, w, h) = (at, at + nw * nh * 4, nw, nh);
            }
            return _levels = to;
        }

        internal static readonly byte[] PngStart = { 137, 80, 78, 71, 13, 10, 26, 10 };

        /// <param name="note">A word, a zero and a text, to be kept in the file.</param>
        public byte[] Png(string note = null)
        {
            var rows = new byte[Height * (Width * 3 + 1)];
            for (int y = 0, to = 0, from = 0; y < Height; y++)
            {
                rows[to++] = 1; // each byte as the difference with the pixel before it: packs better
                for (int x = 0; x < Width; x++, from += 4)
                    for (int c = 0; c < 3; c++) rows[to++] = (byte)(Rgba[from + c] - (x > 0 ? Rgba[from + c - 4] : 0));
            }
            using var packed = new MemoryStream();
            using (var zip = new ZLibStream(packed, CompressionLevel.Fastest, true)) zip.Write(rows);
            using var file = new MemoryStream();
            file.Write(PngStart);
            var head = new byte[13];
            BigEndian(head, 0, (uint)Width);
            BigEndian(head, 4, (uint)Height);
            (head[8], head[9]) = (8, 2); // eight bits, red green blue
            Chunk(file, "IHDR", head);
            if (note != null) Chunk(file, "tEXt", System.Text.Encoding.ASCII.GetBytes(note));
            Chunk(file, "IDAT", packed.ToArray());
            Chunk(file, "IEND", Array.Empty<byte>());
            return file.ToArray();
        }

        private static void Chunk(Stream file, string name, byte[] data)
        {
            var all = new byte[data.Length + 12];
            BigEndian(all, 0, (uint)data.Length);
            for (int n = 0; n < 4; n++) all[4 + n] = (byte)name[n];
            data.CopyTo(all, 8);
            BigEndian(all, data.Length + 8, Sum(all, 4, data.Length + 4));
            file.Write(all);
        }

        /// <summary>The check number behind each part of a png.</summary>
        internal static uint Sum(byte[] of, int from, int length)
        {
            uint sum = 0xFFFFFFFF;
            for (int n = from; n < from + length; n++)
            {
                sum ^= of[n];
                for (int bit = 0; bit < 8; bit++) sum = (sum & 1) != 0 ? (sum >> 1) ^ 0xEDB88320 : sum >> 1;
            }
            return ~sum;
        }

        private static void BigEndian(byte[] to, int at, uint value) { for (int n = 0; n < 4; n++) to[at + n] = (byte)(value >> (24 - 8 * n)); }
    }

    /// <summary>
    /// Draws a map from above as the game's own maps look on the truck's screen: a photo at night with the roof off and
    /// all lamps on. Made from the map alone, without Unity, so every player's PC makes the same one. Takes some tenths
    /// of a second: call it from another thread. How the game does it: Tools/HOW-TRUCKMAP.md
    /// </summary>
    public static class MapPicture
    {
        /// <summary>As the game's own pictures, 16 by 9.</summary>
        public const int Width = 1680, Height = 945;
        private const float Margin = 2.2f, Closest = 60f;

        /// <summary>The floors that have rooms, from low to high; 0 is the ground floor.</summary>
        public static int[] Floors(MapData map) => map.Rooms.Select(r => r.Floor).Append(0).Distinct().OrderBy(f => f).ToArray();

        public static MapView ViewOf(MapData map, int width = Width, int height = Height)
        {
            if (map.Rooms.Count == 0) return new MapView(12f, 11.5f, height / 24f, width, height);
            float x0 = map.Rooms.Min(r => r.X), x1 = map.Rooms.Max(r => r.East), z0 = map.Rooms.Min(r => r.Z), z1 = map.Rooms.Max(r => r.North);
            float fits = MathF.Min(width / (x1 - x0 + 2f * Margin), height / (z1 - z0 + 2f * Margin));
            return new MapView((x0 + x1) / 2f, (z0 + z1) / 2f, MathF.Min(fits, Closest * height / Height), width, height);
        }

        public static MapImage Draw(MapData map, int floor) => Draw(map, floor, ViewOf(map));
        public static MapImage Draw(MapData map, int floor, MapView view)
        {
            Drawing?.Invoke(map.Name);
            return new Painter(map, floor, view).Paint();
        }

        /// <summary>For the tests: which maps are drawn.</summary>
        internal static event Action<string> Drawing;

        /// <summary>A square one of the ground floor, for a list or a card.</summary>
        public static MapImage Card(MapData map, int size = 512) => Draw(map, 0, ViewOf(map, size, size));

        private readonly record struct Light(float X, float Z, float Strength, float Range, float R, float G, float B, float High);
        private readonly record struct Box(float X0, float Z0, float X1, float Z1)
        {
            public Box Wider(float by) => new(X0 - by, Z0 - by, X1 + by, Z1 + by);
        }

        private sealed class Painter
        {
            private const byte Outdoors = 0, Inside = 1;
            private const float Cell = 1f / 7f; // the light is worked out for squares of this size
            private static readonly float[] ToLight = Enumerable.Range(0, 256).Select(n => RoomLight.Linear(n / 255f)).ToArray();
            private static readonly byte[] ToScreen = Enumerable.Range(0, 4097).Select(n => (byte)(RoomLight.Screen(n / 4096f) * 255f + 0.5f)).ToArray();

            private readonly MapData _map, _whole; // what is on this floor, and everything
            private readonly int _floor, _w, _h;
            private readonly MapView _view;
            private readonly float _s;
            private readonly TopView _top = TopView.Open();
            private readonly byte[] _colour; // what things look like in plain light
            private readonly byte[] _where;
            private readonly List<Light> _lights = new();
            private readonly List<WallPart> _parts;
            private readonly List<Block> _walls;
            private readonly List<Box> _closets = new();
            private readonly Scenery _around;
            private float[] _light; // three for each cell
            private int _lw, _lh;
            private float _lx, _lz;

            public Painter(MapData map, int floor, MapView view)
            {
                (_whole, _map, _floor, _view, _w, _h, _s) = (map, Data.Floors.On(map, floor), floor, view, view.Width, view.Height, view.PerMetre);
                (_colour, _where) = (new byte[_w * _h * 3], new byte[_w * _h]);
                _parts = Layout.GoodParts(_map);
                _walls = Layout.Blocks(_map).Where(b => b.Kind == BlockKind.Wall && b.Y0 - Layout.BaseOf(floor) < 0.5f).Select(b => b with { Y0 = b.Y0 - Layout.BaseOf(floor), Y1 = b.Y1 - Layout.BaseOf(floor) }).ToList();
                _around = floor >= 0 ? Surroundings.Plan(map) : null; // around a basement there is only earth
            }

            public MapImage Paint()
            {
                foreach (WallPart part in _parts.Where(p => p.Kind == WallKind.Closet)) _closets.Add(ClosetOf(part));
                FindLights();
                if (_floor >= 0) { Ground(); Garden(); }
                foreach (RoomData low in _whole.Rooms.Where(r => r.Floor >= 0 && r.Floor < _floor)) Fill(new Box(low.X, low.Z, low.East, low.North).Wider(Layout.Half), "floor.concrete-dark", Outdoors); // its roof
                foreach (RoomData room in _map.Rooms) Fill(new Box(room.X, room.Z, room.East, room.North), "floor." + Looks.Ground(room.Ground).Id, Inside, room.GroundTint);
                foreach (WallPart part in _parts.Where(p => p.Kind == WallKind.Closet)) if (Layout.InsideOf(_map, part) is var closet) Fill(ClosetOf(part), "floor." + Looks.Ground(closet.Ground).Id, Inside, closet.GroundTint);
                foreach (ItemData stairs in Stairs.From(_whole, _floor)) Steps(stairs, false);
                foreach (ItemData stairs in Stairs.From(_whole, _floor - 1)) Steps(stairs, true);
                Things();
                SpreadLight();
                var rgba = new byte[_w * _h * 4];
                Shine(rgba);
                Walls(rgba);
                Glow(rgba);
                return new MapImage(_floor, _view, rgba);
            }

            // ── Ground and floors ───────────────────────────────────────────────

            /// <summary>The pixels of a part of the world, inside the picture.</summary>
            private (int x0, int y0, int x1, int y1) Pixels(Box b)
            {
                var (x0, y0) = _view.At(b.X0, b.Z1);
                var (x1, y1) = _view.At(b.X1, b.Z0);
                return (Math.Clamp((int)MathF.Round(x0), 0, _w), Math.Clamp((int)MathF.Round(y0), 0, _h), Math.Clamp((int)MathF.Round(x1), 0, _w), Math.Clamp((int)MathF.Round(y1), 0, _h));
            }

            private static int Repeat(float at, float size, int pixels)
            {
                float part = at / size;
                return Math.Min((int)((part - MathF.Floor(part)) * pixels), pixels - 1);
            }

            private void Fill(Box area, string look, byte where, string tint = null)
            {
                TopPicture tile = _top.Get(look) ?? _top.Get("floor.wood");
                var (x0, y0, x1, y1) = Pixels(area);
                if (x1 <= x0) return;
                var columns = new int[x1 - x0];
                for (int x = x0; x < x1; x++) columns[x - x0] = Repeat(_view.World(x + 0.5f, 0f).x, tile.Wide, tile.Width);
                // A small picture skips pixels of the tile, so take the middle of a few of them.
                int step = Math.Max(1, (int)(tile.Width / tile.Wide / _s)), over = Paints.Over(0xFFFFFF, tint);
                for (int y = y0; y < y1; y++)
                {
                    int row = tile.Height - 1 - Repeat(_view.World(0f, y + 0.5f).z, tile.High, tile.Height);
                    for (int x = x0, to = (y * _w + x0) * 3; x < x1; x++, to += 3)
                    {
                        int r = 0, g = 0, b = 0;
                        for (int n = 0; n < step; n++)
                        {
                            int c = tile.At((columns[x - x0] + n) % tile.Width, (row + n) % tile.Height);
                            if (c < 0) continue;
                            (r, g, b) = (r + tile.Colours[c], g + tile.Colours[c + 1], b + tile.Colours[c + 2]);
                        }
                        (_colour[to], _colour[to + 1], _colour[to + 2]) = ((byte)(r / step * (over >> 16) / 255), (byte)(g / step * (over >> 8 & 255) / 255), (byte)(b / step * (over & 255) / 255));
                        _where[y * _w + x] = where;
                    }
                }
            }

            private void Ground()
            {
                if (_around == null) { Fill(new Box(-999f, -999f, 999f, 999f), "floor.concrete-dark", Outdoors); return; }
                foreach (Patch patch in _around.Ground) Land(patch.Area, patch.Look, patch.Look == _around.Theme.Road ? _around.RoadPaint : _around.Paint);
                foreach (Block slab in _around.Slabs.OrderBy(s => s.Y1)) Land(new Area(slab.X0, slab.Z0, slab.X1, slab.Z1), slab.Look, _around.RoadPaint);
                if (_whole.Shell != null)
                    foreach (Block b in Shell.Blocks(_whole).Where(b => b.Kind == BlockKind.Floor && b.Floor == 0 && b.Y1 is > -0.05f and < 0.05f)) Fill(new Box(b.X0, b.Z0, b.X1, b.Z1), "floor." + Looks.Ground(b.Look).Id, Outdoors);
            }

            /// <summary>Ground that is mixed out of four textures.</summary>
            private void Land(Area area, string look, Func<float, float, (float r, float g, float b)> paint)
            {
                var tiles = new TopPicture[4];
                for (int n = 0; n < 4; n++) tiles[n] = _top.Get($"land.{look}.{n}");
                if (tiles[0] == null) return;
                var (x0, y0, x1, y1) = Pixels(new Box(area.X0, area.Z0, area.X1, area.Z1));
                if (x1 <= x0 || y1 <= y0) return;
                const int every = 8; // how much there is of each changes slowly
                int across = (x1 - x0) / every + 2, down = (y1 - y0) / every + 2;
                var parts = new (float r, float g, float b)[across * down];
                for (int j = 0; j < down; j++)
                    for (int i = 0; i < across; i++)
                    {
                        var (x, z) = _view.World(x0 + i * every, y0 + j * every);
                        parts[j * across + i] = paint(x, z);
                    }
                Parallel.For(y0, y1, y =>
                {
                    int j = (y - y0) / every;
                    float fy = (y - y0) % every / (float)every;
                    float z = _view.World(0f, y + 0.5f).z;
                    int row = tiles[0].Height - 1 - Repeat(z, tiles[0].High, tiles[0].Height);
                    for (int x = x0; x < x1; x++)
                    {
                        int i = (x - x0) / every, at = j * across + i, to = (y * _w + x) * 3;
                        float fx = (x - x0) % every / (float)every;
                        var (a, b, c, d) = (parts[at], parts[at + 1], parts[at + across], parts[at + across + 1]);
                        float Mix(float p, float q, float r, float s) => (p + (q - p) * fx) * (1f - fy) + (r + (s - r) * fx) * fy;
                        float second = Mix(a.r, b.r, c.r, d.r), third = Mix(a.g, b.g, c.g, d.g), fourth = Mix(a.b, b.b, c.b, d.b);
                        float first = MathF.Max(0f, 1f - second - third - fourth), all = first + second + third + fourth;
                        int column = Repeat(_view.World(x + 0.5f, 0f).x, tiles[0].Wide, tiles[0].Width);
                        float red = 0f, green = 0f, blue = 0f;
                        void Add(TopPicture tile, float part)
                        {
                            if (part <= 0f || tile.At(column, row) is var n && n < 0) return;
                            (red, green, blue) = (red + tile.Colours[n] * part, green + tile.Colours[n + 1] * part, blue + tile.Colours[n + 2] * part);
                        }
                        Add(tiles[0], first); Add(tiles[1], second); Add(tiles[2], third); Add(tiles[3], fourth);
                        (_colour[to], _colour[to + 1], _colour[to + 2]) = ((byte)Math.Clamp(red / all, 0f, 255f), (byte)Math.Clamp(green / all, 0f, 255f), (byte)Math.Clamp(blue / all, 0f, 255f));
                        _where[y * _w + x] = Outdoors;
                    }
                });
            }

            /// <summary>Stairs that go up from this floor; or those that come up here, which get lost in the dark below.</summary>
            private void Steps(ItemData stairs, bool down)
            {
                List<Area> holes = Stairs.Get(stairs) == null ? new() : Stairs.Holes(stairs).ToList();
                if (holes.Count == 0) return;
                if (down) foreach (Area hole in holes) Shade(hole, (_, _) => 0f);
                foreach (Flight flight in Stairs.Flights(stairs))
                {
                    Area a = flight.Area;
                    bool alongZ = flight.Way % 2 == 0;
                    float from = flight.Way switch { 0 => a.Z0, 1 => a.X0, 2 => a.Z1, _ => a.X1 }, length = alongZ ? a.Z1 - a.Z0 : a.X1 - a.X0;
                    if (!down) Fill(new Box(a.X0, a.Z0, a.X1, a.Z1), "floor.wood", Inside);
                    Shade(a, (x, z) =>
                    {
                        float at = MathF.Abs((alongZ ? z : x) - from) / length, high = flight.From, edge = 1f;
                        if (flight.Steps > 0)
                        {
                            float step = at * flight.Steps, part = step - MathF.Floor(step);
                            high += (flight.To - flight.From) * MathF.Ceiling(step) / flight.Steps;
                            edge = part < 0.14f ? 0.35f : part > 0.86f ? 1.25f : 1f; // the front edge of the next one, and its shadow
                        }
                        high /= Layout.Storey;
                        if (!down) return edge * (0.55f + 0.35f * high);
                        return holes.Exists(h => x > h.X0 && x < h.X1 && z > h.Z0 && z < h.Z1) ? edge * high * high * 0.8f : -1f;
                    }, down);
                }
            }

            /// <summary>Makes a part of the floor darker. Below 0 it stays as it is.</summary>
            /// <param name="wood">First gives it the colour of the steps.</param>
            private void Shade(Area area, Func<float, float, float> how, bool wood = false)
            {
                var (x0, y0, x1, y1) = Pixels(new Box(area.X0, area.Z0, area.X1, area.Z1));
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        var (wx, wz) = _view.World(x + 0.5f, y + 0.5f);
                        float part = how(wx, wz);
                        if (part < 0f) continue;
                        int to = (y * _w + x) * 3;
                        if (wood) (_colour[to], _colour[to + 1], _colour[to + 2]) = (120, 78, 48);
                        for (int c = 0; c < 3; c++) _colour[to + c] = (byte)MathF.Min(255f, _colour[to + c] * part);
                        _where[y * _w + x] = Inside;
                    }
            }

            // ── Things ──────────────────────────────────────────────────────────

            private void Garden()
            {
                if (_around != null)
                    foreach (Placed p in _around.Pieces.Where(p => !p.Asset.EndsWith("-far")).OrderBy(p => p.Y + Surroundings.Piece(p.Asset).Height * p.Size))
                        Stamp(p.Asset, p.X, p.Z, p.Angle, p.Size, false);
                TruckPlace truck = TruckPlace.Of(_map);
                Stamp("truck", truck.X, truck.Z, truck.Angle, 1f, false);
            }

            private void Things()
            {
                // The higher one is drawn later. Of a chair the seat counts: its back may stick out above the table it stands at.
                float HighOf(ItemData i)
                {
                    if (Catalog.Get(i.Asset) is not { } a) return i.Y;
                    return i.Y + a.Height * i.Size * (a.Group == "Seats" ? 0.5f : 1f);
                }
                foreach (ItemData item in Hideout.InSight(_map.Items).OrderBy(HighOf))
                {
                    Asset asset = Catalog.Get(item.Asset);
                    if (asset == null || Barrier.IsBox(item)) continue; // an invisible wall stays a secret
                    if (asset.Stands != Stands.Ceiling && item.Y < 1.6f) Shadow(item, asset);
                    Stamp(item.Asset, item.X, item.Z, item.Angle, item.Size, item.Mirror);
                }
                // The usual lamp isn't drawn: its shade would only hide what is under it.
                foreach (RoomData room in _map.Rooms.Where(r => !r.OwnLight && r.LampStyle != null))
                    foreach (Layout.LampSpot lamp in Layout.LampSpots(room)) Stamp(room.LampStyle, lamp.X, lamp.Z, 0f, 1f, false);
            }

            /// <summary>Draws something from above, turned and as big as it is.</summary>
            private void Stamp(string id, float atX, float atZ, float angle, float size, bool mirror)
            {
                TopPicture p = _top.Get(id);
                if (p == null) return;
                float wide = p.Wide * size, high = p.High * size;
                var (sin, cos) = MathF.SinCos(angle * MathF.PI / 180f);
                float halfX = (wide * MathF.Abs(cos) + high * MathF.Abs(sin)) / 2f, halfZ = (wide * MathF.Abs(sin) + high * MathF.Abs(cos)) / 2f;
                var (left, up) = _view.At(atX - halfX, atZ + halfZ);
                var (right, down) = _view.At(atX + halfX, atZ - halfZ);
                int x0 = Math.Max(0, (int)MathF.Floor(left)), y0 = Math.Max(0, (int)MathF.Floor(up)), x1 = Math.Min(_w, (int)MathF.Ceiling(right)), y1 = Math.Min(_h, (int)MathF.Ceiling(down));
                float perX = p.Width / wide, perZ = p.Height / high;
                // More samples when many pixels of the picture end up in one of ours.
                int n = Math.Clamp((int)MathF.Ceiling(MathF.Max(perX, perZ) / _s) + 1, 2, 5);
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++)
                    {
                        int r = 0, g = 0, b = 0, hit = 0;
                        for (int j = 0; j < n; j++)
                            for (int i = 0; i < n; i++)
                            {
                                var (wx, wz) = _view.World(x + (i + 0.5f) / n, y + (j + 0.5f) / n);
                                float dx = wx - atX, dz = wz - atZ, own = dx * cos - dz * sin, ahead = dx * sin + dz * cos;
                                int c = p.At((int)MathF.Floor(((mirror ? -own : own) + wide / 2f) * perX), (int)MathF.Floor((high / 2f - ahead) * perZ));
                                if (c < 0) continue;
                                (r, g, b) = (r + p.Colours[c], g + p.Colours[c + 1], b + p.Colours[c + 2]);
                                hit++;
                            }
                        if (hit == 0) continue;
                        int to = (y * _w + x) * 3, all = n * n, rest = all - hit;
                        _colour[to] = (byte)((r + _colour[to] * rest) / all);
                        _colour[to + 1] = (byte)((g + _colour[to + 1] * rest) / all);
                        _colour[to + 2] = (byte)((b + _colour[to + 2] * rest) / all);
                    }
            }

            /// <summary>The shadow a thing throws on what is under it, away from the lamp that is nearest.</summary>
            private void Shadow(ItemData item, Asset asset)
            {
                TopPicture p = _top.Get(item.Asset);
                float tall = MathF.Min(asset.Height * item.Size, 2f);
                if (p == null || tall < 0.06f) return;
                float away = 9f, sx = 0f, sz = 0f;
                RoomData room = Layout.RoomAt(_map, item);
                foreach (Light lamp in _lights)
                {
                    float dx = item.X - lamp.X, dz = item.Z - lamp.Z, d = MathF.Sqrt(dx * dx + dz * dz);
                    if (lamp.High < item.Y + tall + 0.1f || d >= away || Layout.RoomAt(_map, lamp.X, lamp.Z, _floor) != room) continue;
                    float reach = MathF.Min(0.45f, tall * d / (lamp.High - item.Y - tall * 0.5f) * 0.45f);
                    (away, sx, sz) = (d, d < 0.01f ? 0f : dx / d * reach, d < 0.01f ? 0f : dz / d * reach);
                }
                int soft = Math.Max(1, (int)MathF.Round((0.03f + tall * 0.07f) * _s)), pad = soft * 2 + 1;
                float wide = p.Wide * item.Size, high = p.High * item.Size;
                var (sin, cos) = MathF.SinCos(item.Angle * MathF.PI / 180f);
                float halfX = (wide * MathF.Abs(cos) + high * MathF.Abs(sin)) / 2f, halfZ = (wide * MathF.Abs(sin) + high * MathF.Abs(cos)) / 2f, atX = item.X + sx, atZ = item.Z + sz;
                var (left, up) = _view.At(atX - halfX, atZ + halfZ);
                int w = (int)(halfX * 2f * _s) + 2 * pad + 1, h = (int)(halfZ * 2f * _s) + 2 * pad + 1, x0 = (int)left - pad, y0 = (int)up - pad;
                if (w > 2000 || h > 2000) return;
                float[] mask = new float[w * h], other = new float[w * h];
                for (int y = pad; y < h - pad; y++)
                    for (int x = pad; x < w - pad; x++)
                    {
                        var (wx, wz) = _view.World(x0 + x + 0.5f, y0 + y + 0.5f);
                        float dx = wx - atX, dz = wz - atZ, own = dx * cos - dz * sin, ahead = dx * sin + dz * cos;
                        if (p.At((int)MathF.Floor(((item.Mirror ? -own : own) + wide / 2f) * p.Width / wide), (int)MathF.Floor((high / 2f - ahead) * p.Height / high)) >= 0) mask[y * w + x] = 1f;
                    }
                for (int n = 0; n < 2; n++) { Blur(mask, other, w, h, soft, 1, w); Blur(other, mask, h, w, soft, w, 1); }
                float dark = 0.35f + 0.25f * MathF.Min(1f, tall);
                for (int y = Math.Max(0, -y0); y < h && y0 + y < _h; y++)
                    for (int x = Math.Max(0, -x0); x < w && x0 + x < _w; x++)
                    {
                        float m = mask[y * w + x];
                        if (m <= 0.004f) continue;
                        int to = ((y0 + y) * _w + x0 + x) * 3;
                        for (int c = 0; c < 3; c++) _colour[to + c] = (byte)(_colour[to + c] * (1f - dark * m));
                    }
            }

            /// <summary>Each value becomes the average of those beside it, in one direction.</summary>
            private static void Blur(float[] from, float[] to, int length, int lines, int reach, int step, int next)
            {
                float part = 1f / (reach * 2 + 1);
                for (int line = 0; line < lines; line++)
                {
                    int start = line * next;
                    float sum = 0f;
                    for (int n = 0; n <= reach && n < length; n++) sum += from[start + n * step];
                    for (int n = 0; n < length; n++)
                    {
                        to[start + n * step] = sum * part;
                        if (n + reach + 1 < length) sum += from[start + (n + reach + 1) * step];
                        if (n - reach >= 0) sum -= from[start + (n - reach) * step];
                    }
                }
            }

            // ── Light ───────────────────────────────────────────────────────────

            private void FindLights()
            {
                void Add(float x, float z, float strength, float range, Glow glow, float high)
                {
                    var (r, g, b) = glow.Tint is { } tint ? (tint.R, tint.G, tint.B) : RoomLight.LampColour;
                    // Its colour as an amount of light, and a bit less strong than that.
                    _lights.Add(new Light(x, z, strength * glow.Times, range, MathF.Pow(r, 1.6f), MathF.Pow(g, 1.6f), MathF.Pow(b, 1.6f), high));
                }
                foreach (RoomData room in _map.Rooms.Where(r => !r.OwnLight))
                    foreach (Layout.LampSpot lamp in Layout.LampSpots(room))
                    {
                        var (strength, range) = RoomLight.LampFor(lamp.Width, lamp.Depth);
                        Add(lamp.X, lamp.Z, strength, range, room.Glow, 2.4f);
                    }
                foreach (ItemData item in _map.Items)
                {
                    if (!Wiring.IsLamp(item.Asset)) continue;
                    bool ceiling = Catalog.Get(item.Asset)?.Stands == Stands.Ceiling;
                    Add(item.X, item.Z, ceiling ? 1.4f : 0.8f, ceiling ? 6.5f : 3.6f, item.Glow, ceiling ? 2.4f : item.Y + Layout.SizeOf(item).height);
                }
            }

            /// <summary>How much light falls where: walls and closed doors stop it, windows and passages don't.</summary>
            private void SpreadLight()
            {
                float x0 = _view.World(0f, 0f).x, z0 = _view.World(0f, _h).z;
                (_lx, _lz) = (x0, z0);
                (_lw, _lh) = ((int)(_view.MetresWide / Cell) + 2, (int)(_view.MetresHigh / Cell) + 2);
                float[] fresh = new float[_lw * _lh * 3];
                var stops = _walls.Where(b => b.Y1 > 1.9f).Select(b => new Box(b.X0, b.Z0, b.X1, b.Z1)).ToList();
                foreach (WallPart part in _parts)
                    if (part.Kind is WallKind.Door or WallKind.Closet) stops.Add(Across(part, Layout.WidthOf(part) / 2f, Layout.Half));
                var solid = new bool[_lw * _lh];
                foreach (Box b in stops)
                    for (int j = Math.Max(0, (int)((b.Z0 - z0) / Cell)); j < _lh && z0 + j * Cell < b.Z1; j++)
                        for (int i = Math.Max(0, (int)((b.X0 - x0) / Cell)); i < _lw && x0 + i * Cell < b.X1; i++)
                            if (x0 + (i + 0.5f) * Cell is var cx && z0 + (j + 0.5f) * Cell is var cz && cx > b.X0 && cx < b.X1 && cz > b.Z0 && cz < b.Z1) solid[j * _lw + i] = true;

                var shone = new List<(Light lamp, Box[] near)>();
                foreach (Light lamp in _lights)
                    shone.Add((lamp, stops.Where(b => b.X1 > lamp.X - lamp.Range && b.X0 < lamp.X + lamp.Range && b.Z1 > lamp.Z - lamp.Range && b.Z0 < lamp.Z + lamp.Range).ToArray()));
                Parallel.For(0, _lh, j =>
                {
                    float z = z0 + (j + 0.5f) * Cell;
                    foreach (var (lamp, near) in shone)
                    {
                        float dz = z - lamp.Z;
                        if (MathF.Abs(dz) >= lamp.Range) continue;
                        float reach = MathF.Sqrt(lamp.Range * lamp.Range - dz * dz);
                        for (int i = Math.Max(0, (int)((lamp.X - reach - x0) / Cell)); i < _lw && x0 + i * Cell < lamp.X + reach; i++)
                        {
                            if (solid[j * _lw + i]) continue;
                            float x = x0 + (i + 0.5f) * Cell, dx = x - lamp.X, d = MathF.Sqrt(dx * dx + dz * dz);
                            float fade = MathF.Max(0f, 1f - d * d / (lamp.Range * lamp.Range));
                            float strong = lamp.Strength * 1.25f * fade * fade / (1f + d * d * 0.36f);
                            if (strong < 0.004f) continue;
                            int open = 0;
                            for (int n = 0; n < 4; n++)
                                if (!Blocked(near, lamp.X + ((n & 1) == 0 ? -0.09f : 0.09f), lamp.Z + (n < 2 ? -0.09f : 0.09f), x, z)) open++;
                            if (open == 0) continue;
                            strong *= open / 4f;
                            int to = (j * _lw + i) * 3;
                            fresh[to] += strong * lamp.R;
                            fresh[to + 1] += strong * lamp.G;
                            fresh[to + 2] += strong * lamp.B;
                        }
                    }
                });
                // The squares in a wall take over what is beside them, so that no dark edge shows along the walls.
                _light = (float[])fresh.Clone();
                for (int j = 0; j < _lh; j++)
                    for (int i = 0; i < _lw; i++)
                    {
                        if (!solid[j * _lw + i]) continue;
                        float r = 0f, g = 0f, b = 0f;
                        int all = 0;
                        for (int v = Math.Max(0, j - 1); v <= Math.Min(_lh - 1, j + 1); v++)
                            for (int u = Math.Max(0, i - 1); u <= Math.Min(_lw - 1, i + 1); u++)
                            {
                                int from = v * _lw + u;
                                if (solid[from] || fresh[from * 3] + fresh[from * 3 + 1] + fresh[from * 3 + 2] < 0.01f) continue;
                                (r, g, b) = (r + fresh[from * 3], g + fresh[from * 3 + 1], b + fresh[from * 3 + 2]);
                                all++;
                            }
                        if (all > 0) (_light[(j * _lw + i) * 3], _light[(j * _lw + i) * 3 + 1], _light[(j * _lw + i) * 3 + 2]) = (r / all, g / all, b / all);
                    }
            }

            /// <summary>Whether a line crosses one of the boxes.</summary>
            private static bool Blocked(Box[] boxes, float ax, float az, float bx, float bz)
            {
                float dx = bx - ax, dz = bz - az, ix = dx == 0f ? 1e9f : 1f / dx, iz = dz == 0f ? 1e9f : 1f / dz;
                foreach (Box b in boxes)
                {
                    float x0 = (b.X0 - ax) * ix, x1 = (b.X1 - ax) * ix, z0 = (b.Z0 - az) * iz, z1 = (b.Z1 - az) * iz;
                    float from = MathF.Max(MathF.Min(x0, x1), MathF.Min(z0, z1)), to = MathF.Min(MathF.Max(x0, x1), MathF.Max(z0, z1));
                    if (to >= MathF.Max(from, 0f) && from < 0.999f) return true;
                }
                return false;
            }

            private (float r, float g, float b) LightAt(float x, float z)
            {
                float u = Math.Clamp((x - _lx) / Cell - 0.5f, 0f, _lw - 1.001f), v = Math.Clamp((z - _lz) / Cell - 0.5f, 0f, _lh - 1.001f);
                int i = (int)u, j = (int)v, a = (j * _lw + i) * 3, c = a + _lw * 3;
                float fx = u - i, fz = v - j, p = (1f - fx) * (1f - fz), q = fx * (1f - fz), r = (1f - fx) * fz, s = fx * fz;
                return (_light[a] * p + _light[a + 3] * q + _light[c] * r + _light[c + 3] * s,
                    _light[a + 1] * p + _light[a + 4] * q + _light[c + 1] * r + _light[c + 4] * s,
                    _light[a + 2] * p + _light[a + 5] * q + _light[c + 2] * r + _light[c + 5] * s);
            }

            private static byte Screen(float light) => ToScreen[(int)(Math.Clamp(light, 0f, 1f) * 4096f)];
            /// <summary>Bright light doesn't become plain white at once, as in a photo.</summary>
            private static float Photo(float light) => light * (1f + light * 0.12f) / (1f + light * 0.55f);

            private void Shine(byte[] rgba)
            {
                Area house = _map.Rooms.Count == 0 ? new Area(8f, 8f, 14f, 15f) : new Area(_map.Rooms.Min(r => r.X), _map.Rooms.Min(r => r.Z), _map.Rooms.Max(r => r.East), _map.Rooms.Max(r => r.North));
                Parallel.For(0, _h, y =>
                {
                    float z = _view.World(0f, y + 0.5f).z;
                    for (int x = 0; x < _w; x++)
                    {
                        int from = (y * _w + x) * 3, to = (y * _w + x) * 4;
                        float wx = _view.World(x + 0.5f, 0f).x;
                        var (r, g, b) = LightAt(wx, z);
                        if (_where[y * _w + x] == Inside) (r, g, b) = (r + 0.05f, g + 0.05f, b + 0.055f);
                        else
                        {
                            // The garden lies in the dark, and further away there is nothing to see.
                            float night = Math.Clamp(1.35f - Surroundings.Away(house, wx, z) / 11f, 0f, 1f);
                            (r, g, b) = ((r * 0.25f + 0.085f) * night, (g * 0.25f + 0.091f) * night, (b * 0.25f + 0.106f) * night);
                        }
                        rgba[to] = Screen(Photo(ToLight[_colour[from]] * r));
                        rgba[to + 1] = Screen(Photo(ToLight[_colour[from + 1]] * g));
                        rgba[to + 2] = Screen(Photo(ToLight[_colour[from + 2]] * b));
                        rgba[to + 3] = 255;
                    }
                });
            }

            // ── Walls ───────────────────────────────────────────────────────────

            /// <summary>A strip on the line of a wall part.</summary>
            private static Box Across(WallPart p, float half, float thick) => p.AlongZ ? new Box(p.X - thick, p.Z - half, p.X + thick, p.Z + half) : new Box(p.X - half, p.Z - thick, p.X + half, p.Z + thick);

            /// <summary>The space behind the wall that a closet takes.</summary>
            private Box ClosetOf(WallPart p)
            {
                int outward = Layout.Sides(_map, p).low == null ? -1 : 1;
                float near = p.Line + outward * Layout.Half, far = p.Line + outward * Layout.ClosetDepth, half = Layout.ClosetWidth / 2f;
                (near, far) = (MathF.Min(near, far), MathF.Max(near, far));
                return p.AlongZ ? new Box(near, p.Z - half, far, p.Z + half) : new Box(p.X - half, near, p.X + half, far);
            }

            private void Walls(byte[] rgba)
            {
                foreach (Box closet in _closets) Frame(rgba, closet, 0.07f, 26, 25, 23);
                foreach (Block b in _walls) if (b.Y1 > 1.9f) Rect(rgba, new Box(b.X0, b.Z0, b.X1, b.Z1), 24, 23, 21, 1f);
                // The edge of the wall catches the light of the room.
                float line = MathF.Max(0.035f, 1.3f / _s);
                foreach (Block b in _walls)
                {
                    bool alongZ = b.X1 - b.X0 < b.Z1 - b.Z0;
                    foreach (int side in new[] { -1, 1 })
                    {
                        float beside = alongZ ? (side < 0 ? b.X0 : b.X1) + side * 0.03f : (side < 0 ? b.Z0 : b.Z1) + side * 0.03f;
                        Box edge = alongZ ? (side < 0 ? new Box(b.X0, b.Z0, b.X0 + line, b.Z1) : new Box(b.X1 - line, b.Z0, b.X1, b.Z1))
                            : side < 0 ? new Box(b.X0, b.Z0, b.X1, b.Z0 + line) : new Box(b.X0, b.Z1 - line, b.X1, b.Z1);
                        int rgb = Paints.Over(Looks.Wall(b.Look).Rgb, b.Tint);
                        // In pieces, as the light changes along the wall.
                        float from = alongZ ? edge.Z0 : edge.X0, to = alongZ ? edge.Z1 : edge.X1;
                        for (float at = from; at < to; at += 0.1f)
                        {
                            float end = MathF.Min(to, at + 0.1f), half = (at + end) / 2f;
                            if (!(alongZ ? InRoom(beside, half) : InRoom(half, beside))) continue; // it would stick out where walls cross
                            var (r, g, bl) = alongZ ? LightAt(beside + side * 0.15f, half) : LightAt(half, beside + side * 0.15f);
                            float over = MathF.Min(to, end + 1.5f / _s); // a bit over the next piece, so that no seam shows
                            Rect(rgba, alongZ ? new Box(edge.X0, at, edge.X1, over) : new Box(at, edge.Z0, over, edge.Z1),
                                Screen(Photo(ToLight[rgb >> 16 & 255] * (r * 0.8f + 0.05f))), Screen(Photo(ToLight[rgb >> 8 & 255] * (g * 0.8f + 0.05f))), Screen(Photo(ToLight[rgb & 255] * (bl * 0.8f + 0.05f))), 1f);
                        }
                    }
                }
                foreach (WallPart part in _parts)
                {
                    float half = Layout.WidthOf(part) / 2f;
                    switch (part.Kind)
                    {
                        // The top of the frame, as the game's pictures show doors and windows.
                        case WallKind.Door: Rect(rgba, Across(part, half + 0.04f, 0.14f), 172, 177, 186, 1f); break;
                        case WallKind.Closet: Rect(rgba, Across(part, half, 0.09f), 128, 130, 134, 1f); break;
                        case WallKind.Window:
                            bool outside = Layout.Sides(_map, part) is var (low, high) && (low == null || high == null);
                            Rect(rgba, Across(part, half, outside ? 0.17f : 0.12f), 128, 132, 141, 1f);
                            Rect(rgba, Across(part, half - 0.06f, 0.05f), 165, 171, 182, 0.8f);
                            break;
                        case WallKind.Breaker:
                            WallSpot spot = Layout.SpotOf(part);
                            float outX = part.AlongZ ? part.Flip ? 0.06f : -0.06f : 0f, outZ = part.AlongZ ? 0f : part.Flip ? 0.06f : -0.06f;
                            float side = half - 0.1f;
                            Box box = new(spot.X + outX - (part.AlongZ ? 0.07f : side), spot.Z + outZ - (part.AlongZ ? side : 0.07f), spot.X + outX + (part.AlongZ ? 0.07f : side), spot.Z + outZ + (part.AlongZ ? side : 0.07f));
                            Rect(rgba, box, 150, 152, 150, 1f);
                            break;
                    }
                }
            }

            private bool InRoom(float x, float z)
            {
                foreach (Block b in _walls) if (x > b.X0 && x < b.X1 && z > b.Z0 && z < b.Z1) return false;
                foreach (RoomData room in _map.Rooms) if (room.Contains(x, z)) return true;
                return false;
            }

            private void Frame(byte[] rgba, Box b, float thick, byte r, byte g, byte bl)
            {
                Rect(rgba, new Box(b.X0 - thick, b.Z0 - thick, b.X0, b.Z1 + thick), r, g, bl, 1f);
                Rect(rgba, new Box(b.X1, b.Z0 - thick, b.X1 + thick, b.Z1 + thick), r, g, bl, 1f);
                Rect(rgba, new Box(b.X0, b.Z0 - thick, b.X1, b.Z0), r, g, bl, 1f);
                Rect(rgba, new Box(b.X0, b.Z1, b.X1, b.Z1 + thick), r, g, bl, 1f);
            }

            /// <summary>With soft edges: a pixel that is half in it gets half of the colour.</summary>
            private void Rect(byte[] rgba, Box b, byte red, byte green, byte blue, float cover)
            {
                var (x0, y0) = _view.At(b.X0, b.Z1);
                var (x1, y1) = _view.At(b.X1, b.Z0);
                for (int y = Math.Max(0, (int)MathF.Floor(y0)); y < _h && y < y1; y++)
                {
                    float down = MathF.Min(y1, y + 1f) - MathF.Max(y0, y);
                    for (int x = Math.Max(0, (int)MathF.Floor(x0)); x < _w && x < x1; x++)
                    {
                        float part = (MathF.Min(x1, x + 1f) - MathF.Max(x0, x)) * down * cover;
                        int to = (y * _w + x) * 4;
                        rgba[to] = (byte)(rgba[to] + (red - rgba[to]) * part);
                        rgba[to + 1] = (byte)(rgba[to + 1] + (green - rgba[to + 1]) * part);
                        rgba[to + 2] = (byte)(rgba[to + 2] + (blue - rgba[to + 2]) * part);
                    }
                }
            }

            /// <summary>The lamps themselves are the brightest.</summary>
            private void Glow(byte[] rgba)
            {
                foreach (Light lamp in _lights)
                {
                    var (cx, cy) = _view.At(lamp.X, lamp.Z);
                    float reach = 0.45f * _s, bright = MathF.Min(1f, lamp.Strength) * 0.75f;
                    for (int y = Math.Max(0, (int)(cy - reach)); y < _h && y < cy + reach; y++)
                        for (int x = Math.Max(0, (int)(cx - reach)); x < _w && x < cx + reach; x++)
                        {
                            float d = MathF.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy)) / reach;
                            if (d >= 1f) continue;
                            float part = (1f - d) * (1f - d) * (1f - d) * bright;
                            int to = (y * _w + x) * 4;
                            rgba[to] = (byte)(rgba[to] + (255 - rgba[to]) * part * lamp.R);
                            rgba[to + 1] = (byte)(rgba[to + 1] + (255 - rgba[to + 1]) * part * lamp.G);
                            rgba[to + 2] = (byte)(rgba[to + 2] + (255 - rgba[to + 2]) * part * lamp.B);
                        }
                }
            }
        }
    }
}
