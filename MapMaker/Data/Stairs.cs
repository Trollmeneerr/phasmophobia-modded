using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>One straight piece of a staircase, or a landing when it doesn't rise. Way: where it goes up to, 0 north, 1 east, 2 south, 3 west.</summary>
    public readonly record struct Flight(Area Area, int Way, float From, float To, int Steps);

    /// <summary>A railing, measured from the middle of the staircase, but along the axes of the world. Low and High: the height of the floor or step under it, at From and at To.</summary>
    public readonly record struct Rail(bool AlongZ, float Line, float From, float To, float Low, float High);

    /// <summary>
    /// A kind of staircase, seen from the middle of its footprint at angle 0: you step on it at the south side, going north.
    /// Holes are what is cut out of the floor above. The end is a line on that floor: from there on you are upstairs.
    /// </summary>
    public sealed record StairKind(string Id, Flight[] Flights, Area[] Holes, Area Start, Area End);

    /// <summary>
    /// Stairs are items: they are placed, turned in quarters, mirrored and moved like furniture. They stand on the lower
    /// one of the two floors they join, and make their own hole in the floor above.
    /// </summary>
    public static class Stairs
    {
        public const string Straight = "stairs-straight", Turn = "stairs-turn", Half = "stairs-half";
        /// <summary>What has to stay free before the first step and after the last one.</summary>
        public const float Landing = 0.8f;
        private const float Up = Layout.Storey, Middle = Up * 7f / 15f;

        public static readonly StairKind[] Kinds =
        {
            // The one of the game that stands in Test_Level: 15 steps, 1.5 m wide, with its own railing on the left.
            new(Straight, new[] { new Flight(new Area(-0.8f, -1.91f, 0.8f, 2f), 0, 0f, Up, 15) }, new[] { new Area(-0.8f, -1.4f, 0.8f, 2f) },
                new Area(-0.6f, -2f - Landing, 0.6f, -2f), new Area(-0.6f, 2f, 0.6f, 2f + Landing)),
            // Up to a landing, and on to the right.
            new(Turn, new[] { new Flight(new Area(-1.8f, -1.7f, -0.3f, 0.2f), 0, 0f, Middle, 7), new Flight(new Area(-1.8f, 0.2f, -0.3f, 1.7f), 1, Middle, Middle, 0), new Flight(new Area(-0.3f, 0.2f, 1.8f, 1.7f), 1, Middle, Up, 8) },
                new[] { new Area(-1.8f, -1.35f, -0.3f, 0.2f), new Area(-1.8f, 0.2f, 1.8f, 1.7f) },
                new Area(-1.65f, -1.7f - Landing, -0.45f, -1.7f), new Area(1.8f, 0.35f, 1.8f + Landing, 1.55f)),
            // Up, around, and back on the right.
            new(Half, new[] { new Flight(new Area(-1.6f, -1.7f, 0f, 0.2f), 0, 0f, Middle, 7), new Flight(new Area(-1.6f, 0.2f, 1.6f, 1.7f), 1, Middle, Middle, 0), new Flight(new Area(0f, -1.7f, 1.6f, 0.2f), 2, Middle, Up, 8) },
                new[] { new Area(-1.6f, -1.35f, 0f, 1.7f), new Area(0f, -1.7f, 1.6f, 1.7f) },
                new Area(-1.4f, -1.7f - Landing, -0.2f, -1.7f), new Area(0.2f, -1.7f - Landing, 1.4f, -1.7f))
        };

        /// <summary>For the list of furniture. The mod makes them itself, so they have no path.</summary>
        internal static IEnumerable<Asset> Assets()
        {
            foreach (var (id, name, w, d) in new[] { (Straight, "Stairs, straight", 1.6f, 4f), (Turn, "Stairs with a turn", 3.6f, 3.4f), (Half, "Stairs that turn back", 3.2f, 3.4f) })
                yield return new Asset(id, name, "Building parts", "", w, Up, d, 0f, 0f, 0f, 0f, 0) { Solid = true, Boxes = Array.Empty<SolidBox>() };
        }

        /// <summary>Stands as stairs have to: square to the house, on the floor and as big as they are.</summary>
        public static void Straighten(ItemData item) => (item.Angle, item.Size, item.Y) = (Quarters(item.Angle) * 90f, 1f, 0f);

        public static bool Is(string asset) => asset is Straight or Turn or Half;
        public static bool Is(ItemData item) => Is(item.Asset);
        public static StairKind Get(ItemData item) => Array.Find(Kinds, k => k.Id == item.Asset);

        /// <summary>Those that start on a floor.</summary>
        public static IEnumerable<ItemData> From(MapData map, int floor) => map.Items.Where(i => i.Floor == floor && Is(i));

        // ── From the staircase to the world ─────────────────────────────────────

        /// <summary>Stairs only stand square to the house: 0 to 3 quarter turns.</summary>
        public static int Quarters(float angle) => (int)MathF.Floor(Layout.Degrees(angle) / 90f + 0.5f) % 4;

        /// <summary>The same place in the world, also for a mirrored one.</summary>
        public static Area Place(ItemData item, Area a)
        {
            if (item.Mirror) a = new Area(-a.X1, a.Z0, -a.X0, a.Z1);
            var (x0, z0, x1, z1) = Quarters(item.Angle) switch { 0 => (a.X0, a.Z0, a.X1, a.Z1), 1 => (a.Z0, -a.X1, a.Z1, -a.X0), 2 => (-a.X1, -a.Z1, -a.X0, -a.Z0), _ => (-a.Z1, a.X0, -a.Z0, a.X1) };
            return new Area(item.X + x0, item.Z + z0, item.X + x1, item.Z + z1);
        }

        private static int Way(ItemData item, int way) => ((item.Mirror && way % 2 == 1 ? 4 - way : way) + Quarters(item.Angle)) % 4;

        /// <summary>The pieces as they stand in the world, heights above the lower floor.</summary>
        public static IEnumerable<Flight> Flights(ItemData item) => Get(item).Flights.Select(f => f with { Area = Place(item, f.Area), Way = Way(item, f.Way) });

        public static IEnumerable<Area> Holes(ItemData item) => Get(item).Holes.Select(h => Place(item, h));

        /// <summary>What is cut out of the floor of this storey, by stairs that come up from the one below.</summary>
        public static List<Area> HolesIn(MapData map, int floor) => From(map, floor - 1).SelectMany(Holes).ToList();

        /// <summary>Stairs go up from this floor in the room, or right next to it.</summary>
        public static bool IsBeside(MapData map, RoomData room)
        {
            const float near = 0.5f;
            return From(map, room.Floor).SelectMany(Flights).Any(f => f.Area.X1 > room.X - near && f.Area.X0 < room.East + near && f.Area.Z1 > room.Z - near && f.Area.Z0 < room.North + near);
        }

        /// <summary>How high the steps are at a place, above the floor the stairs stand on; null beside them. As a slope, for that is how it walks.</summary>
        public static float? HeightAt(ItemData item, float x, float z)
        {
            foreach (Flight f in Flights(item)) if (x >= f.Area.X0 && x <= f.Area.X1 && z >= f.Area.Z0 && z <= f.Area.Z1) return Slope(f, x, z);
            return null;
        }

        /// <summary>How far a place is from the steps; 0 on them.</summary>
        public static float Away(ItemData item, float x, float z)
        {
            float near = float.MaxValue;
            foreach (Flight f in Get(item).Flights)
            {
                Area a = Place(item, f.Area);
                float dx = MathF.Max(0f, MathF.Max(a.X0 - x, x - a.X1)), dz = MathF.Max(0f, MathF.Max(a.Z0 - z, z - a.Z1));
                near = MathF.Min(near, MathF.Sqrt(dx * dx + dz * dz));
            }
            return near;
        }

        public static float Slope(Flight f, float x, float z)
        {
            float part = f.Way switch { 0 => (z - f.Area.Z0) / (f.Area.Z1 - f.Area.Z0), 1 => (x - f.Area.X0) / (f.Area.X1 - f.Area.X0), 2 => (f.Area.Z1 - z) / (f.Area.Z1 - f.Area.Z0), _ => (f.Area.X1 - x) / (f.Area.X1 - f.Area.X0) };
            return f.From + (f.To - f.From) * Math.Clamp(part, 0f, 1f);
        }

        // ── Railings ────────────────────────────────────────────────────────────

        /// <summary>
        /// Around the hole on the upper floor and along the steps, but not where you go in and out, and not where a wall already is.
        /// </summary>
        public static List<Rail> Rails(MapData map, ItemData item)
        {
            StairKind kind = Get(item);
            var rails = new List<Rail>();
            var (low, high) = (new List<Shape.Run>(), new List<Shape.Run>());
            foreach (Shape.Run w in Shape.Runs(map)) if (w.Room.Floor == item.Floor) low.Add(w); else if (w.Room.Floor == item.Floor + 1) high.Add(w);

            List<Area> holes = Holes(item).ToList(), flights = Flights(item).Select(f => f.Area).ToList();
            foreach (Area h in holes) Edges(h, holes, Place(item, kind.End), high, (_, _) => Layout.Storey);
            foreach (Flight f in Flights(item))
            {
                // The ends of a flight are open. A landing has a railing where no flight begins.
                var (dx, dz) = f.Way switch { 0 => (0f, 1f), 1 => (1f, 0f), 2 => (0f, -1f), _ => (-1f, 0f) };
                Area a = f.Area, before = new(a.X0 - dx * 0.1f, a.Z0 - dz * 0.1f, a.X1 - dx * 0.1f, a.Z1 - dz * 0.1f), after = new(a.X0 + dx * 0.1f, a.Z0 + dz * 0.1f, a.X1 + dx * 0.1f, a.Z1 + dz * 0.1f);
                bool own = kind.Id == Straight; // the game's staircase brings the railing on its left
                Edges(a, f.Steps == 0 ? flights : new List<Area> { a, before, after }, null, low, (x, z) => Slope(f, x, z), own ? (item.Mirror ? 1 : 3) + f.Way : -1);
            }
            return rails;

            // "open": where this goes on, there is nothing to fall from. "without": the side that has one already, 0 north to 3 west.
            void Edges(Area a, List<Area> open, Area? way, List<Shape.Run> walls, Func<float, float, float> floor, int without = -1)
            {
                foreach (var (side, alongZ, line, from, to, outward) in new[] { (3, true, a.X0, a.Z0, a.Z1, -1), (1, true, a.X1, a.Z0, a.Z1, 1), (2, false, a.Z0, a.X0, a.X1, -1), (0, false, a.Z1, a.X0, a.X1, 1) })
                {
                    if (without >= 0 && side == without % 4) continue;
                    var left = new List<(float from, float to)> { (from, to) };
                    void Without(float p, float q) => left = left.SelectMany(l => new[] { (l.from, to: MathF.Min(l.to, p)), (from: MathF.Max(l.from, q), l.to) }).Where(l => l.Item2 - l.Item1 > 0.15f).Distinct().ToList();
                    bool Beyond(Area o) => line + outward * 0.05f is var at && (alongZ ? at > o.X0 && at < o.X1 : at > o.Z0 && at < o.Z1);
                    foreach (Area o in open) if (o != a && Beyond(o)) Without(alongZ ? o.Z0 : o.X0, alongZ ? o.Z1 : o.X1);
                    if (way is { } through && Beyond(through) && left.Exists(l => l.from < (alongZ ? through.Z1 : through.X1) && l.to > (alongZ ? through.Z0 : through.X0))) left.RemoveAll(l => l.from < (alongZ ? through.Z1 : through.X1) && l.to > (alongZ ? through.Z0 : through.X0));
                    foreach (Shape.Run w in walls) if (w.AlongZ == alongZ && w.Outward == outward && MathF.Abs(w.Line - line) < 0.3f) Without(w.From, w.To);
                    float inside = line - outward * 0.01f, offX = item.X, offZ = item.Z;
                    foreach (var (p, q) in left)
                        rails.Add(new Rail(alongZ, line - (alongZ ? offX : offZ), p - (alongZ ? offZ : offX), q - (alongZ ? offZ : offX), alongZ ? floor(inside, p) : floor(p, inside), alongZ ? floor(inside, q) : floor(q, inside)));
                }
            }
        }

        // ── What is wrong ───────────────────────────────────────────────────────

        private static bool Inside(MapData map, int floor, Area a, float margin)
        {
            // Of all of it, in steps of 20 cm: the room may be made of more rectangles.
            RoomData room = Layout.RoomAt(map, (a.X0 + a.X1) / 2f, (a.Z0 + a.Z1) / 2f, floor);
            if (room == null) return false;
            for (float x = a.X0 + margin; ; x = MathF.Min(x + 0.2f, a.X1 - margin))
            {
                for (float z = a.Z0 + margin; ; z = MathF.Min(z + 0.2f, a.Z1 - margin))
                {
                    if (!Shape.Together(Layout.RoomAt(map, x, z, floor), room)) return false;
                    if (z >= a.Z1 - margin - 0.001f) break;
                }
                if (x >= a.X1 - margin - 0.001f) break;
            }
            return true;
        }

        /// <summary>Why these stairs can't be used, or null.</summary>
        public static string Problem(MapData map, ItemData item)
        {
            StairKind kind = Get(item);
            int above = item.Floor + 1;
            if (!Floors.Exists(above)) return "can't go up from the highest floor";
            foreach (Flight f in Flights(item)) if (!Inside(map, item.Floor, f.Area, 0.05f)) return "must stand in one room, not through a wall";
            if (!Inside(map, item.Floor, Place(item, kind.Start), 0.1f)) return "starts at a wall: turn it, or leave some space before the first step";
            foreach (Area h in Holes(item)) if (!Inside(map, above, h, 0.05f)) return $"needs a room above it on the {Floors.NameOf(above).ToLowerInvariant()}";
            if (!Inside(map, above, Place(item, kind.End), 0.1f)) return "ends at a wall: turn it, or leave some space upstairs";
            foreach (ItemData other in map.Items)
            {
                if (other == item || !Is(other) || Math.Abs(other.Floor - item.Floor) > 1) continue;
                // On the same floor nor may a hole be where the other one stands or comes up.
                var mine = other.Floor < item.Floor ? Get(item).Flights.Select(f => f.Area).Append(kind.Start) : other.Floor > item.Floor ? kind.Holes.Append(kind.End) : kind.Holes.Append(kind.Start).Append(kind.End);
                StairKind its = Get(other);
                var theirs = other.Floor < item.Floor ? its.Holes.Append(its.End) : other.Floor > item.Floor ? its.Flights.Select(f => f.Area).Append(its.Start) : its.Flights.Select(f => f.Area);
                if (mine.Select(a => Place(item, a)).Any(a => theirs.Select(b => Place(other, b)).Any(b => a.X0 < b.X1 - 0.02f && b.X0 < a.X1 - 0.02f && a.Z0 < b.Z1 - 0.02f && b.Z0 < a.Z1 - 0.02f))) return "is in the way of other stairs";
            }
            return null;
        }

        /// <summary>
        /// A place for stairs from this floor to the next one: along a wall, clear of doors and furniture. The simplest kind that fits.
        /// </summary>
        public static ItemData Fit(MapData map, int floor)
        {
            foreach (StairKind kind in Kinds)
            {
                (ItemData item, float cost) best = (null, float.MaxValue);
                foreach (RoomData room in map.Rooms)
                {
                    if (room.Floor != floor) continue;
                    for (int turn = 0; turn < 4; turn++)
                        foreach (bool mirror in kind.Id == Straight ? new[] { false } : new[] { false, true })
                        {
                            var item = new ItemData { Floor = floor, Asset = kind.Id, Angle = turn * 90f, Mirror = mirror };
                            var (w, d) = Layout.Footprint(item);
                            float x0 = room.X + Layout.Half + w / 2f + 0.01f, x1 = room.East - Layout.Half - w / 2f - 0.01f, z0 = room.Z + Layout.Half + d / 2f + 0.01f, z1 = room.North - Layout.Half - d / 2f - 0.01f;
                            for (float x = x0; x <= x1 + 0.24f; x += 0.25f)
                                for (float z = z0; z <= z1 + 0.24f; z += 0.25f)
                                {
                                    (item.X, item.Z) = (MathF.Min(x, x1), MathF.Min(z, z1));
                                    float cost = MathF.Min(MathF.Min(item.X - x0, x1 - item.X), MathF.Min(item.Z - z0, z1 - item.Z)) + InWay(map, item) * 3f;
                                    if (cost < best.cost - 0.01f && Problem(map, item) == null) best = (item.Clone(), cost);
                                }
                        }
                }
                if (best.item != null) return best.item;
            }
            return null;
        }

        /// <summary>How many doors and things are where the stairs would be.</summary>
        private static int InWay(MapData map, ItemData stairs)
        {
            StairKind kind = Get(stairs);
            var low = kind.Flights.Select(f => f.Area).Append(kind.Start).Select(a => Place(stairs, a)).ToList();
            var high = kind.Holes.Append(kind.End).Select(a => Place(stairs, a)).ToList();
            int count = 0;
            foreach (ItemData o in map.Items)
            {
                if (o.Floor != stairs.Floor && o.Floor != stairs.Floor + 1 || o.Y > 2f) continue;
                var (w, d) = Layout.Footprint(o);
                if ((o.Floor == stairs.Floor ? low : high).Exists(a => o.X + w / 2f > a.X0 && o.X - w / 2f < a.X1 && o.Z + d / 2f > a.Z0 && o.Z - d / 2f < a.Z1)) count++;
            }
            foreach (WallPart p in map.WallParts)
                if (p.Kind != WallKind.Window && (p.Floor == stairs.Floor || p.Floor == stairs.Floor + 1)
                    && (p.Floor == stairs.Floor ? low : high).Exists(a => p.X > a.X0 - 0.6f && p.X < a.X1 + 0.6f && p.Z > a.Z0 - 0.6f && p.Z < a.Z1 + 0.6f)) count++;
            return count;
        }

        /// <summary>The rooms that good stairs join.</summary>
        public static (RoomData low, RoomData high) Rooms(MapData map, ItemData item)
        {
            StairKind kind = Get(item);
            Area start = Place(item, kind.Start), end = Place(item, kind.End);
            return (Layout.RoomAt(map, (start.X0 + start.X1) / 2f, (start.Z0 + start.Z1) / 2f, item.Floor), Layout.RoomAt(map, (end.X0 + end.X1) / 2f, (end.Z0 + end.Z1) / 2f, item.Floor + 1));
        }

        public static List<ItemData> Good(MapData map) => map.Items.Where(i => Is(i) && Problem(map, i) == null).ToList();
    }
}
