using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MapMaker.Data
{
    /// <summary>
    /// Where the ghost can walk on one floor: 15 cm around its middle has to be free of walls and boxes. An estimate in squares
    /// of 5 cm, because the game's own map of that is only made when a match is loaded.
    /// </summary>
    public sealed class Walkable
    {
        public const float Step = 0.05f, Radius = 0.15f + 0.05f; // the navmesh rounds up to its own 5 cm
        /// <summary>Lower than this a wall is in the way; what is above it is the wall over a door.</summary>
        private const float DoorHigh = 1.5f;
        /// <summary>A free corner smaller than this many square metres isn't worth telling.</summary>
        private const float LeastArea = 0.1f;

        private readonly float _x0, _z0;
        private readonly int _nx, _nz;
        /// <summary>0: something is in the way; the same number: the ghost can walk from one to the other.</summary>
        private readonly int[,] _areas;
        private readonly List<int> _sizes = new() { 0 };
        private readonly HashSet<int> _reached = new();

        /// <summary>The number of the biggest area; 0 when there is none.</summary>
        public int Biggest { get; }

        /// <param name="hides">Also closes the hiding places that were made here: there the ghost only goes after somebody.</param>
        public Walkable(MapData whole, int floor, bool hides = true)
        {
            MapData map = Floors.On(whole, floor);
            // A room outside the plot can't be played, and in a damaged file it could be very far away.
            List<RoomData> rooms = map.Rooms.FindAll(Layout.OnPlot);
            if (rooms.Count == 0) { _areas = new int[0, 0]; return; }
            (_x0, _z0) = (rooms.Min(r => r.X) - 0.5f, rooms.Min(r => r.Z) - 0.5f);
            (_nx, _nz) = ((int)((rooms.Max(r => r.East) + 0.5f - _x0) / Step), (int)((rooms.Max(r => r.North) + 0.5f - _z0) / Step));
            var open = new bool[_nx, _nz];
            foreach (RoomData r in rooms)
            {
                var ((i0, i1), (j0, j1)) = (Between(r.X - 0.001f, r.East + 0.001f, _x0, _nx), Between(r.Z - 0.001f, r.North + 0.001f, _z0, _nz));
                for (int i = i0; i < i1; i++) for (int j = j0; j < j1; j++) open[i, j] = true;
            }
            // The steps themselves, and the holes where they come up.
            List<ItemData> up = Stairs.From(whole, floor).ToList(), down = Stairs.From(whole, floor - 1).ToList();
            foreach (Area a in up.SelectMany(s => Stairs.Flights(s).Select(f => f.Area)).Concat(down.SelectMany(Stairs.Holes))) Close(open, a);
            foreach (Block b in Layout.Blocks(map)) if (b.Kind == BlockKind.Wall && b.Y0 < DoorHigh + Layout.BaseOf(floor)) Close(open, new Area(b.X0, b.Z0, b.X1, b.Z1));
            if (hides) foreach (ItemData box in map.Items) if (Hideout.Is(box) && Layout.SizeOf(box) is var (w, h, d)) Close(open, box, Solid.Whole(w, h, d));
            foreach (ItemData item in map.Items)
                if (Catalog.Get(item.Asset) is { Loose: false } && !Solid.InDoorway(map, item))
                    foreach (SolidBox b in Solid.InGhostsWay(item)) Close(open, item, b);

            _areas = new int[_nx, _nz];
            for (int i = 0; i < _nx; i++) for (int j = 0; j < _nz; j++) if (open[i, j] && _areas[i, j] == 0) Flood(open, i, j);
            for (int n = 1; n < _sizes.Count; n++) if (_sizes[n] > _sizes[Biggest]) Biggest = n;
            // Where stairs begin or end the ghost can come from the other floor.
            _reached.Add(Biggest);
            foreach (Area end in StairEnds(whole, floor)) _reached.Add(AreaAt((end.X0 + end.X1) / 2f, (end.Z0 + end.Z1) / 2f));
            _reached.Remove(0);
        }

        /// <summary>The places on this floor from where stairs go up or down.</summary>
        public static IEnumerable<Area> StairEnds(MapData whole, int floor) =>
            Stairs.From(whole, floor).Select(s => Stairs.Place(s, Stairs.Get(s).Start)).Concat(Stairs.From(whole, floor - 1).Select(s => Stairs.Place(s, Stairs.Get(s).End)));

        /// <summary>The number of the area at a place; 0 when the ghost can't stand there.</summary>
        public int AreaAt(float x, float z)
        {
            int i = (int)MathF.Floor((x - _x0) / Step), j = (int)MathF.Floor((z - _z0) / Step);
            return i < 0 || j < 0 || i >= _nx || j >= _nz ? 0 : _areas[i, j];
        }

        /// <summary>The ghost can come there from the rest of the house.</summary>
        public bool Reaches(float x, float z) => _reached.Contains(AreaAt(x, z));

        /// <summary>The squares whose middle is between two places.</summary>
        private static (int from, int to) Between(float a, float b, float zero, int most) =>
            (Math.Clamp((int)MathF.Ceiling((a - zero) / Step - 0.5f), 0, most), Math.Clamp((int)MathF.Floor((b - zero) / Step - 0.5f) + 1, 0, most));

        private void Close(bool[,] open, Area a) => Close(open, new ItemData { X = (a.X0 + a.X1) / 2f, Z = (a.Z0 + a.Z1) / 2f }, Solid.Whole(a.X1 - a.X0, 1f, a.Z1 - a.Z0));

        /// <param name="b">Seen from the item.</param>
        private void Close(bool[,] open, ItemData item, SolidBox b)
        {
            var (sin, cos) = MathF.SinCos(item.Angle * MathF.PI / 180f);
            float middle = (b.X0 + b.X1) / 2f * (item.Mirror ? -1f : 1f), ahead = (b.Z0 + b.Z1) / 2f, half = (b.X1 - b.X0) / 2f, deep = (b.Z1 - b.Z0) / 2f;
            float x = item.X + middle * cos + ahead * sin, z = item.Z + ahead * cos - middle * sin;
            float farX = MathF.Abs(half * cos) + MathF.Abs(deep * sin) + Radius, farZ = MathF.Abs(half * sin) + MathF.Abs(deep * cos) + Radius;
            var ((i0, i1), (j0, j1)) = (Between(x - farX, x + farX, _x0, _nx), Between(z - farZ, z + farZ, _z0, _nz));
            for (int i = i0; i < i1; i++)
                for (int j = j0; j < j1; j++)
                {
                    if (!open[i, j]) continue;
                    float dx = _x0 + (i + 0.5f) * Step - x, dz = _z0 + (j + 0.5f) * Step - z;
                    float right = MathF.Max(0f, MathF.Abs(dx * cos - dz * sin) - half), forward = MathF.Max(0f, MathF.Abs(dx * sin + dz * cos) - deep);
                    if (right * right + forward * forward < Radius * Radius) open[i, j] = false;
                }
        }

        private void Flood(bool[,] open, int i, int j)
        {
            int number = _sizes.Count;
            var line = new Queue<(int i, int j)>();
            _sizes.Add(0);
            void Go(int i, int j)
            {
                if (i < 0 || j < 0 || i >= _nx || j >= _nz || !open[i, j] || _areas[i, j] != 0) return;
                _areas[i, j] = number;
                _sizes[number]++;
                line.Enqueue((i, j));
            }
            Go(i, j);
            while (line.Count > 0) { (i, j) = line.Dequeue(); Go(i + 1, j); Go(i - 1, j); Go(i, j + 1); Go(i, j - 1); }
        }

        // ── To draw it ──────────────────────────────────────────────────────────

        private bool Is(int i, int j, bool reached)
        {
            if (i < 0 || j < 0 || i >= _nx || j >= _nz || _areas[i, j] is var n && n == 0) return false;
            return _reached.Contains(n) ? reached : !reached && _sizes[n] * Step * Step >= LeastArea;
        }

        private Vector2 Corner(int i, int j) => new(_x0 + i * Step, _z0 + j * Step);

        /// <summary>Lines from west to east that fill an area.</summary>
        /// <param name="reached">Where the ghost can come, or else where it could stand but can't get to.</param>
        /// <param name="every">How many squares there are between them.</param>
        public List<(Vector2 from, Vector2 to)> Filling(bool reached, int every)
        {
            var lines = new List<(Vector2, Vector2)>();
            for (int j = every / 2; j < _nz; j += every)
                for (int i = 0; i < _nx; i++)
                {
                    if (!Is(i, j, reached)) continue;
                    int from = i;
                    while (Is(i, j, reached)) i++;
                    Vector2 half = new(0f, Step / 2f);
                    lines.Add((Corner(from, j) + half, Corner(i, j) + half));
                }
            return lines;
        }

        /// <summary>Around an area and around what stands in it, in as few straight lines as possible.</summary>
        public List<(Vector2 from, Vector2 to)> Outline(bool reached)
        {
            var lines = new List<(Vector2, Vector2)>();
            var seen = new bool[_nx, _nz]; // the squares whose south side is in a line already
            var corners = new List<Vector2>();
            for (int j = 0; j < _nz; j++)
                for (int i = 0; i < _nx; i++)
                {
                    if (seen[i, j] || !Is(i, j, reached) || Is(i, j - 1, reached)) continue;
                    // Along the edge with the area on the left, until it is back; every such way goes east somewhere.
                    corners.Clear();
                    int x = i, z = j, dx = 1, dz = 0;
                    do
                    {
                        if (dx == 1) seen[x, z] = true;
                        (x, z) = (x + dx, z + dz);
                        bool left = Side(1), right = Side(-1);
                        if (left && !right) continue;
                        corners.Add(Corner(x, z));
                        (dx, dz) = left ? (dz, -dx) : (-dz, dx);
                    }
                    while (x != i || z != j || dx != 1);
                    Straighten(corners, lines);

                    // The square ahead, on the left (1) or on the right (-1).
                    bool Side(int way) => Is(x + (dx - way * dz - 1) / 2, z + (dz + way * dx - 1) / 2, reached);
                }
            return lines;
        }

        /// <summary>Along something that stands at an angle the squares make little steps: those become one line.</summary>
        private static void Straighten(List<Vector2> loop, List<(Vector2, Vector2)> lines)
        {
            int far = 0;
            for (int n = 1; n < loop.Count; n++) if (Vector2.DistanceSquared(loop[n], loop[0]) > Vector2.DistanceSquared(loop[far], loop[0])) far = n;
            Part(0, far);
            Part(far, loop.Count);

            void Part(int from, int to)
            {
                Vector2 a = loop[from], b = loop[to % loop.Count], way = Vector2.Normalize(b - a);
                int off = -1;
                float most = Step * 1.2f;
                for (int n = from + 1; n < to; n++)
                {
                    Vector2 d = loop[n] - a;
                    float along = Math.Clamp(Vector2.Dot(d, way), 0f, Vector2.Distance(a, b)), away = Vector2.Distance(d, way * along);
                    if (away > most) (off, most) = (n, away);
                }
                if (off < 0) { lines.Add((a, b)); return; }
                Part(from, off);
                Part(off, to);
            }
        }
    }
}
