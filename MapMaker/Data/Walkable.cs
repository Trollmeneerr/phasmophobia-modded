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
                if (Catalog.Get(item.Asset) != null && !Handling.CanPickUp(item) && !Solid.InDoorway(map, item))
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

        /// <summary>Where the ghost waits until the game has chosen its room: in the room that is farthest from a place, of those where it can stand.</summary>
        public static (RoomData room, float x, float z) StartFor(MapData map, float fromX, float fromZ)
        {
            var walks = new Dictionary<int, Walkable>();
            List<RoomData> rooms = map.Rooms.OrderByDescending(r => MathF.Abs(r.MiddleX - fromX) + MathF.Abs(r.MiddleZ - fromZ)).ToList();
            foreach (RoomData room in rooms)
            {
                if (!walks.TryGetValue(room.Floor, out Walkable walk)) walks[room.Floor] = walk = new Walkable(map, room.Floor);
                var (x, z) = Layout.FreeSpot(map, room); // the middle can be a couch
                if (walk.Reaches(x, z)) return (room, x, z);
            }
            var (someX, someZ) = Layout.FreeSpot(map, rooms[0]);
            return (rooms[0], someX, someZ);
        }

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

        /// <summary>In whole rows, as the floor of a big house has half a million squares.</summary>
        private void Flood(bool[,] open, int i, int j)
        {
            int number = _sizes.Count, size = 0;
            var starts = new Stack<(int i, int j)>();
            starts.Push((i, j));
            while (starts.Count > 0)
            {
                (i, j) = starts.Pop();
                if (_areas[i, j] != 0) continue;
                int from = j, to = j;
                while (from > 0 && open[i, from - 1] && _areas[i, from - 1] == 0) from--;
                while (to < _nz - 1 && open[i, to + 1] && _areas[i, to + 1] == 0) to++;
                for (int n = from; n <= to; n++) _areas[i, n] = number;
                size += to - from + 1;
                for (int side = i - 1; side <= i + 1; side += 2)
                {
                    if (side < 0 || side >= _nx) continue;
                    bool before = false;
                    for (int n = from; n <= to; n++)
                    {
                        bool now = open[side, n] && _areas[side, n] == 0;
                        if (now && !before) starts.Push((side, n));
                        before = now;
                    }
                }
            }
            _sizes.Add(size);
        }

        // ── To run in a circle ──────────────────────────────────────────────────

        /// <summary>Something to run around in a hunt: furniture that stands free, or the walls between rooms that go round.</summary>
        /// <param name="Size">How long it is itself, in metres, without the free place around it.</param>
        public sealed record Loop(float X, float Z, float Size, List<(Vector2 from, Vector2 to)> Lines);

        /// <summary>Around something shorter than this the ghost is there at once.</summary>
        public const float LeastLoop = 1f;

        /// <summary>There is one at least. Quicker than all of them: this is asked after every change.</summary>
        public bool HasLoop => Loops(false, 1).Count > 0;

        /// <summary>Everything with place to walk all around it.</summary>
        /// <param name="draw">Also gives the lines around it.</param>
        public List<Loop> Loops(bool draw = true, int most = int.MaxValue)
        {
            var loops = new List<Loop>();
            if (Biggest == 0) return loops;
            var walks = new bool[_sizes.Count];
            for (int n = 1; n < walks.Length; n++) walks[n] = _reached.Contains(n);
            var part = new int[_nx, _nz];
            var starts = new Stack<(int i, int j)>();
            // What is connected to the edge is outside of the house, and the walls around it.
            int number = 0;
            Island(0, 0);
            for (int i = 0; i < _nx && loops.Count < most; i++)
                for (int j = 0; j < _nz && loops.Count < most; j++)
                {
                    if (part[i, j] != 0 || walks[_areas[i, j]]) continue;
                    var (i0, i1, j0, j1) = Island(i, j);
                    float size = MathF.Max(i1 - i0 + 1, j1 - j0 + 1) * Step - 2f * Radius;
                    if (size < LeastLoop - 0.01f || i0 == 0 || j0 == 0 || i1 == _nx - 1 || j1 == _nz - 1) continue;
                    int mine = number;
                    loops.Add(new Loop(_x0 + (i0 + i1 + 1) * Step / 2f, _z0 + (j0 + j1 + 1) * Step / 2f, size, draw ? Outline((a, b) => a >= 0 && b >= 0 && a < _nx && b < _nz && part[a, b] == mine) : null));
                }
            return loops;

            // Corners count too: nobody gets between two things that touch there. In whole rows, as above.
            (int i0, int i1, int j0, int j1) Island(int i, int j)
            {
                var (i0, i1, j0, j1) = (i, i, j, j);
                number++;
                starts.Push((i, j));
                while (starts.Count > 0)
                {
                    (i, j) = starts.Pop();
                    if (part[i, j] != 0) continue;
                    int from = j, to = j;
                    while (from > 0 && part[i, from - 1] == 0 && !walks[_areas[i, from - 1]]) from--;
                    while (to < _nz - 1 && part[i, to + 1] == 0 && !walks[_areas[i, to + 1]]) to++;
                    for (int n = from; n <= to; n++) part[i, n] = number;
                    (i0, i1, j0, j1) = (Math.Min(i0, i), Math.Max(i1, i), Math.Min(j0, from), Math.Max(j1, to));
                    for (int side = i - 1; side <= i + 1; side += 2)
                    {
                        if (side < 0 || side >= _nx) continue;
                        bool before = false;
                        for (int n = Math.Max(0, from - 1); n <= Math.Min(_nz - 1, to + 1); n++)
                        {
                            bool now = part[side, n] == 0 && !walks[_areas[side, n]];
                            if (now && !before) starts.Push((side, n));
                            before = now;
                        }
                    }
                }
                return (i0, i1, j0, j1);
            }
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
        public List<(Vector2 from, Vector2 to)> Outline(bool reached) => Outline((i, j) => Is(i, j, reached));

        private List<(Vector2 from, Vector2 to)> Outline(Func<int, int, bool> inside)
        {
            var lines = new List<(Vector2, Vector2)>();
            var seen = new bool[_nx, _nz]; // the squares whose south side is in a line already
            var corners = new List<Vector2>();
            for (int j = 0; j < _nz; j++)
                for (int i = 0; i < _nx; i++)
                {
                    if (seen[i, j] || !inside(i, j) || inside(i, j - 1)) continue;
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
                    bool Side(int way) => inside(x + (dx - way * dz - 1) / 2, z + (dz + way * dx - 1) / 2);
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
