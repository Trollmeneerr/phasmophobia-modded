using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>What can be around the house. The colour is for the button in the editor.</summary>
    public sealed record Theme(string Id, string Name, int Rgb, string Land, string Road);

    /// <summary>A piece of outside.tsv that stands somewhere. Near: it throws a shadow.</summary>
    public readonly record struct Placed(string Asset, float X, float Y, float Z, float Angle, float Size, bool Near)
    {
        /// <summary>Its place while nothing was moved: by this it is known in <see cref="MapData.Without"/>.</summary>
        public float FromX { get; init; } = X;
        public float FromZ { get; init; } = Z;
    }

    /// <summary>How all that is around the house was moved: turned around one fixed place on the plot, and then pushed.</summary>
    public readonly record struct Shift(float X, float Z, int Turn)
    {
        /// <summary>The middle of the turn. It doesn't depend on the house, so that nothing moves while that is being changed.</summary>
        public const float Middle = 11.5f;

        public static Shift Of(MapData map) => map?.Around is { } a ? new Shift(a.X, a.Z, a.Turn & 3) : default;
        public bool IsNone => X == 0f && Z == 0f && Turn == 0;

        /// <summary>From where it would be to where it is.</summary>
        public (float x, float z) Out(float x, float z)
        {
            if (IsNone) return (x, z);
            var (a, b) = TruckPlace.Turned(x - Middle, z - Middle, Turn);
            return (Middle + a + X, Middle + b + Z);
        }

        /// <summary>And back.</summary>
        public (float x, float z) In(float x, float z)
        {
            if (IsNone) return (x, z);
            var (a, b) = TruckPlace.Turned(x - X - Middle, z - Z - Middle, 4 - Turn);
            return (Middle + a, Middle + b);
        }

        public Area Out(Area a) => IsNone ? a : TruckPlace.Around(Out(a.X0, a.Z0), Out(a.X1, a.Z1));
        public Area In(Area a) => IsNone ? a : TruckPlace.Around(In(a.X0, a.Z0), In(a.X1, a.Z1));
    }

    /// <summary>A part of the ground with one look. The later one lies on top; it isn't drawn under it.</summary>
    public readonly record struct Patch(Area Area, string Look);

    /// <summary>Everything outside of one map. Boxes are what players bump into; Lamps are places for a real light.</summary>
    public sealed class Scenery
    {
        public Theme Theme;
        /// <summary>Where players can walk.</summary>
        public Area Yard;
        public readonly List<Patch> Ground = new();
        /// <summary>Pavements, drives and paths: they lie on the ground.</summary>
        public readonly List<Block> Slabs = new();
        public readonly List<Placed> Pieces = new();
        public readonly List<SolidBox> Boxes = new();
        public readonly List<(float x, float z)> Lamps = new();
        public Func<float, float, float> Height = (_, _) => 0f;
        /// <summary>How much of the second, third and fourth texture there is; the rest is the first.</summary>
        public Func<float, float, (float r, float g, float b)> Paint = (_, _) => (0f, 0f, 0f), RoadPaint = (_, _) => (0f, 0f, 0f);
    }

    /// <summary>
    /// Works out what stands around a house. The truck has backed into the drive: the road runs north-south, west of it.
    /// Places are tried on a fixed grid over the world, and only left out where the house, the way to it or something else
    /// is. So a tree stays where it is while the house is being changed. Numbers from the game's maps: Tools/HOW-OUTSIDE.md
    /// </summary>
    public static class Surroundings
    {
        public static readonly Theme None = new("", "Bare ground", 0x232A3C, "", "");
        public static readonly Theme[] All =
        {
            None,
            new("lawn", "Open grass", 0x4F7A35, "lawn", ""),
            new("street", "Neighbourhood", 0x55702F, "lawn", "street"),
            new("woodroad", "Road in the woods", 0x8A6A2E, "woods", "asphalt"),
            new("forest", "Deep in the forest", 0x3B4A22, "woods", ""),
            new("hills", "Palms and mountains", 0xC9B98F, "dry", "hillroad"),
            new("farm", "Farm with corn fields", 0x77663A, "field", ""),
            new("camp", "Campsite", 0x9A7A3C, "woods", ""),
            new("suburb", "Large suburb", 0x7C8B5A, "lawn", "street"),
            new("desert", "Desert highway", 0xB08A4E, "sand", "highway"),
            new("coast", "Lighthouse coast", 0x4E7A92, "dry", "hillroad"),
            new("lake", "Autumn lake", 0xB5722A, "woods", "")
        };
        public static readonly Asset[] Assets = Catalog.Outside;
        /// <summary>The most plants, as times the usual number.</summary>
        public const float MostPlants = 2f;
        /// <summary>How far from the garden the ground is still flat.</summary>
        private const float Beside = 3.5f;
        private static readonly Dictionary<string, Asset> ById = Assets.ToDictionary(a => a.Id);

        /// <summary>How far the surroundings can be moved.</summary>
        public const float MostShift = 40f;
        /// <summary>From west to east, while nothing was moved: it runs north-south past the front of the truck.</summary>
        private const float RoadWest = -23f, RoadEast = -13f, Ends = 130f;
        public const float GroundTop = -0.02f, SlabTop = -0.006f;

        public static Theme Get(string id) => All.FirstOrDefault(t => t.Id == (id ?? "")) ?? None;
        public static Asset Piece(string id) => ById[id];

        /// <summary>The ground looks a map needs, for <see cref="Looks.FromElsewhere"/>.</summary>
        public static IEnumerable<LookData> LooksOf(MapData map)
        {
            Theme theme = Get(map.Surroundings);
            return new[] { theme.Land, theme.Road }.Where(l => l != "").Select(Looks.Land);
        }

        /// <summary>The pieces a map needs.</summary>
        public static IEnumerable<Asset> AssetsOf(MapData map) =>
            Get(map.Surroundings) == None ? Enumerable.Empty<Asset>() : Plan(map).Pieces.Select(p => p.Asset).Distinct().Select(Piece);

        /// <summary>What a piece that came by itself is called in <see cref="MapData.Without"/>.</summary>
        public static string KeyOf(Placed piece) => KeyOf(piece.Asset, piece.FromX, piece.FromZ);
        public static string KeyOf(string asset, float x, float z) => FormattableString.Invariant($"{asset} {x:0.0} {z:0.0}");

        /// <summary>Where the player can put things around the house.</summary>
        public static Area Garden(MapData map)
        {
            Area yard = YardOf(map), g = Layout.Ground;
            return new Area(MathF.Max(g.X0, yard.X0 - Beside), MathF.Max(g.Z0, yard.Z0 - Beside), MathF.Min(g.X1, yard.X1 + Beside), MathF.Min(g.Z1, yard.Z1 + Beside));
        }

        /// <summary>Why nothing can be put at this place, or null.</summary>
        public static string CantStand(MapData map, float x, float z, int floor = 0) =>
            Layout.RoomAt(map, x, z, floor) != null ? null : floor != 0 ? "There is no room here on this floor" : Away(TruckPlace.Of(map).Space, x, z) <= 0f ? "The truck stands here" : Away(Garden(map), x, z) > 0f ? "This is too far from the house" : null;

        /// <summary>How far from the garden's middle the things of the environment can stand; other things stay in the garden.</summary>
        public const float Reach = 120f;

        /// <summary>Where this thing can be put when it isn't in a room.</summary>
        public static Area PlaceFor(MapData map, ItemData item)
        {
            if (Catalog.Get(item.Asset)?.Group != Catalog.OutsideGroup || Get(map.Surroundings) == None) return Garden(map);
            Area yard = YardOf(map);
            float x = (yard.X0 + yard.X1) / 2f, z = (yard.Z0 + yard.Z1) / 2f;
            return new Area(MathF.Max(x - Reach, -199f), MathF.Max(z - Reach, -199f), MathF.Min(x + Reach, 199f), MathF.Min(z + Reach, 199f));
        }

        /// <summary>Why this thing can't be at its place, or null. What is as big as a house also stays off the truck and the house.</summary>
        public static string CantStand(MapData map, ItemData item)
        {
            if (Catalog.Get(item.Asset) is not { Group: Catalog.OutsideGroup } asset) return item.Floor > 0 && Placing.OnOutside(map, item) || item.Floor != 0 && InOpening.MayBeAnywhere(item) && InWall(map, item) ? null : CantStand(map, item.X, item.Z, item.Floor);
            if (asset.Aside != default)
                return item.Floor != 0 ? "This belongs outside, on the ground floor" : Away(PlaceFor(map, item), item.X, item.Z) > 0f ? "This is too far from the house" : Buries(item, asset, YardOf(map)) ? "The garden would be under the mountain" : null;
            if (Layout.RoomAt(map, item) == null && item.Floor == 0 && Get(map.Surroundings) != None)
            {
                TruckPlace truck = TruckPlace.Of(map);
                if (Away(truck.Space, item.X, item.Z) <= 0f || asset.Width * asset.Depth > 20f && truck.IsHitBy(item)) return "The truck stands here";
                return Away(PlaceFor(map, item), item.X, item.Z) > 0f ? "This is too far from the house" : null;
            }
            return CantStand(map, item.X, item.Z, item.Floor);
        }

        /// <summary>Its middle is in the wall of a room, so in no room.</summary>
        private static bool InWall(MapData map, ItemData item)
        {
            foreach (RoomData r in map.Rooms)
                if (r.Floor == item.Floor && item.X > r.X - Layout.Half - 0.01f && item.X < r.East + Layout.Half + 0.01f && item.Z > r.Z - Layout.Half - 0.01f && item.Z < r.North + Layout.Half + 0.01f) return true;
            return false;
        }

        // Measured in the models: around the middle of their ring each mountain leaves this many metres free, and also all that lies less far than this in one direction (degrees, metres).
        private const float MountainFree = 77f;
        private static readonly Dictionary<string, (float angle, float free)> Mountains = new() { ["hills-mountain-1"] = (320f, 76f), ["hills-mountain-2"] = (185f, 52f), ["hills-mountain-3"] = (10f, 73f), ["hills-mountain-4"] = (120f, 76f) };

        private static bool Buries(ItemData item, Asset asset, Area yard)
        {
            if (!Mountains.TryGetValue(item.Asset, out var known)) return false;
            // Where the middle of the ring is, when this mountain is still a part of it.
            var (sin, cos) = MathF.SinCos(item.Angle * MathF.PI / 180f);
            float ax = asset.Aside.X * item.Size * (item.Mirror ? -1f : 1f), az = asset.Aside.Y * item.Size, midX = item.X - ax * cos - az * sin, midZ = item.Z - az * cos + ax * sin;
            float way = (item.Mirror ? -known.angle : known.angle) * MathF.PI / 180f + item.Angle * MathF.PI / 180f, far = 0f, ahead = float.MinValue;
            foreach (var (x, z) in new[] { (yard.X0, yard.Z0), (yard.X0, yard.Z1), (yard.X1, yard.Z0), (yard.X1, yard.Z1) })
            {
                far = MathF.Max(far, MathF.Sqrt((x - midX) * (x - midX) + (z - midZ) * (z - midZ)));
                ahead = MathF.Max(ahead, (x - midX) * MathF.Sin(way) + (z - midZ) * MathF.Cos(way));
            }
            return far > MountainFree * item.Size && ahead > known.free * item.Size;
        }

        /// <summary>How high the ground is under a thing of the environment: 0 in and around the garden, where nothing changes.</summary>
        public static float GroundAt(MapData map, ItemData item)
        {
            (Area, Func<float, float, float>)? known = null;
            return GroundAt(map, item, ref known);
        }

        /// <param name="known">For many things of one map: what is the same for all of them is worked out once. Begin with null.</param>
        internal static float GroundAt(MapData map, ItemData item, ref (Area yard, Func<float, float, float> height)? known)
        {
            if (item.Floor != 0 || Catalog.Get(item.Asset) is not { Group: Catalog.OutsideGroup } asset) return 0f;
            if (asset.Aside != default) return asset.Bottom * item.Size; // it goes on under the ground
            if (!Hills.ContainsKey(map.Surroundings ?? "")) return 0f;
            if (known == null) { Area around = YardOf(map); known = (around, HeightOf(map, around)); }
            var (yard, height) = known.Value;
            if (Away(yard, item.X, item.Z) < 4f) return 0f;
            float high = height(item.X, item.Z);
            return Water.TryGetValue(map.Surroundings, out float level) ? MathF.Max(high, level) : high; // it floats
        }

        private sealed record Known(string Of, Func<float, float, float> Height);
        private static Known _known;

        /// <summary>Kept for the last map: a truck that was moved has a drive, and that has to be found first.</summary>
        private static Func<float, float, float> HeightOf(MapData map, Area yard)
        {
            TruckPlace truck = TruckPlace.Of(map);
            Shift shift = Shift.Of(map);
            bool drive = Get(map.Surroundings).Road != "" && !(truck.IsUsual && shift.IsNone);
            string of = $"{map.Surroundings} {yard} {shift} {(drive ? $"{truck} {string.Join(" ", map.Rooms.Select(r => $"{r.X} {r.Z} {r.Width} {r.Depth} {r.Floor}"))} {string.Join(" ", map.WallParts.Select(p => $"{p.Kind} {p.X} {p.Z} {p.Floor}"))}" : "")}";
            if (_known is { } known && known.Of == of) return known.Height;
            _known = known = new Known(of, drive ? Plan(map).Height : Hilly(Get(map.Surroundings), yard, new List<Area>(), shift));
            return known.Height;
        }

        /// <summary>How high the land gets around each of them, and how far from the garden.</summary>
        private static readonly Dictionary<string, (float high, float from)> Hills = new() { ["woodroad"] = (4f, 28f), ["forest"] = (6f, 28f), ["hills"] = (3f, 30f), ["farm"] = (1.5f, 40f), ["camp"] = (5f, 28f), ["desert"] = (11f, 34f), ["coast"] = (4f, 30f), ["lake"] = (5f, 30f) };
        /// <summary>How high the water is, for land that goes down to it.</summary>
        private static readonly Dictionary<string, float> Water = new() { ["coast"] = -4.5f, ["lake"] = -0.55f };

        /// <summary>The headland on which the lighthouse stands: this far north of the middle of the garden, and behind it.</summary>
        private const float CapeNorth = 34f, CapeEast = 40f;
        /// <summary>The middle of the lake, behind the garden, and half its size.</summary>
        private const float LakeEast = 48f, LakeWide = 35f, LakeLong = 51f;

        /// <summary>Where the land ends, east of the garden. All in places as they are while nothing was moved.</summary>
        private static float Shore(Area yard, float z)
        {
            float cape = Ramp(20f, 9f, MathF.Abs(z - (yard.Z0 + yard.Z1) / 2f - CapeNorth));
            return yard.X1 + 13f + 9f * Spots(0f, z, 19f, 81) + (CapeEast - 2f) * cape;
        }

        /// <summary>From 0 on the land to 1 under water.</summary>
        private static float Sinks(Theme theme, Area yard, float x, float z)
        {
            if (theme.Id == "coast") return Ramp(0f, 9f, x - Shore(yard, z));
            if (theme.Id != "lake") return 0f;
            float dx = (x - yard.X1 - LakeEast) / LakeWide, dz = (z - (yard.Z0 + yard.Z1) / 2f) / LakeLong;
            return Ramp(1.02f, 0.86f, MathF.Sqrt(dx * dx + dz * dz) + 0.16f * (Spots(x, z, 13f, 82) - 0.5f));
        }

        /// <summary>Flat where players walk and on the road, and higher further away.</summary>
        private static Func<float, float, float> Hilly(Theme theme, Area yard, List<Area> drive, Shift shift)
        {
            var (high, from) = Hills[theme.Id];
            bool road = theme.Road != "", wet = Water.TryGetValue(theme.Id, out float level);
            Area own = shift.In(yard);
            float lumps = theme.Id == "desert" ? 42f : 17f; // dunes are long
            return (x, z) =>
            {
                float away = Away(yard, x, z);
                foreach (Area part in drive) away = MathF.Min(away, Away(part, x, z)); // empty at the usual places
                if (away < 4f) return 0f;
                (x, z) = shift.In(x, z);
                float flat = road ? Ramp(3f, 30f, MathF.Max(RoadWest - x, x - RoadEast)) : 1f;
                float up = high * flat * (0.15f * Ramp(4f, 12f, away) + 0.85f * Ramp(from - 14f, from + 45f, away)) * (0.4f + 1.2f * Spots(x, z, lumps, 71));
                if (!wet) return up;
                float down = Sinks(theme, own, x, z) * Ramp(4f, 9f, away);
                return up * (1f - down) + (level * 1.6f - 1.5f) * down;
            };
        }

        /// <returns>Null for bare ground.</returns>
        public static Scenery Plan(MapData map)
        {
            Theme theme = Get(map.Surroundings);
            return theme == None ? null : new Planner(map, theme).Made;
        }

        /// <summary>The ground on which the house stands, with room to walk around it.</summary>
        public static Area YardOf(MapData map)
        {
            Area house = HouseOf(map), g = Layout.Ground, truck = TruckPlace.Of(map).Space;
            return new Area(g.X0, MathF.Max(g.Z0, MathF.Min(house.Z0, truck.Z0) - 7f), MathF.Min(g.X1, MathF.Max(house.X1, truck.X1) + 9f), MathF.Min(g.Z1, MathF.Max(house.Z1, truck.Z1) + 7f));
        }

        // ── Moving the truck and the rest ───────────────────────────────────────

        /// <summary>From a file: a place the truck can't be at is left out.</summary>
        internal static MovedData CleanTruck(MovedData truck)
        {
            if (truck == null || !float.IsFinite(truck.X) || !float.IsFinite(truck.Z) || MathF.Abs(truck.X) > 200f || MathF.Abs(truck.Z) > 200f) return null;
            var place = new TruckPlace(truck.X, truck.Z, truck.Turn & 3);
            return place.Problem(new MapData()) == null ? place.Kept() : null;
        }

        internal static MovedData CleanAround(MovedData around)
        {
            if (around == null || !float.IsFinite(around.X) || !float.IsFinite(around.Z)) return null;
            float Good(float v) => MathF.Round(Math.Clamp(v, -MostShift, MostShift) * 100f) / 100f;
            var good = new MovedData { X = Good(around.X), Z = Good(around.Z), Turn = around.Turn & 3 };
            return good.X == 0f && good.Z == 0f && good.Turn == 0 ? null : good;
        }

        /// <summary>The way in which new surroundings are made, see <see cref="MapData.Outlook"/>.</summary>
        public const int Newest = 1;

        /// <summary>From the button in the editor: in the newest way. "" is bare ground.</summary>
        public static void Choose(MapData map, string id) => (map.Surroundings, map.Outlook) = id == "" ? (null, 0) : (id, Newest);

        /// <summary>The road with its pavements, where it is now; null when these surroundings have none.</summary>
        public static Area? RoadOf(MapData map) => Get(map.Surroundings).Road == "" ? null : Shift.Of(map).Out(new Area(RoadWest - 2.4f, Shift.Middle - Ends, RoadEast + 2.2f, Shift.Middle + Ends));

        /// <summary>Why the surroundings can't be moved to where they are in this map now, or null.</summary>
        public static string CantShift(MapData map)
        {
            if (map.Around == null || RoadOf(map) is not { } road) return null;
            RoomData hit = map.Rooms.Find(r => r.Floor >= 0 && TruckPlace.Meet(road, new Area(r.X - 0.5f, r.Z - 0.5f, r.East + 0.5f, r.North + 0.5f)));
            return hit == null ? null : $"The road would run through {hit.Name}";
        }

        /// <summary>What stands above the ground: a basement may be bigger than its house.</summary>
        private static Area HouseOf(MapData map) => map.Rooms.FindAll(r => r.Floor >= 0) is { Count: > 0 } rooms ? Shape.Around(rooms) : new Area(8f, 8f, 14f, 15f);

        /// <summary>From the truck to each front door, around the house and not through it.</summary>
        public static Walkway WayOf(MapData map) => new(map, HouseOf(map), YardOf(map));

        /// <summary>
        /// Where it rains and snows: over the house, the truck and what can be seen around them. The game counts on a square
        /// of 50 metres; More says how many times as many drops a bigger one needs to look the same.
        /// </summary>
        public static (float x, float z, float wide, float deep, float more) WeatherOf(MapData map)
        {
            const float usual = 50f, around = 8f, most = 1.8f; // most: the effect has room for 300,000 drops
            Area house = HouseOf(map), truck = TruckPlace.Of(map).Space;
            float x0 = MathF.Min(house.X0, truck.X0) - around, x1 = MathF.Max(house.X1, truck.X1) + around, z0 = MathF.Min(house.Z0, truck.Z0) - around, z1 = MathF.Max(house.Z1, truck.Z1) + around;
            float wide = MathF.Max(usual, x1 - x0), deep = MathF.Max(usual, z1 - z0);
            return ((x0 + x1) / 2f, (z0 + z1) / 2f, wide, deep, MathF.Min(most, wide * deep / (usual * usual)));
        }

        /// <summary>How far a place is from an area; 0 inside.</summary>
        public static float Away(Area a, float x, float z)
        {
            float dx = MathF.Max(0f, MathF.Max(a.X0 - x, x - a.X1)), dz = MathF.Max(0f, MathF.Max(a.Z0 - z, z - a.Z1));
            return MathF.Sqrt(dx * dx + dz * dz);
        }

        // ── Chance that is the same every time ──────────────────────────────────

        private static float Chance(int x, int z, int seed)
        {
            uint h = unchecked((uint)(x * 374761393 + z * 668265263) ^ (uint)seed * 2246822519u);
            h = unchecked((h ^ (h >> 13)) * 1274126177u);
            h = unchecked((h ^ (h >> 15)) * 2246822519u);
            return (h ^ (h >> 16)) / 4294967296f;
        }

        /// <summary>Soft spots of about "wide" metres, from 0 to 1.</summary>
        public static float Spots(float x, float z, float wide, int seed)
        {
            float gx = x / wide, gz = z / wide;
            int x0 = (int)MathF.Floor(gx), z0 = (int)MathF.Floor(gz);
            float fx = gx - x0, fz = gz - z0;
            (fx, fz) = (fx * fx * (3f - 2f * fx), fz * fz * (3f - 2f * fz));
            float south = Chance(x0, z0, seed) * (1f - fx) + Chance(x0 + 1, z0, seed) * fx, north = Chance(x0, z0 + 1, seed) * (1f - fx) + Chance(x0 + 1, z0 + 1, seed) * fx;
            return south * (1f - fz) + north * fz;
        }

        private static float Ramp(float from, float to, float v) => Math.Clamp((v - from) / (to - from), 0f, 1f);

        // ── The places ──────────────────────────────────────────────────────────

        private sealed class Planner
        {
            public readonly Scenery Made = new();
            private readonly MapData _map;
            private readonly Theme _theme;
            private readonly Area _yard, _house;
            private readonly List<Area> _ways, _free = new(); // free: stays empty
            private readonly float _midX, _midZ, _plants;
            private readonly HashSet<string> _without;
            private readonly TruckPlace _truck;
            private readonly Shift _shift;
            private readonly Area _space;
            /// <summary>The truck or the surroundings aren't at their usual places: only then everything is looked at once more, see <see cref="Hits"/>.</summary>
            private readonly bool _moved;
            private readonly List<Area> _kept = new();
            private List<Area> _drive = new();
            /// <summary>The street and the neighbours, when they were moved: a garden fence doesn't go through them.</summary>
            private readonly List<Area> _across = new();

            /// <summary>What a thing keeps its place to: the house and its garden, the truck, or the world around them.</summary>
            private enum By { House, Truck, World }

            public Planner(MapData map, Theme theme)
            {
                Walkway way = WayOf(map);
                (_truck, _shift) = (TruckPlace.Of(map), Shift.Of(map));
                (_space, _moved) = (_truck.Space, !_truck.IsUsual || !_shift.IsNone);
                (_map, _theme, _yard, _house, _ways) = (map, theme, YardOf(map), HouseOf(map), way.Ways);
                (_midX, _midZ) = ((_yard.X0 + _yard.X1) / 2f, (_yard.Z0 + _yard.Z1) / 2f);
                (Made.Theme, Made.Yard) = (theme, _yard);
                (_plants, _without) = (map.Plants ?? 1f, map.Without == null ? null : new HashSet<string>(map.Without));
                // What the player put outside keeps its place.
                foreach (ItemData item in map.Items)
                {
                    if (item.Floor != 0 || Layout.RoomAt(map, item) != null || Catalog.Get(item.Asset) is { } asset && Catalog.IsBackdrop(asset)) continue;
                    var (w, d) = OldPost(item.Asset) ? Turned(0.7f * item.Size, item.Angle) : Layout.Footprint(item);
                    _free.Add(new Area(item.X - w / 2f, item.Z - d / 2f, item.X + w / 2f, item.Z + d / 2f));
                }
                Made.Ground.Add(new Patch(new Area(_midX - Ends, _midZ - Ends, _midX + Ends, _midZ + Ends), theme.Land));
                if (_moved)
                {
                    foreach (RoomData room in map.Rooms) if (room.Floor >= 0) _kept.Add(new Area(room.X - 0.4f, room.Z - 0.4f, room.East + 0.4f, room.North + 0.4f));
                    foreach (WallPart part in map.WallParts) if (part.Floor == 0 && Layout.ClosetArea(map, part) is { } closet) _kept.Add(closet);
                    if (theme.Road != "") _drive = FindDrive(way);
                    _kept.Add(_space);
                    _kept.AddRange(way.Ways);
                    _kept.AddRange(_drive);
                }
                Rail(way);
                switch (theme.Id)
                {
                    case "lawn": Lawn(); break;
                    case "street": Street(); break;
                    case "woodroad": Woods(true); break;
                    case "forest": Woods(false); break;
                    case "hills": Hills(); break;
                    case "farm": Farm(); break;
                    case "camp": Camp(); break;
                    case "suburb": Suburb(); break;
                    case "desert": Desert(); break;
                    case "coast": Coast(); break;
                    case "lake": Lake(); break;
                }
            }

            /// <summary>
            /// How big a piece counts as. Until 0.8.0-test24 all of "street-..." was taken for a tree with a trunk of 0.7 m: maps from
            /// then keep what they had, with its neighbours close to the pavement.
            /// </summary>
            private (float wide, float deep) SizeOf(string id)
            {
                Asset a = Piece(id);
                return OldPost(id) ? (0.7f, 0.7f) : (a.Width, a.Depth);
            }

            private bool OldPost(string id) => _map.Outlook < 1 && id.StartsWith("street-", StringComparison.Ordinal) && id is not ("street-bush" or "street-shrub");

            private static (float, float) Turned(float wide, float angle)
            {
                var (sin, cos) = MathF.SinCos(angle * MathF.PI / 180f);
                (sin, cos) = (MathF.Abs(sin), MathF.Abs(cos));
                return (wide * cos + wide * sin, wide * sin + wide * cos);
            }

            private bool Unwanted(string id, float x, float z) => _without != null && _without.Contains(KeyOf(id, x, z));

            /// <summary>Shows where the walkway ends: something low, so that the house stays in sight.</summary>
            private void Rail(Walkway way)
            {
                var (id, size) = _theme.Id switch { "lawn" or "street" => ("street-hedge", 0.8f), "hills" => ("hills-hedge", 0.8f), "farm" => ("farm-fence", 0.7f), "suburb" => ("street-hedge", 0.8f), "desert" => ("desert-rock", 0.7f), "coast" => ("coast-fence", 0.8f), "lake" => ("lake-logs", 0.8f), _ => ("woods-fence", 0.7f) };
                var (pieceWide, pieceDeep) = SizeOf(id);
                int items = _free.Count; // so far these are what the player put here
                foreach (Side side in way.ForFences())
                {
                    float length = side.To - side.From, wide = pieceWide * size;
                    if (length < wide * 0.6f) continue;
                    int n = Math.Max(1, (int)MathF.Round(length / wide));
                    float own = size * length / (n * wide), deep = pieceDeep * own, line = side.At + side.Out * (deep / 2f + 0.02f);
                    for (int i = 0; i < n; i++)
                    {
                        float at = side.From + (i + 0.5f) * length / n, half = length / n / 2f - 0.05f;
                        var (x, z) = side.AlongX ? (at, line) : (line, at);
                        Area place = side.AlongX ? new Area(x - half, z - deep / 2f, x + half, z + deep / 2f) : new Area(x - deep / 2f, z - half, x + deep / 2f, z + half);
                        if (_map.Rooms.Exists(r => r.Floor == 0 && Meet(place, Floors.AreaOf(r))) || _free.Take(items).Any(f => Meet(place, f)) || _map.Outlook >= 1 && way.Ways.Exists(a => Meet(place, a))) continue;
                        _free.Add(place);
                        Put(id, x, z, side.AlongX ? (side.Out < 0 ? 0f : 180f) : side.Out < 0 ? 90f : 270f, own);
                    }
                }
            }

            private static bool Meet(Area a, Area b) => a.X0 < b.X1 && b.X0 < a.X1 && a.Z0 < b.Z1 && b.Z0 < a.Z1;

            /// <summary>Nothing but grass: everything else is for the player to place.</summary>
            private void Lawn()
            {
                Track();
                Made.Paint = Moved((x, z) => (Spots(x, z, 9f, 1) * 0.7f, MathF.Max(0f, Spots(x, z, 5f, 2) - 0.6f), MathF.Max(0f, Spots(x, z, 7f, 3) - 0.75f)));
                Lamp("", 0f, 16f, false, By.Truck);
                Ring("street-far", 60f, 105f, 0f);
                if (_map.Outlook >= 1) Ring("street-far", 60f, 86f, 0.5f); // one row is so thin that the edge of the world shows
            }

            private void Street()
            {
                Road(pavement: true);
                Drive("street");
                Made.Paint = Moved((x, z) => (Spots(x, z, 9f, 1) * 0.7f, MathF.Max(0f, Spots(x, z, 5f, 2) - 0.6f), MathF.Max(0f, Spots(x, z, 7f, 3) - 0.75f)));
                string[] houses = { "street-house-1", "street-house-3", "street-house-2" };
                // Next to us and across the road they look at the road; behind us they turn their back.
                for (int n = 0; n < 2; n++)
                {
                    Neighbour(houses[n], 1f, _yard.Z1 + 11.5f + n * 22f, 90f, west: false);
                    Neighbour(houses[2 - n], 1f, _yard.Z0 - 11.5f - n * 22f, 90f, west: false);
                }
                for (int n = -2; n <= 2; n++) Neighbour(houses[(n + 5) % 3], -34f, 9f + n * 22f, 270f, west: true);
                for (int n = -1; n <= 1; n++) Neighbour(houses[(n + 4) % 3], _yard.X1 + 13f, _midZ + n * 22f, 270f, west: false);
                BackFence("street-fence");
                for (float x = -8f; x < _house.X0 - 1f; x += 3.3f) foreach (float z in new[] { _yard.Z0 + 0.7f, _yard.Z1 - 0.7f }) Put("street-hedge", x, z, 0f, 1f, 1.7f, 0.55f, 1.4f);
                Blocked("street-block");
                Put("street-mailbox", -10f, 15.6f, 0f, 1f, 0.25f, 0.1f, 1.4f, By.Truck);
                Put("street-bin", -8f, 16f, 180f, 1f, 0.35f, 0.35f, 1.2f, By.Truck);
                Put("street-bin", -7f, 16.1f, 165f, 1f, 0.35f, 0.35f, 1.2f, By.Truck);
                for (float z = -73f; z < 90f; z += 37f) Far("street-pole", -25.5f, z, 0f, By.World);
                Lamps("street-post-lamp", 24f);
                Scatter(4, 9f, 80f, 0.3f, 0f, 4.5f, 0.3f, "street-tree");
                Scatter(5, 5f, 30f, 0.25f, 0.1f, 1.8f, 0f, "street-bush", "street-shrub", "street-shrub");
                Ring("street-far", 60f, 105f, 0f);
                if (_map.Outlook >= 1) Ring("street-far", 60f, 86f, 0.5f); // one row is so thin that the edge of the world shows
            }

            private void Woods(bool road)
            {
                if (road) { Road(pavement: false); Drive("asphalt"); }
                else Track(); // a track
                Hilly();
                Made.Paint = Forest;
                if (road)
                {
                    BackFence("woods-fence");
                    Lamps("woods-lamp", 40f);
                    Blocked("woods-block");
                    Put("woods-van", -6f, 18f, 90f, 1f, 2.5f, 1.15f, 1.9f, By.Truck);
                    Put("woods-bin", 1f, 16.4f, 180f, 1f, 0.35f, 0.35f, 1.2f, By.Truck);
                    Put("woods-mailbox", -11f, 15.6f, 90f, 1f, 0.1f, 0.3f, 1.4f, By.Truck);
                }
                else Lamp("", 0f, 16f, false, By.Truck);
                float dense = road ? 0.6f : 0.8f;
                Scatter(11, 5.5f, 24f, dense, 0.18f, 4f, 0.35f, "woods-pine-1", "woods-pine-2", "woods-oak", "woods-pine-1", "woods-oak-ivy");
                Scatter(12, 5.5f, 75f, dense, 0f, 26f, 0f, "woods-pine-1-far", "woods-pine-2-far", "woods-oak-far", "woods-pine-1-mid");
                Scatter(13, 2.6f, 14f, road ? 0.4f : 0.55f, 0.12f, 1.3f, 0f, "woods-fern", "woods-fern-2", "woods-fern", "woods-leaves");
                Scatter(14, 7f, 24f, 0.35f, 0.12f, 2.6f, 0f, "woods-bush", "woods-bush-2");
                Scatter(15, 11f, 26f, 0.4f, 0.25f, 3f, 0.6f, "woods-stump", "woods-rock-1", "woods-rock-2");
                Ring("woods-far", 65f, 95f, 2f);
            }

            private void Hills()
            {
                Road(pavement: true);
                Drive("hillroad");
                Hilly();
                Made.Paint = Moved((x, z) => (Spots(x, z, 9f, 21) * 0.9f, MathF.Max(0f, Spots(x, z, 6f, 22) * 1.6f - 0.8f), 0f));
                // Garden walls: on both sides and behind the house.
                for (float x = -9f; x < _yard.X1; x += 4f) foreach (float z in new[] { _yard.Z0 + 0.2f, _yard.Z1 - 0.2f }) Put("hills-hedge", x, z, 0f, 1f);
                for (float z = _yard.Z0 + 2f; z < _yard.Z1; z += 4f) Put("hills-hedge", _yard.X1 - 0.2f, z, 90f, 1f);
                Blocked("hills-block");
                for (float z = -86f; z < 100f; z += 12f) foreach (float x in new[] { -25.6f, -10.2f })
                    if (x < -20f || _moved || z < _space.Z0 - 2f || z > _space.Z1 + 2f) Put("hills-palm", x, z, z * 37f, 1.3f, 0.3f, 0.3f, 3f, By.World);
                Lamps("", 24f);
                Scatter(23, 9f, 60f, 0.3f, 0.15f, 3.5f, 0.3f, "hills-palm", "hills-tree", "hills-palm");
                Scatter(24, 4f, 40f, 0.35f, 0.12f, 1.8f, 0f, "hills-treebush", "hills-bush", "hills-treebush");
                foreach (string id in new[] { "hills-mountain-1", "hills-mountain-2", "hills-mountain-3", "hills-mountain-4" })
                {
                    Asset a = Piece(id); // together they are one ring, as they stand around the house in Willow
                    float x = _midX + a.MidX + a.Aside.X, z = _midZ + a.MidZ + a.Aside.Y;
                    var (toX, toZ) = _shift.Out(x, z);
                    if (!Unwanted(id, x, z)) Made.Pieces.Add(new Placed(id, toX, a.Bottom, toZ, _shift.Turn * 90f, 1f, false) { FromX = x, FromZ = z });
                }
                Ring("hills-far", 55f, 100f, 0f);
            }

            private void Farm()
            {
                Track();
                Hilly();
                Made.Paint = _map.Outlook < 1 ? (x, z) => (Spots(x, z, 10f, 31) * 0.8f, MathF.Max(OnTrack(x, z), Spots(x, z, 6f, 32) - 0.6f), 0f)
                    : (x, z) => (MathF.Max(OnTrack(x, z), Spots(x, z, 10f, 31) * 0.8f), MathF.Max(0f, Spots(x, z, 6f, 32) - 0.6f) * (1f - OnTrack(x, z)), 0f); // bare earth where cars come, not grass
                Fence("farm-fence", 2.7f, 0.2f, x => x < -9f, "farm-fence-broken");
                Put("farm-windmill", _yard.X1 + 6f, _yard.Z1 + 4f, 20f, 1f, by: By.World);
                // Corn on three sides: real plants in front, and flat pictures behind them.
                Area corn = new(_yard.X0, _yard.Z0 - 6f, _yard.X1 + 10f, _yard.Z1 + 8f);
                for (float x = corn.X0 + 7f; x < corn.X1; x += 13.5f) foreach (float z in new[] { corn.Z0, corn.Z1 }) Far("farm-corn", x, z, z > 0f ? 0f : 180f);
                for (float z = corn.Z0 + 7f; z < corn.Z1; z += 13.5f) Far("farm-corn", corn.X1, z, 90f);
                for (float x = corn.X0 - 21f; x < corn.X1 + 45f; x += 13.5f)
                    for (float z = corn.Z0 - 32f; z < corn.Z1 + 32f; z += 3.6f)
                        if (Away(corn, x, z) > (x < corn.X0 ? 9f : 3f) && !Near(x, z, 9f)) Far("farm-corn-far", x + Chance((int)x, (int)z, 33) * 2f, z, Chance((int)z, (int)x, 34) < 0.5f ? 0f : 180f);
                Scatter(35, 12f, 70f, 0.12f, 0.08f, 9f, 0.5f, "farm-tree");
                Scatter(36, 3f, 14f, 0.3f, 0.1f, 1.8f, 0f, "farm-grass", "farm-grass-2", "farm-grass-2");
                Scatter(37, 13f, 20f, 0.3f, 0.2f, 3f, 0.7f, "farm-rock");
                Lamp("", 0f, 16f, false, By.Truck);
                Ring("farm-far", 24f, 90f, 1f);
            }

            private void Camp()
            {
                Track();
                Hilly();
                Made.Paint = Forest;
                Gate("camp-gate", 1.35f);
                Lamp("", 0f, 16f, false, By.Truck);
                Scatter(41, 7f, 26f, 0.55f, 0.16f, 4.5f, 0.35f, "camp-pine-1", "camp-pine-4", "camp-pine-3", "camp-pine-4");
                Scatter(42, 7.5f, 75f, 0.6f, 0f, 28f, 0f, "camp-pine-1", "camp-tree", "camp-pine-4", "camp-pine-3");
                Scatter(43, 4.5f, 18f, 0.3f, 0.12f, 1.8f, 0f, "camp-willow", "camp-grass", "camp-grass");
                Scatter(44, 12f, 26f, 0.4f, 0.3f, 3f, 0.8f, "camp-rock", "camp-stump");
                Ring("camp-far", 72f, 95f, 2f);
            }

            /// <summary>Ridgeview: houses with two floors, long white fences and big trees.</summary>
            private void Suburb()
            {
                Road(pavement: true);
                Drive("street");
                Made.Paint = Moved((x, z) => (Spots(x, z, 9f, 1) * 0.7f, MathF.Max(0f, Spots(x, z, 5f, 2) - 0.6f), MathF.Max(0f, Spots(x, z, 7f, 3) - 0.75f)));
                // A row of houses, each as far from the next as their widths ask for.
                void Row(float front, float z, int way, float angle, bool west, float room, params string[] ids)
                {
                    foreach (string id in ids)
                    {
                        float wide = Piece(id).Width;
                        Neighbour(id, front, z + way * wide / 2f, angle, west);
                        z += way * (wide + room);
                    }
                }
                Row(1f, _yard.Z1 + 2.5f, 1, 90f, false, 6f, "suburb-house-1", "suburb-house-4", "suburb-house-6");
                Row(1f, _yard.Z0 - 2.5f, -1, 90f, false, 6f, "suburb-house-3", "suburb-house-2", "suburb-house-5");
                Row(-36f, -62f, 1, 270f, true, 7f, "suburb-house-5", "suburb-house-4", "suburb-house-1", "suburb-house-2", "suburb-house-3", "suburb-house-6");
                Row(_yard.X1 + 12f, _midZ - 34f, 1, 270f, false, 7f, "suburb-house-6", "suburb-house-5", "suburb-house-6");
                BackFence("suburb-fence");
                for (float z = _yard.Z0 + 1.2f; z < _yard.Z1 - 1f; z += 2.02f)
                    if (!_ways.Exists(w => Away(w, -9.6f, z) < 1.3f) && Away(_space, -9.6f, z) > 1.3f) Put("suburb-picket", -9.6f, z, 90f, 1f, 0.1f, 1f, 1.1f);
                foreach (float z in new[] { -52f, -33f, 48f, 67f }) Far("suburb-fence-long", 30f, z, 90f, By.World);
                Blocked("suburb-block");
                Put("suburb-mailbox", -10.6f, 15.6f, 0f, 1f, 0.35f, 0.15f, 1.4f, By.Truck);
                Put("suburb-bin", -8f, 16f, 180f, 1f, 0.4f, 0.4f, 1.3f, By.Truck);
                Put("suburb-umbrella", _yard.X1 - 3f, _yard.Z1 - 3f, 0f, 1f, 0.1f, 0.1f, 2.2f);
                Lamps("suburb-lamp", 30f);
                Scatter(51, 10f, 34f, 0.34f, 0.05f, 4.5f, 0.35f, "suburb-tree");
                Scatter(52, 11f, 85f, 0.45f, 0f, 28f, 0f, "suburb-tree-far");
                Scatter(53, 5f, 26f, 0.25f, 0.1f, 1.8f, 0f, "street-bush", "street-shrub", "street-shrub");
                Ring("suburb-bushes-far", 63.6f, 88f, 0f);
                Ring("suburb-far", 81f, 104f, 0f);
            }

            /// <summary>Nell's Diner: a road through the sand with power poles, and dunes behind which nothing can be seen.</summary>
            private void Desert()
            {
                Road(pavement: false);
                Drive("highway");
                Hilly();
                Made.Paint = Moved((x, z) => (Spots(x, z, 13f, 54) * 0.8f, MathF.Max(0f, Spots(x, z, 7f, 55) - 0.62f), MathF.Max(0f, Spots(x, z, 11f, 56) - 0.5f)));
                Made.RoadPaint = Moved((x, z) => (MathF.Max(0f, Spots(x, z, 6f, 57) - 0.75f), MathF.Max(0f, Spots(x, z, 9f, 58) - 0.7f), 1f - Ramp(0.2f, 1.8f, MathF.Min(x - RoadWest, RoadEast - x) + Spots(x, z, 3f, 59) - 0.5f)));
                Fence("desert-net", Piece("desert-net").Width, 0.15f, x => x < _house.X0, "desert-net-broken");
                Blocked("desert-block");
                for (float z = -103f; z < 130f; z += 37f) Far("desert-pole", -26.5f, z, 0f, By.World);
                Far("desert-sign", -31f, 24f, 0f, By.World);
                Put("desert-car", -6f, 18f, 82f, 1f, 2.2f, 1.1f, 1.3f, By.Truck);
                Put("desert-dumpster", 1f, 16.6f, 180f, 1f, 0.95f, 0.5f, 1f, By.Truck);
                Lamp("", 0f, 16f, false, By.Truck);
                Scatter(61, 11f, 90f, 0.4f, 0.1f, 3.5f, 0.35f, "desert-cactus-1", "desert-cactus-2", "desert-cactus-1");
                Scatter(62, 5f, 60f, 0.36f, 0.14f, 1.8f, 0f, "desert-bush");
                Scatter(63, 7f, 45f, 0.35f, 0.08f, 3f, 0.6f, "desert-rock");
            }

            /// <summary>Point Hope: behind the garden the land ends, and a lighthouse stands on a headland in the sea.</summary>
            private void Coast()
            {
                Road(pavement: false);
                Drive("hillroad");
                Hilly();
                Area yard = _shift.In(_yard);
                float mid = (yard.Z0 + yard.Z1) / 2f;
                Made.Paint = Moved((x, z) => (MathF.Min(1f, Spots(x, z, 9f, 64) * 0.9f + 0.7f * Ramp(-9f, -1f, x - Shore(yard, z))), MathF.Max(0f, Spots(x, z, 6f, 65) * 1.6f - 0.8f), 0f));
                Flat("coast-sea", yard.X1, mid, 0.04f);
                Fence("coast-fence", Piece("coast-fence").Width, 0.25f, x => x < -9f, post: "coast-post");
                Blocked("coast-block");
                // Rocks where the grass stops, and cliffs across the bay.
                string[] rocks = { "coast-rock-1", "coast-rock-7", "coast-cliff-2", "coast-rock-4", "coast-cliff-3", "coast-rock-3" };
                for (int n = -13; n <= 13; n++)
                {
                    float z = mid + n * 7.5f + 3f * Chance(n, 0, 66), x = Shore(yard, z);
                    Stone(rocks[(int)(Chance(n, 1, 66) * rocks.Length)], x + 1f + 3f * Chance(n, 2, 66), z, Chance(n, 3, 66) * 360f, 0.7f + 0.5f * Chance(n, 4, 66), 0.6f);
                    if (n % 3 == 0) Stone("coast-rock-2", x + 24f + 22f * Chance(n, 5, 66), z + 3f, Chance(n, 6, 66) * 360f, 0.5f + 0.4f * Chance(n, 7, 66), 0f);
                }
                Stone("coast-cliff-far", yard.X1 + 105f, mid - 95f, 0f, 0.8f, 6f);
                Stone("coast-rocks-far", yard.X1 + 92f, mid - 12f, 30f, 0.35f, 2f);
                Stone("coast-rocks-far", yard.X1 + 60f, mid + 78f, 200f, 0.3f, 2f);
                Far("lake-lighthouse", yard.X1 + CapeEast, mid + CapeNorth, 0f, By.World);
                Far("coast-bench", yard.X1 + 6f, mid + 3f, 270f, By.World);
                Far("coast-bell", yard.X1 + 7f, mid - 7f, 0f, By.World);
                Lamps("coast-lamp", 24f);
                Scatter(67, 5f, 30f, 0.34f, 0.08f, 3f, 0.25f, "coast-pine-1", "coast-pine-3", "coast-pine-1");
                Scatter(68, 9f, 40f, 0.25f, 0.1f, 3f, 0.8f, "coast-rock-1");
                for (int n = 0; n < 4; n++) Ring($"coast-pine-{n % 3 + 1}-far", 11f, 62f + n * 11f, 0.6f, 0.7f);
            }

            /// <summary>Maple Lodge in autumn: a lake with a jetty behind the garden.</summary>
            private void Lake()
            {
                Track();
                Hilly();
                Made.Paint = Forest;
                Area yard = _shift.In(_yard);
                float mid = (yard.Z0 + yard.Z1) / 2f, shore = yard.X1 + LakeEast - LakeWide;
                Flat("lake-water", yard.X1 + LakeEast, mid, 1f);
                _free.Add(_shift.Out(new Area(yard.X1 - 4f, mid - 10f, shore + 4f, mid + 10f))); // the lake can be seen from the garden
                Gate("lake-gate", 1.3f);
                Lamp("", 0f, 16f, false, By.Truck);
                for (int n = 0; n < 3; n++) Afloat("lake-pier", shore - 2f + n * 5.3f, mid, 0f, 1f, -1.5f);
                Afloat("lake-canoe", shore + 7f, mid - 3.2f, 100f, 1f, -0.25f);
                Far("lake-tent", yard.X1 - 6f, yard.Z1 + 6f, 0f, By.World);
                Far("lake-picnic", yard.X1 + 4f, mid + 7f, 20f, By.World);
                foreach (float z in new[] { 5.5f, 8.5f }) Far("lake-logs", yard.X1 + 4f, mid - z, z < 7f ? 0f : 10f, By.World);
                Far("lake-lighthouse", yard.X1 + 96f, mid + 24f, 0f, By.World);
                Scatter(71, 7f, 26f, 0.5f, 0.14f, 4.5f, 0.35f, "lake-pine-2", "lake-tree-1", "lake-pine-3", "lake-tree-3");
                Scatter(72, 7.5f, 78f, 0.55f, 0f, 28f, 0f, "lake-tree-1", "lake-tree-3", "lake-tree-2", "lake-tree-1", "lake-pine-2");
                Scatter(73, 5f, 20f, 0.3f, 0.12f, 1.8f, 0f, "lake-bush-1", "lake-bush-2");
                Ring("lake-far", 72f, 100f, 2f);
            }

            // ── What they are made of ───────────────────────────────────────────

            /// <summary>Between its two posts the truck comes by.</summary>
            private void Gate(string id, float size)
            {
                if (!_truck.IsUsual && (Hits("woods-block", _truck.At(-12f, 8.7f), 0f, 1f) || Hits("woods-block", _truck.At(-12f, 14.5f), 0f, 1f))) return;
                Put(id, -12f, 11.6f, 90f, size, by: By.Truck);
                foreach (float z in new[] { 8.7f, 14.5f }) Hard(_truck.At(new Area(-12.3f, z - 0.2f, -11.7f, z + 0.2f)), 4f);
            }

            /// <summary>Water lies under the land around it, so nothing can be in its way.</summary>
            private void Flat(string id, float x, float z, float size)
            {
                var at = _shift.Out(x, z);
                Made.Pieces.Add(new Placed(id, at.x, Water[_theme.Id], at.z, _shift.Turn * 90f, size, false) { FromX = x, FromZ = z });
            }

            /// <summary>In or above the water, not on the bottom.</summary>
            private void Afloat(string id, float x, float z, float angle, float size, float above) => Whole(id, x, z, angle, size, Water[_theme.Id] + above);

            /// <summary>A rock, also where the land goes down; "sunk" metres of it are in the ground.</summary>
            private void Stone(string id, float x, float z, float angle, float size, float sunk)
            {
                var at = _shift.Out(x, z);
                Whole(id, x, z, angle, size, Made.Height(at.x, at.z) - sunk);
            }

            private void Whole(string id, float x, float z, float angle, float size, float y)
            {
                if (Unwanted(id, x, z)) return;
                var at = _shift.Out(x, z);
                angle += _shift.Turn * 90f;
                Asset a = Piece(id);
                if (Away(_yard, at.x, at.z) < MathF.Max(a.Width, a.Depth) * size / 2f || Hits(id, at, angle, size)) return;
                Made.Pieces.Add(new Placed(id, at.x, y, at.z, Layout.Degrees(angle), size, false) { FromX = x, FromZ = z });
            }

            private bool Wet(float x, float z) => Made.Height(x, z) < -0.15f; // land without water never goes below 0

            private void Road(bool pavement)
            {
                Area land = Made.Ground[0].Area;
                float from = _shift.IsNone ? _midZ - Ends : -2f * Ends, to = _shift.IsNone ? _midZ + Ends : 2f * Ends; // moved: as long as there is land
                Made.Ground.Add(new Patch(OnLand(new Area(RoadWest, from, RoadEast, to)), _theme.Road));
                _free.Add(_shift.Out(new Area(RoadWest - 2.5f, from, RoadEast + 2.5f, to)));
                if (!_shift.IsNone) _across.Add(_free[^1]);
                // Where there is no pavement the edges are dirt.
                Made.RoadPaint = Moved((x, z) => (Spots(x, z, 5f, 7) * 0.5f, 0.4f + 0.6f * Spots(x, z, 8f, 8), pavement ? MathF.Max(0f, Spots(x, z, 4f, 9) - 0.6f) : 1f - Ramp(0f, 0.9f, MathF.Min(x - RoadWest, RoadEast - x))));
                if (!pavement) return;
                if (_moved)
                {
                    foreach (var (west, east) in new[] { (RoadWest - 2.4f, RoadWest), (RoadEast, RoadEast + 2.2f) })
                        foreach (Area part in Floors.Minus(OnLand(new Area(west, from, east, to)), _kept)) Slab(part, _theme.Road, 0.07f);
                    return;
                }
                // The west one is past the invisible wall. The east one has a gap for the drive.
                Slab(new Area(RoadWest - 2.4f, _midZ - Ends, RoadWest, _midZ + Ends), _theme.Road, 0.07f);
                Slab(new Area(RoadEast, _midZ - Ends, RoadEast + 2.2f, _space.Z0), _theme.Road, 0.07f);
                Slab(new Area(RoadEast, _space.Z1, RoadEast + 2.2f, _midZ + Ends), _theme.Road, 0.07f);

                Area OnLand(Area a) { a = _shift.Out(a); return new Area(MathF.Max(a.X0, land.X0), MathF.Max(a.Z0, land.Z0), MathF.Min(a.X1, land.X1), MathF.Min(a.Z1, land.Z1)); }
            }

            private void Drive(string look)
            {
                float top = SlabTop;
                if (!_moved) Slab(new Area(RoadEast, _space.Z0, 4f, _space.Z1), look, SlabTop);
                else Slab(_truck.At(new Area(-10f, 9f, 4f, 14.2f)), look, SlabTop);
                foreach (Area way in _ways) Slab(way, look, top += 0.0002f); // they cross each other
                foreach (Area part in _drive) Slab(part, look, top += 0.0002f);
                _ways.AddRange(_drive);
            }

            /// <summary>From the front of the truck to the road, around the house, and not over the walkway when that is possible. Empty: there is no way.</summary>
            private List<Area> FindDrive(Walkway way)
            {
                const float half = 2.6f, far = 60f;
                Area road = _shift.Out(new Area(RoadWest, -2f * Ends, RoadEast, 2f * Ends)), within = new(_yard.X0 - far, _yard.Z0 - far, _yard.X1 + far, _yard.Z1 + far);
                if (Meet(_space, road)) return new List<Area>(); // it is parked on the street
                var start = _truck.At(-10f - half, TruckPlace.Middle);
                List<Area> solid = _kept.Append(_truck.Body).ToList();
                List<(float x, float z)> corners = null;
                foreach (bool open in new[] { true, false })
                    corners ??= new Route(start, half, 1.5f, open ? solid.Concat(way.Ways).ToList() : solid, within, Array.Empty<(float, float)>(), 1f).To(road);
                var parts = new List<Area>();
                if (corners == null) return parts;
                for (int n = 1; n < corners.Count; n++)
                {
                    var (a, b) = (corners[n - 1], corners[n]);
                    parts.AddRange(Floors.Minus(new Area(MathF.Min(a.x, b.x) - half, MathF.Min(a.z, b.z) - half, MathF.Max(a.x, b.x) + half, MathF.Max(a.z, b.z) + half), _kept.Append(road)));
                }
                return parts;
            }

            /// <summary>Without a road there is a track: straight on from the front of the truck, where no house is in the way.</summary>
            private void Track()
            {
                Area track = _truck.At(new Area(-Ends, 10f, 3f, 13.2f));
                if (_moved && _map.Rooms.Exists(r => r.Floor == 0 && Meet(track, Floors.AreaOf(r)))) track = _space;
                _ways.Add(track);
                if (_moved) _kept.Add(track);
            }

            /// <summary>A pattern on the ground that goes along with the surroundings.</summary>
            private Func<float, float, (float, float, float)> Moved(Func<float, float, (float, float, float)> paint)
            {
                if (_shift.IsNone) return paint;
                Shift shift = _shift;
                return (x, z) => { var (a, b) = shift.In(x, z); return paint(a, b); };
            }

            /// <summary>Whether a thing would be in the house, in the truck, or where players or the truck come by.</summary>
            private bool Hits(string id, (float x, float z) at, float angle, float size, float margin = 0.1f)
            {
                if (!_moved) return false;
                Asset a = Piece(id);
                float w = a.Width * size / 2f, d = a.Depth * size / 2f, around = MathF.Sqrt(w * w + d * d) + margin;
                var (sin, cos) = MathF.SinCos(angle * MathF.PI / 180f);
                foreach (Area kept in _kept)
                {
                    if (Away(kept, at.x, at.z) > around) continue;
                    int n = Math.Max(1, (int)MathF.Ceiling(w * 2f / 0.8f)), m = Math.Max(1, (int)MathF.Ceiling(d * 2f / 0.8f));
                    for (int i = 0; i <= n; i++)
                        for (int j = 0; j <= m; j++)
                        {
                            float right = (2f * i / n - 1f) * w, ahead = (2f * j / m - 1f) * d;
                            if (Away(kept, at.x + right * cos + ahead * sin, at.z + ahead * cos - right * sin) <= margin) return true;
                        }
                }
                return false;
            }

            private void Hard(Area a, float high) => Made.Boxes.Add(new SolidBox(a.X0, 0f, a.Z0, a.X1, high, a.Z1));

            /// <summary>From a place as it would be while nothing was moved.</summary>
            private ((float x, float z) at, int turn) Now(float x, float z, By by) => by switch
            {
                By.Truck => (_truck.At(x, z), _truck.Turn),
                By.World => (_shift.Out(x, z), _shift.Turn),
                _ => ((x, z), 0)
            };

            private void Slab(Area a, string look, float top) => Made.Slabs.Add(new Block(a.X0, GroundTop - 0.1f, a.Z0, a.X1, top, a.Z1, look, BlockKind.Floor));

            private void Neighbour(string id, float front, float z, float angle, bool west)
            {
                var (wide, deep) = SizeOf(id);
                float x = front + (west ? -deep / 2f : deep / 2f);
                if (_moved) (wide, deep) = (Piece(id).Width, Piece(id).Depth);
                Area place = _shift.Out(new Area(x - deep / 2f - 1f, z - wide / 2f - 1f, x + deep / 2f + 1f, z + wide / 2f + 1f));
                // Moved: not in our own garden, on the drive or on the street.
                if (_moved && (Meet(place, new Area(MathF.Min(_house.X0, _space.X0) - 1f, _yard.Z0, _yard.X1, _yard.Z1)) || _kept.Exists(k => Meet(place, k)))) return;
                Far(id, x, z, angle, By.World);
                _free.Add(place);
                if (!_shift.IsNone) _across.Add(place);
                if (_moved && Meet(place, _yard)) Hard(new Area(place.X0 + 1f, place.Z0 + 1f, place.X1 - 1f, place.Z1 - 1f), 4f);
            }

            /// <summary>Around the garden behind the front of the house.</summary>
            private void BackFence(string id) => Fence(id, SizeOf(id).wide, 0.15f, x => x < _house.X0);

            private void Fence(string id, float wide, float inside, Func<float, bool> skipped, string broken = null, string post = null)
            {
                float x0 = _yard.X0, x1 = _yard.X1 - inside, z0 = _yard.Z0 + inside, z1 = _yard.Z1 - inside;
                int n = (int)MathF.Ceiling((x1 - x0) / wide), m = (int)MathF.Ceiling((z1 - z0) / wide);
                string One(int i, int seed) => broken != null && Chance(i, seed, 51) < 0.2f ? broken : id;
                for (int i = 0; i < n; i++)
                {
                    float x = x1 - (i + 0.5f) * (x1 - x0) / n;
                    if (skipped(x)) continue;
                    Put(One(i, 1), x, z0, 0f, 1f);
                    Put(One(i, 2), x, z1, 180f, 1f);
                    if (post != null) foreach (float z in new[] { z0, z1 }) Put(post, x + (x1 - x0) / n / 2f, z, 0f, 1f);
                }
                for (int i = 0; i < m; i++)
                {
                    Put(One(i, 3), x1, z0 + (i + 0.5f) * (z1 - z0) / m, 270f, 1f);
                    if (post != null && i > 0) Put(post, x1, z0 + i * (z1 - z0) / m, 0f, 1f);
                }
            }

            /// <summary>Why nobody can walk or drive on.</summary>
            private void Blocked(string id)
            {
                Area yard = _shift.In(_yard);
                foreach (float z in new[] { yard.Z0 + 0.6f, yard.Z1 - 0.6f })
                    for (float x = RoadWest + 1.2f; x < RoadEast; x += 2.4f) Put(id, x, z, 6f * Chance((int)x, (int)z, 61) - 3f, 1f, 1f, 0.4f, 0.8f, By.World);
            }

            private void Lamps(string id, float every)
            {
                foreach (float x in new[] { RoadEast + 0.5f, RoadWest - 0.5f })
                    for (float z = 8f - 3f * every + (x < -20f ? every / 2f : 0f); z < 90f; z += every) Lamp(id, x, z, true, By.World);
            }

            /// <param name="id">Empty: the lamp post of Test_Level itself.</param>
            private void Lamp(string id, float x, float z, bool post, By by)
            {
                float ownX = x, ownZ = z;
                (x, z) = Now(x, z, by).at;
                if (_moved && _kept.Exists(k => Away(k, x, z) < 0.3f)) return;
                Made.Lamps.Add((x, z));
                if (post && id != "") Put(id, ownX, ownZ, id == "suburb-lamp" && ownX < -20f ? 180f : 0f, 1f, by: by); // it hangs over the road
                if (In(x, z)) Made.Boxes.Add(new SolidBox(x - 0.12f, 0f, z - 0.12f, x + 0.12f, 4f, z + 0.12f));
                _free.Add(new Area(x - 0.5f, z - 0.5f, x + 0.5f, z + 0.5f));
            }

            private bool In(float x, float z) => Away(_yard, x, z) <= 0f;

            /// <summary>One thing at a chosen place, with a box as big as this from its middle when players can come there.</summary>
            private void Put(string id, float x, float z, float angle, float size, float halfX = 0f, float halfZ = 0f, float high = 0f, By by = By.House)
            {
                if (Unwanted(id, x, z)) return;
                float ownX = x, ownZ = z;
                ((x, z), int turn) = Now(x, z, by);
                angle += turn * 90f;
                if ((turn & 1) != 0) (halfX, halfZ) = (halfZ, halfX);
                if (by == By.House && Behind(x, z)) return;
                if (id is not ("camp-gate" or "lake-gate") && Hits(id, (x, z), angle, size) || Wet(x, z)) return;
                Made.Pieces.Add(new Placed(id, x, Made.Height(x, z) + GroundTop, z, Layout.Degrees(angle), size, Away(_yard, x, z) < 12f) { FromX = ownX, FromZ = ownZ });
                if (halfX <= 0f) return;
                _free.Add(new Area(x - halfX, z - halfZ, x + halfX, z + halfZ));
                if (In(x, z)) Made.Boxes.Add(new SolidBox(x - halfX, 0f, z - halfZ, x + halfX, high, z + halfZ));
            }

            /// <summary>Whether the street or a neighbour is between the house and this place, or on it.</summary>
            private bool Behind(float x, float z)
            {
                float midX = (_house.X0 + _house.X1) / 2f, midZ = (_house.Z0 + _house.Z1) / 2f;
                foreach (Area a in _across)
                    for (float part = 1f; part > 0f; part -= 0.05f)
                        if (Away(a, midX + (x - midX) * part, midZ + (z - midZ) * part) <= 0f) return true;
                return false;
            }

            private void Far(string id, float x, float z, float angle, By by = By.House)
            {
                if (Unwanted(id, x, z)) return;
                var (at, turn) = Now(x, z, by);
                if (Hits(id, at, angle + turn * 90f, 1f) || Wet(at.x, at.z)) return;
                Made.Pieces.Add(new Placed(id, at.x, Made.Height(at.x, at.z) + GroundTop, at.z, Layout.Degrees(angle + turn * 90f), 1f, false) { FromX = x, FromZ = z });
            }

            private bool Near(float x, float z, float margin) =>
                Away(_space, x, z) < margin || _map.Rooms.Any(r => r.Floor >= 0 && Away(new Area(r.X, r.Z, r.East, r.North), x, z) < margin)
                || _ways.Any(w => Away(w, x, z) < MathF.Min(margin, 1.2f)) || _free.Any(f => Away(f, x, z) < MathF.Min(margin, 1f));

            /// <param name="reach">How far from the garden there are still some.</param>
            /// <param name="chance">That there is one in a square of "step" metres; "inYard" within the garden.</param>
            /// <param name="margin">Stays free around the house and the truck. More than the usual few metres: only that far from the garden.</param>
            /// <param name="trunk">Half as wide as what players bump into.</param>
            private void Scatter(int seed, float step, float reach, float chance, float inYard, float margin, float trunk, params string[] ids)
            {
                bool outOnly = inYard <= 0f;
                Area yard = _shift.In(_yard); // the grid goes along with the surroundings
                int x0 = (int)MathF.Floor((yard.X0 - reach) / step), x1 = (int)MathF.Ceiling((yard.X1 + reach) / step), z0 = (int)MathF.Floor((yard.Z0 - reach) / step), z1 = (int)MathF.Ceiling((yard.Z1 + reach) / step);
                for (int i = x0; i <= x1; i++)
                    for (int j = z0; j <= z1; j++)
                    {
                        float ownX = (i + 0.15f + 0.7f * Chance(i, j, seed * 10)) * step, ownZ = (j + 0.15f + 0.7f * Chance(i, j, seed * 10 + 1)) * step;
                        var (x, z) = _shift.Out(ownX, ownZ);
                        float away = Away(_yard, x, z);
                        if (away > reach || Chance(i, j, seed * 10 + 2) >= (away > 0f ? chance : inYard) * _plants) continue;
                        if (outOnly && away < (margin > 20f ? margin - 2f : 1.5f) || away > 0f && away < 1f || Near(x, z, MathF.Min(margin, 9f))) continue;
                        string id = ids[(int)(Chance(i, j, seed * 10 + 3) * ids.Length)];
                        if (Unwanted(id, ownX, ownZ) || Wet(x, z)) continue;
                        float size = 0.8f + 0.4f * Chance(i, j, seed * 10 + 4);
                        Made.Pieces.Add(new Placed(id, x, Made.Height(x, z) + GroundTop, z, Layout.Degrees(MathF.Floor(Chance(i, j, seed * 10 + 5) * 360f) + _shift.Turn * 90f), size, away < 12f) { FromX = ownX, FromZ = ownZ });
                        if (trunk > 0f && away <= 0f) Made.Boxes.Add(new SolidBox(x - trunk * size, 0f, z - trunk * size, x + trunk * size, trunk > 0.5f ? 0.8f : 4f, z + trunk * size));
                    }
            }

            /// <summary>Pictures of trees all around, turned to the house: where the world seems to go on.</summary>
            /// <param name="some">Pictures of one tree: this part of the places has one, not on the road and not all just as far.</param>
            private void Ring(string id, float wide, float distance, float sunk, float some = 1f)
            {
                int n = (int)MathF.Ceiling(2f * MathF.PI * distance / (wide * 0.9f));
                for (int i = 0; i < n; i++)
                {
                    float angle = 360f * i / n;
                    var (sin, cos) = MathF.SinCos(angle * MathF.PI / 180f);
                    float far = some < 1f ? distance + 9f * Chance(i, (int)distance, 83) : distance, ownX = _midX + sin * far, ownZ = _midZ + cos * far;
                    var (x, z) = _shift.Out(ownX, ownZ);
                    if (Unwanted(id, ownX, ownZ) || Hits(id, (x, z), angle + _shift.Turn * 90f, 1f) || Wet(x, z)) continue;
                    if (some < 1f && (Chance(i, (int)distance, 84) > some * _plants || _free.Exists(f => Away(f, x, z) < 2f))) continue;
                    Made.Pieces.Add(new Placed(id, x, MathF.Max(0f, Made.Height(x, z) - sunk), z, _shift.Turn == 0 ? angle : Layout.Degrees(angle + _shift.Turn * 90f), 1f, false) { FromX = ownX, FromZ = ownZ });
                }
            }

            private void Hilly() => Made.Height = Surroundings.Hilly(_theme, _yard, _drive, _shift);

            /// <summary>1 on the way to the house, 0 beside it.</summary>
            private float OnTrack(float x, float z)
            {
                float best = 0f, wobble = (Spots(x, z, 2.5f, 72) - 0.5f) * 1.2f;
                foreach (Area way in _ways) best = MathF.Max(best, 1f - Ramp(0f, 1.6f, Away(way, x, z) + wobble));
                return best;
            }

            private (float r, float g, float b) Forest(float x, float z)
            {
                float track = OnTrack(x, z), grass = (1f - Ramp(-2f, 14f, Away(_yard, x, z) - 2f)) * 0.7f + Spots(x, z, 8f, 73) * 0.5f - 0.15f, leaves = MathF.Max(0f, Spots(x, z, 6f, 74) * 1.5f - 0.85f);
                return (MathF.Max(track, Spots(x, z, 11f, 75) * 0.8f * (1f - Math.Clamp(grass, 0f, 1f))), Math.Clamp(grass, 0f, 1f) * (1f - track), leaves * (1f - track));
            }
        }
    }
}
