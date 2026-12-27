using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>One side of the walkway. AlongX: it runs from From to To in x, at z = At. Out: to which side it is closed, -1 or 1.</summary>
    public readonly record struct Side(bool AlongX, float At, float From, float To, int Out, float Thick);

    /// <summary>
    /// Where players can walk outside in a match: four metres wide, from the back of the truck to each door that leads
    /// outside. The house and the truck close it themselves; everything else gets an invisible wall and, where the
    /// surroundings have one, a fence. When a door can't be reached this way the whole garden stays open.
    /// </summary>
    public sealed class Walkway
    {
        public const float Wide = 4f;
        private const float Half = Wide / 2f, Middle = TruckPlace.Middle, Back = TruckPlace.Behind, Wall = 0.25f, Body = 0.35f, Grid = 0.25f;
        private readonly TruckPlace _place;
        private readonly Area _truck;

        /// <summary>The parts of the way, without the house. They overlap where it turns.</summary>
        public readonly List<Area> Ways = new();
        public readonly List<Side> Sides = new();
        /// <summary>The places just outside of the doors that it goes to.</summary>
        public readonly List<(float x, float z)> Doors = new();
        /// <summary>Every door that leads outside can be reached.</summary>
        public readonly bool Reaches;

        private readonly List<Area> _solid; // the house, with the closets that stick out

        public Walkway(MapData map, Area house, Area yard)
        {
            _place = TruckPlace.Of(map);
            _truck = _place.Inside;
            _solid = map.Rooms.Where(r => r.Floor == 0).Select(r => new Area(r.X, r.Z, r.East, r.North)).ToList();
            foreach (WallPart part in map.WallParts) if (part.Floor == 0 && Layout.ClosetArea(map, part) is { } closet) _solid.Add(closet);
            List<(float x, float z)> doors = Doors;
            float west = house.X0 - Half, east = house.X1 + Half;
            foreach (WallPart door in map.WallParts.Where(p => p.Kind == WallKind.Door && p.Floor == 0))
            {
                var (low, high) = Layout.Sides(map, door);
                if (low == null == (high == null)) continue;
                float outward = low == null ? -1f : 1f;
                float x = door.X + (door.AlongZ ? outward : 0f), z = door.Z + (door.AlongZ ? 0f : outward);
                doors.Add((x, z));
                if (!_place.IsUsual) continue;
                // Nearly in line with the truck: straight on.
                if (door.AlongZ && outward < 0f && MathF.Abs(z - Middle) <= 1f) { Go(Back + Half, Middle, MathF.Max(door.X - Half, Back + Half), Middle); continue; }
                Go(Back + Half, Middle, MathF.Max(west, Back + Half), Middle);
                if (door.AlongZ && outward < 0f) { Go(west, Middle, west, z); Go(west, z, x, z); continue; }
                // Along the side of the house that is nearest to the door.
                bool north = door.AlongZ ? z > (house.Z0 + house.Z1) / 2f : outward > 0f;
                float past = north ? house.Z1 + Half : house.Z0 - Half;
                Go(west, Middle, west, past);
                Go(west, past, door.AlongZ ? east : x, past);
                if (door.AlongZ) { Go(east, past, east, z); Go(east, z, x, z); }
                else Go(x, past, x, z);
            }
            if (!_place.IsUsual && doors.Count > 0) Find(doors);
            Reaches = doors.Count > 0 && CanReach(doors);
            if (Reaches) FindSides();

            // The truck stands somewhere else: each door by the way with the fewest corners around the house and the truck.
            void Find(List<(float x, float z)> to)
            {
                var start = _place.At(Back + Half, Middle);
                var route = new Route(start, Half, Body + 0.15f, _solid.Append(_truck).ToList(), yard, to);
                Go(start.x, start.z, start.x, start.z);
                foreach (var door in to)
                    if (route.To(door) is { } corners)
                        for (int n = 1; n < corners.Count; n++) Go(corners[n - 1].x, corners[n - 1].z, corners[n].x, corners[n].z);
            }

            void Go(float x0, float z0, float x1, float z1)
            {
                var way = new Area(MathF.Max(yard.X0, MathF.Min(x0, x1) - Half), MathF.Max(yard.Z0, MathF.Min(z0, z1) - Half), MathF.Min(yard.X1, MathF.Max(x0, x1) + Half), MathF.Min(yard.Z1, MathF.Max(z0, z1) + Half));
                // Beside the truck nobody needs to walk.
                var not = _solid.Append(_place.IsUsual ? new Area(_truck.X0, Middle - Half, Back, Middle + Half) : _truck);
                foreach (Area part in Floors.Minus(way, not)) if (!Ways.Contains(part)) Ways.Add(part);
            }
        }

        private static bool In(Area a, float x, float z) => x > a.X0 && x < a.X1 && z > a.Z0 && z < a.Z1;

        /// <summary>Whether a player, who is not a point, gets from the truck to every door.</summary>
        private bool CanReach(List<(float x, float z)> doors) => Steps() is var seen && doors.TrueForAll(d => Near(seen, d) != null);

        private static (int, int)? Near(Dictionary<(int, int), (int, int)> seen, (float x, float z) door)
        {
            foreach (var s in seen.Keys) if (MathF.Abs(s.Item1 * Grid - door.x) < 0.5f && MathF.Abs(s.Item2 * Grid - door.z) < 0.5f) return s;
            return null;
        }

        /// <summary>The places a player walks over from the truck to one of the <see cref="Doors"/>, a quarter of a metre apart; empty when there is no way.</summary>
        public List<(float x, float z)> PathTo(int door)
        {
            var seen = Steps();
            var path = new List<(float x, float z)>();
            if (Near(seen, Doors[door]) is not { } at) return path;
            while (true)
            {
                path.Add((at.Item1 * Grid, at.Item2 * Grid));
                if (seen[at] == at) break;
                at = seen[at];
            }
            path.Reverse();
            return path;
        }

        /// <summary>Everywhere a player gets, each place with the one before it; the first with itself.</summary>
        private Dictionary<(int, int), (int, int)> Steps()
        {
            var seen = new Dictionary<(int, int), (int, int)>();
            var next = new Queue<(int, int)>();
            // Between two parts there is no gap, so a step onto the line between them counts too.
            bool Free(float x, float z) => Ways.Exists(w => x >= w.X0 && x <= w.X1 && z >= w.Z0 && z <= w.Z1);
            bool Fits(int i, int j)
            {
                float x = i * Grid, z = j * Grid;
                return Free(x, z) && Free(x - Body, z - Body) && Free(x + Body, z - Body) && Free(x - Body, z + Body) && Free(x + Body, z + Body);
            }
            void Try(int i, int j, (int, int)? from = null) { if (!seen.ContainsKey((i, j)) && Fits(i, j)) { seen.Add((i, j), from ?? (i, j)); next.Enqueue((i, j)); } }
            var (sx, sz) = _place.At(Back + 0.8f, Middle);
            Try((int)MathF.Round(sx / Grid), (int)MathF.Round(sz / Grid));
            while (next.Count > 0)
            {
                var (i, j) = next.Dequeue();
                foreach (var (x, z) in new[] { (i - 1, j), (i + 1, j), (i, j - 1), (i, j + 1) }) Try(x, z, (i, j));
            }
            return seen;
        }

        private void FindSides()
        {
            // Squares between all lines that matter: each is wholly on the way, wholly in the house, or neither.
            var all = Ways.Append(_truck).ToList();
            float[] xs = Lines(all.Concat(_solid).SelectMany(a => new[] { a.X0, a.X1 })), zs = Lines(all.Concat(_solid).SelectMany(a => new[] { a.Z0, a.Z1 }));
            var kind = new int[xs.Length + 1, zs.Length + 1]; // 0 closed, 1 way, 2 house; with a closed edge all around
            for (int i = 1; i < xs.Length; i++)
                for (int j = 1; j < zs.Length; j++)
                {
                    float x = (xs[i - 1] + xs[i]) / 2f, z = (zs[j - 1] + zs[j]) / 2f;
                    kind[i, j] = _solid.Exists(a => In(a, x, z)) ? 2 : all.Exists(a => In(a, x, z)) ? 1 : 0;
                }
            for (int i = 1; i < xs.Length; i++)
                for (int j = 1; j < zs.Length; j++)
                {
                    if (kind[i, j] != 1) continue;
                    if (kind[i, j - 1] == 0) Add(true, zs[j - 1], xs[i - 1], xs[i], -1, j > 1 ? zs[j - 1] - zs[j - 2] : Wall);
                    if (kind[i, j + 1] == 0) Add(true, zs[j], xs[i - 1], xs[i], 1, j + 1 < zs.Length ? zs[j + 1] - zs[j] : Wall);
                    if (kind[i - 1, j] == 0) Add(false, xs[i - 1], zs[j - 1], zs[j], -1, i > 1 ? xs[i - 1] - xs[i - 2] : Wall);
                    if (kind[i + 1, j] == 0) Add(false, xs[i], zs[j - 1], zs[j], 1, i + 1 < xs.Length ? xs[i + 1] - xs[i] : Wall);
                }

            // Not thicker than the space there is: it must never come through a wall of the house.
            void Add(bool alongX, float at, float from, float to, int outward, float space)
            {
                var side = new Side(alongX, at, from, to, outward, Math.Clamp(space, 0.05f, Wall));
                int before = Sides.FindIndex(s => s.AlongX == alongX && s.At == at && s.Out == outward && s.To == from && s.Thick == side.Thick);
                if (before >= 0) Sides[before] = Sides[before] with { To = to };
                else Sides.Add(side);
            }
        }

        private static float[] Lines(IEnumerable<float> all)
        {
            var kept = new List<float>();
            foreach (float v in all.OrderBy(v => v)) if (kept.Count == 0 || v - kept[^1] > 0.001f) kept.Add(v);
            return kept.ToArray();
        }

        /// <summary>The invisible walls, higher than anybody can throw or jump.</summary>
        public IEnumerable<SolidBox> Walls() => Sides.Select(s =>
        {
            float a = s.Out < 0 ? s.At - s.Thick : s.At, b = a + s.Thick;
            return s.AlongX ? new SolidBox(s.From, -1f, a, s.To, 6f, b) : new SolidBox(a, -1f, s.From, b, 6f, s.To);
        });

        /// <summary>By the truck there is nothing to see but the truck.</summary>
        public IEnumerable<Side> ForFences() => Sides.Where(s => !(_place.IsUsual ? (s.AlongX ? s.To : s.At) <= Back + 0.01f
            : s.AlongX ? ByTruck(s.From, s.At) && ByTruck(s.To, s.At) : ByTruck(s.At, s.From) && ByTruck(s.At, s.To)));

        private bool ByTruck(float x, float z) => x > _truck.X0 - 0.02f && x < _truck.X1 + 0.02f && z > _truck.Z0 - 0.02f && z < _truck.Z1 + 0.02f;
    }
}
