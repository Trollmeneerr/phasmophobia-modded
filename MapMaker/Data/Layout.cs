using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>A block from one corner to the opposite one, in metres. Tint: a colour over its look, one of <see cref="Paints"/>.</summary>
    public readonly record struct Block(float X0, float Y0, float Z0, float X1, float Y1, float Z1, string Look, BlockKind Kind, int Floor = 0, string Tint = null, float Size = 1f);

    public enum BlockKind { Wall, Floor, Ceiling }

    /// <summary>A place against a wall inside a room. "Turn" is the way it faces: 0 north, 1 east, 2 south, 3 west.</summary>
    public readonly record struct WallSpot(float X, float Z, int Facing);

    /// <summary>A rectangle of ground, seen from above.</summary>
    public readonly record struct Area(float X0, float Z0, float X1, float Z1);

    /// <summary>
    /// All the geometry of a map: which rooms touch, where doors fit, and which blocks the building is made of.
    /// Each room makes the inner half of its own walls, so that two rooms with a different look can share a wall. Where
    /// there is no room on the other side, the outer half is added.
    /// </summary>
    public static class Layout
    {
        public const float Snap = 0.5f, Height = 2.5f, Half = 0.1f, DoorHeight = 2.1f, MaxRoom = 16f;
        /// <summary>From wall middle to wall middle: half a metre is free inside, just enough to stand in.</summary>
        public const float MinRoom = 0.7f;
        /// <summary>From one floor to the next: the room, its ceiling and the floor on that. The game's own staircase in Test_Level is just as high.</summary>
        public const float Storey = Height + 0.2f;
        /// <summary>The height in the world of a floor: see <see cref="Floors"/>.</summary>
        public static float BaseOf(int floor) => floor * Storey;
        /// <summary>The ground beside the truck where can be built. The truck's back doors are at x 1, z 11.5.</summary>
        public const float West = 7f, East = 37f, South = -9f, North = 33f;
        /// <summary>The ground that is laid under everything, truck included. Players can't leave it.</summary>
        public static readonly Area Ground = new(-25f, -20f, 48f, 44f);
        public const float ClosetWidth = 1.6f, ClosetDepth = 1f;
        private const float Tiny = 0.01f;

        public static float Snapped(float value) => MathF.Round(value / Snap) * Snap;
        private static bool OnGrid(float value) => MathF.Abs(value - Snapped(value)) < 0.001f;
        private static bool Same(float a, float b) => MathF.Abs(a - b) < Tiny;

        // ── Rooms ───────────────────────────────────────────────────────────────

        public static RoomData RoomAt(MapData map, float x, float z, int floor) => map.Rooms.FindLast(r => r.Floor == floor && r.Contains(x, z)) ?? OnSeam(map, x, z, floor);

        /// <summary>The room an item is in.</summary>
        public static RoomData RoomAt(MapData map, ItemData item) => RoomAt(map, item.X, item.Z, item.Floor);

        /// <summary>On the line between two rectangles of one room there is no wall: that is in the room too.</summary>
        private static RoomData OnSeam(MapData map, float x, float z, int floor)
        {
            foreach (RoomData r in map.Rooms)
                if (r.PartOf != 0 && r.Floor == floor && Touches(r) && map.Rooms.Find(o => o != r && Shape.Together(o, r) && Touches(o)) is { } other && Shape.Shared(r, other) > 0f) return r;
            return null;
            bool Touches(RoomData r) => x >= r.X - Tiny && x <= r.East + Tiny && z >= r.Z - Tiny && z <= r.North + Tiny;
        }

        /// <summary>Whether an item belongs to this rectangle. An own hiding place is as a whole where its box is.</summary>
        public static bool IsIn(MapData map, RoomData tile, ItemData item)
        {
            if (item.Hide != 0) item = Hideout.BoxOf(map, item) ?? item;
            return tile.Contains(item) || RoomAt(map, item) == tile;
        }

        public static bool Overlap(RoomData a, RoomData b) =>
            a.Floor == b.Floor && a.X < b.East - Tiny && b.X < a.East - Tiny && a.Z < b.North - Tiny && b.Z < a.North - Tiny;

        public static bool OnPlot(RoomData r) => r.X >= West - Tiny && r.East <= East + Tiny && r.Z >= South - Tiny && r.North <= North + Tiny;

        public static bool OnPlot(float x, float z) => x >= West && x <= East && z >= South && z <= North;

        private static bool AnyRoomIn(MapData map, int floor, float x0, float z0, float x1, float z1) =>
            map.Rooms.Any(r => r.Floor == floor && r.X < x1 - Tiny && x0 < r.East - Tiny && r.Z < z1 - Tiny && z0 < r.North - Tiny);

        // ── Things on walls ─────────────────────────────────────────────────────

        public static float WidthOf(WallKind kind) => kind switch { WallKind.Door => 0.98f, WallKind.Passage => 1.6f, WallKind.Closet => 0.78f, WallKind.Window => 1.2f, WallKind.Open => 2f, WallKind.Switch => 0.1f, _ => 0.6f };
        public static float WidthOf(WallPart part) => part.Kind == WallKind.Window ? Windows.SizeOf(part).Hole : part.Width > 0f ? part.Width : WidthOf(part.Kind, part.Style);
        /// <summary>Of one that has no width of its own.</summary>
        private static float WidthOf(WallKind kind, string style) => kind switch
        {
            WallKind.Window => Windows.Get(style).Hole,
            WallKind.Door when Doors.WideOf(style) is > 0f and var wide => wide,
            WallKind.Breaker when BreakerStyles.Get(style) is { } box => MathF.Max(WidthOf(kind), box.Asset.Width),
            _ => WidthOf(kind)
        };
        public static bool IsGap(WallKind kind) => !Hangs(kind);
        /// <summary>It hangs on one side of a wall; Flip says which.</summary>
        public static bool Hangs(WallKind kind) => kind is WallKind.Breaker or WallKind.Switch;

        /// <summary>The rooms on both sides of a wall part: "low" is west or south of the line, "high" east or north.</summary>
        public static (RoomData low, RoomData high) Sides(MapData map, WallPart part)
        {
            float margin = Hangs(part.Kind) ? 0f : Half;
            float from = part.At - WidthOf(part) / 2f - margin, to = part.At + WidthOf(part) / 2f + margin;
            float Start(RoomData r) => part.AlongZ ? r.Z : r.X;
            float End(RoomData r) => part.AlongZ ? r.North : r.East;
            RoomData Side(Func<RoomData, float> edge)
            {
                if (map.Rooms.Find(r => r.Floor == part.Floor && Same(edge(r), part.Line) && Start(r) <= from + Tiny && End(r) >= to - Tiny) is { } one) return one;
                // The wall may go on along another rectangle of the same room.
                if (map.Rooms.Find(r => r.Floor == part.Floor && Same(edge(r), part.Line) && Start(r) <= part.At + Tiny && End(r) >= part.At - Tiny && Shape.IsJoined(map, r)) is not { } middle) return null;
                float a = Start(middle), b = End(middle);
                for (bool more = true; more;)
                {
                    more = false;
                    foreach (RoomData r in map.Rooms)
                        if (Same(edge(r), part.Line) && Shape.Together(r, middle) && Start(r) <= b + Tiny && End(r) >= a - Tiny && (Start(r) < a - Tiny || End(r) > b + Tiny)) (a, b, more) = (MathF.Min(a, Start(r)), MathF.Max(b, End(r)), true);
                }
                return a <= from + Tiny && b >= to - Tiny ? middle : null;
            }
            return part.AlongZ ? (Side(r => r.East), Side(r => r.X)) : (Side(r => r.North), Side(r => r.Z));
        }

        /// <summary>The room a breaker or switch hangs in, or a closet opens to.</summary>
        public static RoomData RoomOf(MapData map, WallPart part)
        {
            var (low, high) = Sides(map, part);
            if (Hangs(part.Kind)) return part.Flip ? high : low;
            return low ?? high;
        }

        /// <returns>Null when it fits, otherwise the reason in a few words.</returns>
        public static string Problem(MapData map, WallPart part)
        {
            var (low, high) = Sides(map, part);
            if (low == null && high == null) return Doors.IsEven(part) ? $"needs {Doors.WallOf(part.Style):0.0} m of straight wall" : TooShort(map, part) ? "doesn't fit: this wall is too short for a door. Use a passage or \"No wall\"" : "isn't on a wall, or too close to a corner";
            if (Shape.Together(low, high)) return "is in the middle of a room";
            float half = WidthOf(part) / 2f;
            // Behind it: either one room over the whole width, or no room at all.
            foreach (bool above in new[] { false, true })
            {
                if ((above ? high : low) != null) continue;
                float deep = part.Kind == WallKind.Closet ? ClosetDepth : 0.2f, wide = part.Kind == WallKind.Closet ? ClosetWidth / 2f : half;
                float a0 = part.At - wide, a1 = part.At + wide, l0 = above ? part.Line : part.Line - deep, l1 = above ? part.Line + deep : part.Line;
                bool taken = part.AlongZ ? AnyRoomIn(map, part.Floor, l0, a0, l1, a1) : AnyRoomIn(map, part.Floor, a0, l0, a1, l1);
                if (taken) return part.Kind == WallKind.Closet ? "needs an empty metre behind the wall" : "is partly in front of another room's wall";
            }
            if (part.Kind == WallKind.Closet && low != null && high != null) return "needs an empty metre behind the wall";
            if (part.Kind == WallKind.Passage && (low == null || high == null)) return "leads outside: use a door there";
            if (Doors.IsDouble(part) && (low == null || high == null)) return "leads outside: a double door only goes between two rooms";
            if (part.Kind == WallKind.Door && part.Floor != 0 && (low == null || high == null)) return part.Floor < 0 ? "leads into the earth" : "leads outside, high above the ground";
            if (part.Kind == WallKind.Window && part.Floor < 0 && (low == null || high == null)) return "looks out on earth: a basement has no windows";
            if (part.Kind == WallKind.Open && (low == null || high == null)) return "only works between two rooms";
            if (Hangs(part.Kind) && RoomOf(map, part) == null) return "hangs outside: press R to turn it";
            foreach (WallPart other in map.WallParts)
            {
                if (other.Id == part.Id) continue;
                // What hangs on a wall never takes a door or window away: it is the one that has to go elsewhere.
                if (Hangs(other.Kind) && (!Hangs(part.Kind) || part.Flip != other.Flip)) continue; // two that hang: on both sides of the wall
                if (TooClose(part, other)) return "is too close to another door or wall part";
            }
            return null;
        }

        /// <summary>A door in a wall where none can be, wherever it is put.</summary>
        private static bool TooShort(MapData map, WallPart part) => part.Kind == WallKind.Door
            && Shape.Runs(map).Exists(r => r.Room.Floor == part.Floor && r.AlongZ == part.AlongZ && Same(r.Line, part.Line) && part.At >= r.From && part.At <= r.To && r.To - r.From < WidthOf(part) + 2f * Half - Tiny);

        /// <summary>No wall of this room is long enough for a door.</summary>
        public static bool TooSmallForDoor(MapData map, RoomData room) => Shape.Runs(map, room).TrueForAll(r => r.To - r.From < WidthOf(WallKind.Door) + 2f * Half - Tiny);

        private static bool TooClose(WallPart a, WallPart b)
        {
            if (a.Floor != b.Floor || a.AlongZ != b.AlongZ || !Same(a.Line, b.Line)) return false;
            float need = a.Kind == WallKind.Closet && b.Kind == WallKind.Closet ? ClosetWidth : (WidthOf(a) + WidthOf(b)) / 2f + 0.1f;
            return MathF.Abs(a.At - b.At) < need - Tiny;
        }

        /// <summary>A door or window here would take the place of a switch or a breaker. The player may do that, but nothing does it by itself.</summary>
        public static bool TakesHung(MapData map, WallPart gap) => map.WallParts.Exists(p => Hangs(p.Kind) && TooClose(gap, p));

        /// <summary>How high a light switch hangs, and how low and high it can be put.</summary>
        public const float UsualSwitch = 1.25f, LeastSwitch = 0.3f, MostSwitch = 2.2f;
        public static float HeightOfSwitch(WallPart part) => part.Sill > 0f ? part.Sill : UsualSwitch;

        public const float LeastWide = MinRoom - 2f * Half, LeastHigh = 2f, MostHigh = 2.4f;
        /// <summary>Passages and missing walls: they lie between two rooms and can be made wider.</summary>
        public static bool CanWiden(WallKind kind) => kind is WallKind.Passage or WallKind.Open;
        /// <summary>The top of the hole for a door or passage.</summary>
        public static float HeightOf(WallPart part) => part.Kind == WallKind.Passage && part.Height > 0f ? part.Height : DoorHeight;

        /// <summary>The ground a closet takes behind its wall; null when this isn't one, or not one that fits.</summary>
        public static Area? ClosetArea(MapData map, WallPart part)
        {
            if (part.Kind != WallKind.Closet) return null;
            var (low, high) = Sides(map, part);
            if (low == null == (high == null)) return null;
            float l0 = low == null ? part.Line - ClosetDepth : part.Line, l1 = l0 + ClosetDepth, a0 = part.At - ClosetWidth / 2f, a1 = a0 + ClosetWidth;
            return part.AlongZ ? new Area(l0, a0, l1, a1) : new Area(a0, l0, a1, l1);
        }

        /// <summary>The wall between two rooms at this place: from where to where a passage in it can be. Null when there is only one room, or none.</summary>
        public static (float from, float to)? SharedAt(MapData map, int floor, bool alongZ, float line, float at)
        {
            List<Shape.Run> runs = Shape.Runs(map).FindAll(r => r.Room.Floor == floor && r.AlongZ == alongZ && Same(r.Line, line) && at >= r.From - Tiny && at <= r.To + Tiny);
            foreach (Shape.Run a in runs)
                foreach (Shape.Run b in runs)
                    if (a.Outward > 0 && b.Outward < 0 && MathF.Min(a.To, b.To) - MathF.Max(a.From, b.From) is var wide && wide >= LeastWide + 2f * Half - Tiny) return (MathF.Max(a.From, b.From) + Half, MathF.Min(a.To, b.To) - Half);
            return null;
        }

        /// <summary>Gives a passage or missing wall the width and place that are asked for, as far as the wall between the two rooms allows.</summary>
        /// <returns>False when there is no such wall.</returns>
        public static bool Fit(MapData map, WallPart part, float width, float at)
        {
            if (SharedAt(map, part.Floor, part.AlongZ, part.Line, part.At) is not var (from, to)) return false;
            float most = Math.Clamp(to - from, LeastWide, MaxRoom), wide = Math.Clamp(width, LeastWide, most);
            part.Width = part.Kind == WallKind.Passage && Same(wide, WidthOf(WallKind.Passage)) ? 0f : wide;
            part.At = most - wide < Tiny ? (from + to) / 2f : Math.Clamp(at, from + wide / 2f, to - wide / 2f);
            return true;
        }

        /// <summary>
        /// After rooms were moved, resized or removed: passages and missing walls that don't fit any more get another place or
        /// width on the wall that is left between the two rooms. Without such a wall they go.
        /// </summary>
        /// <returns>How many went.</returns>
        public static int Mend(MapData map)
        {
            int gone = 0;
            foreach (WallPart part in map.WallParts.Where(p => CanWiden(p.Kind)).ToList())
            {
                if (Sides(map, part) is { low: not null, high: not null } sides && !Shape.Together(sides.low, sides.high)) continue; // or it is only too close to a door
                float half = WidthOf(part) / 2f, was = part.At;
                bool fits = false;
                foreach (float off in new[] { 0f, -half * 0.5f, half * 0.5f, -half * 0.9f, half * 0.9f })
                {
                    part.At = was + off;
                    if (!Fit(map, part, half * 2f, was) || Problem(map, part) != null) continue;
                    fits = true;
                    break;
                }
                if (fits) continue;
                map.WallParts.Remove(part);
                gone++;
            }
            return gone;
        }

        /// <summary>The nearest wall to a point, with the part's middle on it; null when there is no wall within reach.</summary>
        /// <param name="width">For passages, missing walls and windows: the width it had; 0 is the usual one, and all of the wall for a missing one.</param>
        /// <param name="step">A quarter metre, so that a door can sit in the middle of a wall.</param>
        public static WallPart Nearest(MapData map, int floor, WallKind kind, float x, float z, float reach, string style = null, float width = 0f, float step = 0.25f)
        {
            WallPart best = null;
            float bestAway = reach;
            foreach (var (room, alongZ, line, _, from, to) in Shape.Runs(map))
                {
                    if (room.Floor != floor) continue;
                    float at = alongZ ? z : x, away = MathF.Abs((alongZ ? x : z) - line);
                    if (away >= bestAway || at < from || at > to) continue;
                    bestAway = away;
                    float free = (kind == WallKind.Window && width > 0f ? width : WidthOf(kind, style)) / 2f + Half + 0.02f;
                    at = to - from <= free * 2f ? (from + to) / 2f : Math.Clamp(Stepped(at, (from + to) / 2f, step), from + free, to - free);
                    best = new WallPart { Floor = floor, Kind = kind, Style = style, AlongZ = alongZ, Line = line, At = at, Flip = Hangs(kind) && (alongZ ? x : z) > line };
                    if (!CanWiden(kind)) continue;
                    // On the wall that the two rooms share.
                    float pointed = best.At, wide = width > 0f ? width : kind == WallKind.Open ? MaxRoom : WidthOf(kind);
                    best.At = alongZ ? z : x;
                    if (!Fit(map, best, wide, Stepped(best.At, SharedAt(map, floor, alongZ, line, best.At) is var (a, b) ? (a + b) / 2f : best.At, step))) best.At = pointed;
                }
            return best;
        }

        /// <summary>Whole steps over a wall, of which the middle of the wall is always one.</summary>
        private static float Stepped(float at, float middle, float step)
        {
            float whole = MathF.Round(middle / step) * step;
            return MathF.Abs(middle - whole) < 0.001f || step < 0.05f ? MathF.Round(at / step) * step : middle + MathF.Round((at - middle) / step) * step;
        }

        /// <summary>The side of a wall that is away from its room: -1 to the west or south, 1 to the east or north.</summary>
        public static int Outward(RoomData r, bool alongZ, float line) => Same(line, alongZ ? r.X : r.Z) ? -1 : 1;

        /// <summary>All four sides of a rectangle, also where its room goes on; see <see cref="Shape.Walls"/>.</summary>
        public static IEnumerable<(bool alongZ, float line, float from, float to)> EdgesOf(RoomData r)
        {
            yield return (true, r.X, r.Z, r.North);
            yield return (true, r.East, r.Z, r.North);
            yield return (false, r.Z, r.X, r.East);
            yield return (false, r.North, r.X, r.East);
        }

        // ── What the building is made of ────────────────────────────────────────

        public static List<Block> Blocks(MapData map)
        {
            var all = new List<Block>();
            foreach (int floor in Floors.Used(map))
            {
                List<Area> up = Stairs.From(map, floor).SelectMany(Stairs.Holes).ToList(), down = Stairs.HolesIn(map, floor);
                foreach (Block b in Blocks(Floors.On(map, floor), floor, down, up)) all.Add(floor == 0 ? b : b with { Y0 = b.Y0 + BaseOf(floor), Y1 = b.Y1 + BaseOf(floor), Floor = floor });
            }
            return all;
        }

        /// <summary>One floor, as if it was on the ground.</summary>
        /// <param name="down">What is cut out of its floor for stairs that come up, and "up" out of its ceiling.</param>
        private static List<Block> Blocks(MapData map, int floor, List<Area> down, List<Area> up)
        {
            var blocks = new List<Block>();
            var gaps = map.WallParts.Where(p => IsGap(p.Kind) && Problem(map, p) == null).OrderBy(p => p.At).ToList();
            foreach (RoomData room in map.Rooms)
            {
                foreach (Area a in Floors.Minus(Floors.AreaOf(room), down)) blocks.Add(new Block(a.X0, -0.1f, a.Z0, a.X1, 0f, a.Z1, room.Ground, BlockKind.Floor, Tint: room.GroundTint, Size: TextureSize.Of(room.GroundSize)));
                foreach (Area a in Floors.Minus(Floors.AreaOf(room), up)) blocks.Add(new Block(a.X0, Height, a.Z0, a.X1, Height + 0.1f, a.Z1, room.Ceiling ?? "", BlockKind.Ceiling, Tint: room.CeilingTint, Size: TextureSize.Of(room.CeilingSize)));
                List<RoomData> tiles = Shape.IsJoined(map, room) ? Shape.Tiles(map, room) : null;
                foreach (var (alongZ, line, from, to) in Shape.Walls(map, room))
                {
                    int outward = Outward(room, alongZ, line);
                    int side = alongZ ? outward < 0 ? 3 : 1 : outward < 0 ? 2 : 0;
                    string look = room.WallOn(side), tint = room.WallTintOn(side);
                    float size = room.WallSizeOn(side);
                    // Where the room goes around a corner, that corner is filled by the wall that runs east-west.
                    bool Around(float at) => tiles != null && !alongZ && tiles.Exists(t => t.Contains(at, line - 0.05f)) && tiles.Exists(t => t.Contains(at, line + 0.05f));
                    Strip(gaps, blocks, look, tint, size, alongZ, line, -outward, Around(from - 0.05f) ? from - Half : from, Around(to + 0.05f) ? to + Half : to, Height);

                    // The outer half, where no other room makes it.
                    // Upstairs it also covers the edge of the floor.
                    foreach (var (a, b) in OuterParts(map, room, alongZ, line, outward, from, to)) Strip(gaps, blocks, map.Shell ?? look, map.Shell == null ? tint : null, map.Shell == null ? size : TextureSize.Of(map.ShellSize), alongZ, line, outward, a, b, Height + 0.1f, floor > 0 ? -0.1f : 0f);
                }
            }
            foreach (WallPart closet in gaps) if (closet.Kind == WallKind.Closet) InsideCloset(map, closet, gaps, blocks);
            return blocks;
        }

        /// <summary>
        /// The walls and floor in a closet: as its room has them, with the look and the colour of the wall it is in, or its own.
        /// With an own look it only has its own colour, so that one without a colour is possible in a coloured room too.
        /// </summary>
        public static (string Wall, string WallTint, string Ground, string GroundTint) InsideOf(MapData map, WallPart closet)
        {
            var (low, high) = Sides(map, closet);
            int side = closet.AlongZ ? low == null ? 3 : 1 : low == null ? 2 : 0;
            RoomData room = low ?? high ?? NoRoom;
            return (closet.InWall ?? room.WallOn(side), closet.InWallTint ?? (closet.InWall == null ? room.WallTintOn(side) : null),
                closet.InGround ?? room.Ground, closet.InGroundTint ?? (closet.InGround == null ? room.GroundTint : null));
        }
        private static readonly RoomData NoRoom = new();

        /// <summary>How big the patterns in a closet are, by the same rule: with an own look they only have their own size.</summary>
        public static (float wall, float ground) SizesIn(MapData map, WallPart closet)
        {
            var (low, high) = Sides(map, closet);
            int side = closet.AlongZ ? low == null ? 3 : 1 : low == null ? 2 : 0;
            RoomData room = low ?? high ?? NoRoom;
            return (closet.InWallSize > 0f ? closet.InWallSize : closet.InWall == null ? room.WallSizeOn(side) : 1f,
                closet.InGroundSize > 0f ? closet.InGroundSize : closet.InGround == null ? TextureSize.Of(room.GroundSize) : 1f);
        }

        /// <summary>
        /// What is behind the doors of a closet looks as the room it belongs to. The game's model is only the doors in their frame,
        /// so without this one stands on the ground outside, between the outer walls of the house.
        /// </summary>
        private static void InsideCloset(MapData map, WallPart closet, List<WallPart> gaps, List<Block> blocks)
        {
            const float thick = 0.04f, cover = 0.01f, beside = 0.56f, least = 0.68f;
            var (low, high) = Sides(map, closet);
            int outward = low == null ? -1 : 1;
            RoomData room = low ?? high;
            var (look, wallTint, ground, groundTint) = InsideOf(map, closet);
            var (wallSize, groundSize) = SizesIn(map, closet);
            // A doorway close beside it stays free.
            float Side(int way)
            {
                float side = ClosetWidth / 2f;
                foreach (WallPart gap in gaps)
                    if (gap != closet && gap.Kind != WallKind.Closet && gap.AlongZ == closet.AlongZ && Same(gap.Line, closet.Line) && (gap.At - closet.At) * way is > 0f and var away)
                        side = MathF.Min(side, MathF.Max(least, away - (gap.Kind == WallKind.Window ? WidthOf(gap) / 2f : MathF.Max(beside, WidthOf(gap) / 2f))));
                return side;
            }
            float left = -Side(-1), right = Side(1), door = WidthOf(closet) / 2f;
            void Part(float a, float b, float near, float far, float y0, float y1, string with, string tint, BlockKind kind)
            {
                if (b - a < Tiny) return;
                float l0 = MathF.Min(closet.Line + outward * near, closet.Line + outward * far), l1 = MathF.Max(closet.Line + outward * near, closet.Line + outward * far);
                (a, b) = (closet.At + a, closet.At + b);
                float size = kind switch { BlockKind.Wall => wallSize, BlockKind.Floor => groundSize, _ => TextureSize.Of(room.CeilingSize) };
                blocks.Add(closet.AlongZ ? new Block(l0, y0, a, l1, y1, b, with, kind, Tint: tint, Size: size) : new Block(a, y0, l0, b, y1, l1, with, kind, Tint: tint, Size: size));
            }
            Part(left, right, 0f, ClosetDepth, -0.1f, 0f, ground, groundTint, BlockKind.Floor);
            Part(left, right, Half, ClosetDepth, Height, Height + 0.08f, room.Ceiling ?? "", room.CeilingTint, BlockKind.Ceiling);
            Part(left, right, ClosetDepth - thick, ClosetDepth, 0f, Height, look, wallTint, BlockKind.Wall);
            Part(left, left + thick, Half + cover, ClosetDepth - thick, 0f, Height, look, wallTint, BlockKind.Wall);
            Part(right - thick, right, Half + cover, ClosetDepth - thick, 0f, Height, look, wallTint, BlockKind.Wall);
            // Over the back of the wall with the doors, which has the look of the outside.
            Part(left, -door, Half, Half + cover, 0f, Height, look, wallTint, BlockKind.Wall);
            Part(door, right, Half, Half + cover, 0f, Height, look, wallTint, BlockKind.Wall);
            Part(-door, door, Half, Half + cover, DoorHeight, Height, look, wallTint, BlockKind.Wall);
        }

        private static IEnumerable<(float from, float to)> OuterParts(MapData map, RoomData room, bool alongZ, float line, int outward, float from, float to)
        {
            foreach (var (start, end) in Free(map.Rooms.FindAll(r => r.Floor == room.Floor), alongZ, line, outward, from, to))
            {
                float a = start, b = end;
                // Walls that run east-west also fill the corners. A wall that runs north-south would do it twice.
                if (!alongZ)
                {
                    float z0 = outward < 0 ? line - Half : line, z1 = z0 + Half;
                    if (!AnyRoomIn(map, room.Floor, a - Half, z0, a, z1)) a -= Half;
                    if (!AnyRoomIn(map, room.Floor, b, z0, b + Half, z1)) b += Half;
                }
                yield return (a, b);
            }
        }

        /// <summary>All pieces of wall with nothing behind them. Outward: -1 is to the west or south, 1 to the east or north.</summary>
        public static IEnumerable<(int floor, bool alongZ, float line, int outward, float from, float to)> OuterWalls(MapData map)
        {
            foreach (var (room, alongZ, line, outward, from, to) in OuterWallsOf(map)) yield return (room.Floor, alongZ, line, outward, from, to);
        }

        /// <summary>The same with the rooms they belong to.</summary>
        /// <param name="floor">Null: all floors.</param>
        public static IEnumerable<(RoomData room, bool alongZ, float line, int outward, float from, float to)> OuterWallsOf(MapData map, int? floor = null)
        {
            foreach (RoomData room in map.Rooms)
            {
                if (floor is { } only && room.Floor != only) continue;
                foreach (var (alongZ, line, from, to) in Shape.Walls(map, room))
                {
                    int outward = Outward(room, alongZ, line);
                    foreach (var (a, b) in OuterParts(map, room, alongZ, line, outward, from, to)) yield return (room, alongZ, line, outward, a, b);
                }
            }
        }

        /// <summary>The parts of a wall's line without one of these rooms on the outer side.</summary>
        internal static List<(float from, float to)> Free(List<RoomData> rooms, bool alongZ, float line, int outward, float from, float to)
        {
            var free = new List<(float from, float to)> { (from, to) };
            foreach (RoomData other in rooms)
            {
                float edge = alongZ ? (outward > 0 ? other.X : other.East) : (outward > 0 ? other.Z : other.North);
                if (!Same(edge, line)) continue;
                float a = alongZ ? other.Z : other.X, b = alongZ ? other.North : other.East;
                free = free.SelectMany(f => new[] { (f.from, MathF.Min(f.to, a)), (MathF.Max(f.from, b), f.to) }.Where(p => p.Item2 - p.Item1 > Tiny)
                    .Select(p => (from: p.Item1, to: p.Item2)).Distinct()).ToList();
            }
            return free;
        }

        /// <summary>Half a wall's thickness on one side of the line, with its doors cut out.</summary>
        private static void Strip(List<WallPart> gaps, List<Block> blocks, string look, string tint, float size, bool alongZ, float line, int side, float from, float to, float height, float low = 0f)
        {
            float l0 = side < 0 ? line - Half : line, l1 = l0 + Half, at = from;
            foreach (WallPart gap in gaps)
            {
                if (gap.AlongZ != alongZ || !Same(gap.Line, line)) continue;
                // Of a hole that goes on in the next piece of wall only the part that is in this one.
                float a = MathF.Max(from, gap.At - WidthOf(gap) / 2f), b = MathF.Min(to, gap.At + WidthOf(gap) / 2f);
                if (b - a < Tiny) continue;
                Part(at, a, low);
                if (gap.Kind == WallKind.Window)
                    foreach (var (a0, b0, under, over) in Windows.Holes(gap))
                    {
                        float a1 = MathF.Max(a, gap.At + a0), b1 = MathF.Min(b, gap.At + b0);
                        if (b1 - a1 < Tiny) continue;
                        Part(a1, b1, low, under);
                        Part(a1, b1, over);
                    }
                else if (gap.Kind != WallKind.Open) Part(a, b, HeightOf(gap));
                at = b;
            }
            Part(at, to, low);

            void Part(float a, float b, float bottom, float top = 0f) => Box(a, b, bottom, top > 0f ? top : height, l0, l1, look);

            void Box(float a, float b, float bottom, float top, float from2, float to2, string look2)
            {
                if (b - a < Tiny) return;
                blocks.Add(alongZ ? new Block(from2, bottom, a, to2, top, b, look2, BlockKind.Wall, Tint: tint, Size: size) : new Block(a, bottom, from2, b, top, to2, look2, BlockKind.Wall, Tint: tint, Size: size));
            }
        }

        // ── Moving rooms ────────────────────────────────────────────────────────

        internal static List<WallPart> PartsOf(MapData map, List<RoomData> tiles) => map.WallParts.Where(p => { var (a, b) = Sides(map, p); return tiles.Contains(a) || tiles.Contains(b); }).ToList();

        /// <summary>What goes along with a room: all in it, and what is against the outside of its walls.</summary>
        internal static List<ItemData> ItemsOf(MapData map, List<RoomData> tiles)
        {
            List<ItemData> items = map.Items.Where(o => tiles.Exists(t => IsIn(map, t, o))).ToList();
            items.AddRange(Placing.OnOutsideOf(map, tiles));
            return items;
        }

        /// <summary>A room takes its items and the parts on its walls along.</summary>
        public static void MoveRoom(MapData map, RoomData room, float dx, float dz)
        {
            List<RoomData> tiles = Shape.Tiles(map, room);
            var parts = PartsOf(map, tiles);
            foreach (ItemData o in ItemsOf(map, tiles)) (o.X, o.Z) = (o.X + dx, o.Z + dz);
            foreach (WallPart p in parts) (p.X, p.Z) = (p.X + dx, p.Z + dz);
            foreach (RoomData t in tiles) (t.X, t.Z) = (t.X + dx, t.Z + dz);
        }

        /// <summary>Brings a room with its south-west corner to a place, in steps and against the rooms beside it: see <see cref="RoomEdges"/>.</summary>
        public static void PlaceRoom(MapData map, RoomData room, float x, float z, RoomStep how, int only = 0)
        {
            List<RoomData> tiles = Shape.Tiles(map, room);
            var (dx, dz) = RoomEdges.Move(map, tiles, x + tiles[0].X - room.X, z + tiles[0].Z - room.Z, how, only);
            MoveRoom(map, room, dx, dz);
        }

        /// <summary>A quarter turn with everything in it and on its walls. Its middle stays; a room on whole steps of half a metre stays on those.</summary>
        public static void TurnRoom(MapData map, RoomData room)
        {
            List<RoomData> tiles = Shape.Tiles(map, room);
            var parts = PartsOf(map, tiles);
            var items = ItemsOf(map, tiles);
            Area all = Shape.Around(tiles);
            float wide = all.X1 - all.X0, deep = all.Z1 - all.Z0, oldX = all.X0, oldZ = all.Z0;
            float x0 = (all.X0 + all.X1) / 2f - deep / 2f, z0 = (all.Z0 + all.Z1) / 2f - wide / 2f;
            if (tiles.TrueForAll(t => OnGrid(t.X) && OnGrid(t.Z) && OnGrid(t.Width) && OnGrid(t.Depth))) (x0, z0) = (Snapped(x0), Snapped(z0));
            (float, float) To(float x, float z) => (x0 + z - oldZ, z0 + wide - (x - oldX));
            foreach (ItemData o in items) ((o.X, o.Z), o.Angle) = (To(o.X, o.Z), Degrees(o.Angle + 90f));
            foreach (WallPart p in parts)
            {
                bool inner = Sides(map, p) is { low: not null, high: not null };
                (p.X, p.Z) = To(p.X, p.Z);
                p.AlongZ = !p.AlongZ;
                // East becomes south: for a breaker or switch that is the other side of its line. An inside door turns the other way there.
                if (Hangs(p.Kind) ? !p.AlongZ : p.AlongZ && inner) p.Flip = !p.Flip;
            }
            foreach (RoomData t in tiles)
            {
                // Its south-east corner becomes the south-west one.
                var (x, z) = To(t.East, t.Z);
                (t.X, t.Z, t.Width, t.Depth) = (x, z, t.Depth, t.Width);
                if (t.Sides is { } s) t.Sides = new[] { s[3], s[0], s[1], s[2] };
                if (t.SideTints is { } c) t.SideTints = new[] { c[3], c[0], c[1], c[2] };
                if (t.SideSizes is { } big) t.SideSizes = new[] { big[3], big[0], big[1], big[2] };
            }
        }

        /// <summary>Pulls sides of a room (-1: west or south, 1: east or north, 0: not) to a place; doors stay on the wall that moves.</summary>
        /// <param name="how">In which steps; without it whole ones.</param>
        public static void ResizeRoom(MapData map, RoomData room, int edgeX, int edgeZ, float x, float z, RoomStep? how = null)
        {
            var (x0, z0, x1, z1) = RoomEdges.Place(map, room, room.Floor, new Area(edgeX < 0 ? x : room.X, edgeZ < 0 ? z : room.Z, edgeX > 0 ? x : room.East, edgeZ > 0 ? z : room.North),
                edgeX < 0, edgeX > 0, edgeZ < 0, edgeZ > 0, how ?? RoomStep.Grid);
            var parts = PartsOf(map, new List<RoomData> { room });
            if (edgeX < 0) x0 = Math.Clamp(x0, x1 - MaxRoom, x1 - MinRoom);
            if (edgeX > 0) x1 = Math.Clamp(x1, x0 + MinRoom, x0 + MaxRoom);
            if (edgeZ < 0) z0 = Math.Clamp(z0, z1 - MaxRoom, z1 - MinRoom);
            if (edgeZ > 0) z1 = Math.Clamp(z1, z0 + MinRoom, z0 + MaxRoom);
            foreach (WallPart p in parts)
                if (p.AlongZ) p.X = MathF.Abs(p.X - room.X) < Tiny ? x0 : x1;
                else p.Z = MathF.Abs(p.Z - room.Z) < Tiny ? z0 : z1;
            (room.X, room.Z, room.Width, room.Depth) = (x0, z0, x1 - x0, z1 - z0);
        }

        // ── Outside ─────────────────────────────────────────────────────────────

        /// <summary>
        /// All ground that isn't house, in rectangles that don't overlap. The game only notices that a player left the house
        /// when they walk into the outside area, so there may be no hole in it.
        /// </summary>
        /// <param name="kept">Ground that is outside area already: around the truck.</param>
        public static List<Area> OutsideAreas(MapData map, IEnumerable<Area> kept)
        {
            var taken = kept.ToList();
            foreach (RoomData r in map.Rooms) if (r.Floor == 0) taken.Add(new Area(r.X - Half, r.Z - Half, r.East + Half, r.North + Half));
            foreach (WallPart part in map.WallParts) if (part.Floor == 0 && ClosetArea(map, part) is { } behind) taken.Add(behind);
            // Edges that differ by a rounding are one: a strip of nothing between them would become an area too.
            float[] Cuts(float from, float to, IEnumerable<float> at)
            {
                var cuts = new List<float> { from };
                foreach (float v in at.Where(v => v > from && v < to).OrderBy(v => v)) if (v - cuts[^1] > 0.005f) cuts.Add(v);
                if (to - cuts[^1] > 0.005f) cuts.Add(to); else cuts[^1] = to;
                return cuts.ToArray();
            }
            float[] xs = Cuts(Ground.X0, Ground.X1, taken.SelectMany(t => new[] { t.X0, t.X1 })), zs = Cuts(Ground.Z0, Ground.Z1, taken.SelectMany(t => new[] { t.Z0, t.Z1 }));
            var areas = new List<Area>();
            for (int i = 0; i + 1 < xs.Length; i++)
            {
                float x = (xs[i] + xs[i + 1]) / 2f, start = float.NaN;
                for (int j = 0; j < zs.Length; j++)
                {
                    float z = j + 1 < zs.Length ? (zs[j] + zs[j + 1]) / 2f : 0f;
                    bool open = j + 1 < zs.Length && !taken.Any(t => x > t.X0 && x < t.X1 && z > t.Z0 && z < t.Z1);
                    if (open && float.IsNaN(start)) start = zs[j];
                    if (open || float.IsNaN(start)) continue;
                    // The same strip as just west of it: make that one wider.
                    int west = areas.FindIndex(a => a.X1 == xs[i] && a.Z0 == start && a.Z1 == zs[j]);
                    if (west >= 0) areas[west] = areas[west] with { X1 = xs[i + 1] };
                    else areas.Add(new Area(xs[i], start, xs[i + 1], zs[j]));
                    start = float.NaN;
                }
            }
            return areas;
        }

        // ── Things the maker doesn't have to place ──────────────────────────────

        public const float LampEvery = 6.5f;

        /// <summary>A place for a lamp, and how big the part of the ceiling is that it is for.</summary>
        public readonly record struct LampSpot(float X, float Z, float Width, float Depth);

        public static List<(float x, float z)> Lamps(MapData map, RoomData room) => LampSpots(map, room).ConvertAll(l => (l.X, l.Z));

        /// <summary>One lamp for about every six metres, or as many as was chosen, evenly over the ceiling.</summary>
        public static List<LampSpot> LampSpots(RoomData room)
        {
            if (room.Lamps is { } wanted) return Spread(room, wanted);
            int nx = Math.Max(1, (int)MathF.Ceiling(room.Width / LampEvery)), nz = Math.Max(1, (int)MathF.Ceiling(room.Depth / LampEvery));
            var lamps = new List<LampSpot>();
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                    lamps.Add(new LampSpot(room.X + room.Width * (i + 0.5f) / nx, room.Z + room.Depth * (j + 0.5f) / nz, room.Width / nx, room.Depth / nz));
            return lamps;
        }

        /// <summary>The same, but none of them over a staircase: where the ceiling has a hole they go to the nearest place beside it.</summary>
        public static List<LampSpot> LampSpots(MapData map, RoomData room)
        {
            List<LampSpot> lamps = LampSpots(room);
            List<Area> holes = null;
            foreach (ItemData item in map.Items) if (item.Floor == room.Floor && Stairs.Is(item)) (holes ??= new List<Area>()).AddRange(Stairs.Holes(item));
            if (holes == null) return lamps;
            const float margin = 0.35f;
            bool Free(float x, float z) => x > room.X + margin && x < room.East - margin && z > room.Z + margin && z < room.North - margin
                && !holes.Exists(h => x > h.X0 - margin && x < h.X1 + margin && z > h.Z0 - margin && z < h.Z1 + margin);
            for (int n = 0; n < lamps.Count; n++)
            {
                LampSpot l = lamps[n];
                if (Free(l.X, l.Z)) continue;
                var best = (away: float.MaxValue, x: l.X, z: l.Z);
                for (float x = room.X + 0.5f; x < room.East - 0.4f; x += 0.25f)
                    for (float z = room.Z + 0.5f; z < room.North - 0.4f; z += 0.25f)
                        if (MathF.Abs(x - l.X) + MathF.Abs(z - l.Z) is var away && away < best.away && Free(x, z)) best = (away, x, z);
                lamps[n] = l with { X = best.x, Z = best.z };
            }
            return lamps;
        }

        /// <summary>In rows along the longest side, with the parts as square as they can be.</summary>
        private static List<LampSpot> Spread(RoomData room, int count)
        {
            var lamps = new List<LampSpot>();
            if (count <= 0) return lamps;
            bool alongX = room.Width >= room.Depth;
            float along = alongX ? room.Width : room.Depth, across = alongX ? room.Depth : room.Width;
            // Rows with one lamp more than others look less neat.
            int rows = Enumerable.Range(1, count).MinBy(r => MathF.Max(along / ((count + r - 1) / r), across / r) * (count % r == 0 ? 1f : 1.2f));
            for (int row = 0; row < rows; row++)
            {
                int here = count / rows + (row < count % rows ? 1 : 0);
                for (int n = 0; n < here; n++)
                {
                    float a = along * (n + 0.5f) / here, b = across * (row + 0.5f) / rows;
                    lamps.Add(alongX ? new LampSpot(room.X + a, room.Z + b, along / here, across / rows) : new LampSpot(room.X + b, room.Z + a, across / rows, along / here));
                }
            }
            return lamps;
        }

        /// <summary>Where the plate of a placed switch or breaker is, just off the wall.</summary>
        public static WallSpot SpotOf(WallPart part)
        {
            float off = (Half + 0.01f) * (part.Flip ? 1f : -1f);
            return part.AlongZ ? new WallSpot(part.X + off, part.Z, part.Flip ? 1 : 3) : new WallSpot(part.X, part.Z + off, part.Flip ? 0 : 2);
        }

        /// <summary>The wall parts that fit.</summary>
        public static List<WallPart> GoodParts(MapData map) => map.WallParts.Where(p => Problem(map, p) == null).ToList();

        /// <summary>Beside the room's first door, where a hand would look for it, and not behind a cupboard.</summary>
        /// <param name="parts">What <see cref="GoodParts"/> says, when that is known already.</param>
        public static WallSpot Switch(MapData map, RoomData room, List<WallPart> parts = null)
        {
            // For every room again in each frame in which furniture is moved: so no lists of what isn't needed.
            parts ??= GoodParts(map);
            List<RoomData> tiles = Shape.Tiles(map, room);
            List<Shape.Run> walls = Shape.Runs(map, room);
            List<ItemData> covers = null;
            WallSpot? hidden = null;
            for (int kind = 0; kind < 2; kind++)
                foreach (WallPart door in parts)
                {
                    if (door.Floor != room.Floor || door.Kind != (kind == 0 ? WallKind.Door : WallKind.Passage)) continue;
                    var (low, high) = Sides(map, door);
                    bool mine = low != null && tiles.Contains(low);
                    if (!mine && (high == null || !tiles.Contains(high))) continue;
                    float beside = WidthOf(door) / 2f + 0.35f;
                    int outward = mine ? 1 : -1;
                    if (Free(door.AlongZ, door.Line, outward, door.At + beside) is { } right) return right;
                    if (Free(door.AlongZ, door.Line, outward, door.At - beside) is { } left) return left;
                }
            foreach (Shape.Run w in walls)
                for (float at = w.From + 0.4f; at < w.To - 0.3f; at += 0.4f)
                    if (Free(w.AlongZ, w.Line, w.Outward, at) is { } spot) return spot;
            if (hidden is { } behind) return behind;
            Shape.Run any = walls.OrderByDescending(w => w.AlongZ && w.Outward < 0).First();
            float middle = (any.From + any.To) / 2f, inside = any.Line - any.Outward * (Half + 0.01f);
            return any.AlongZ ? new WallSpot(inside, middle, any.Outward < 0 ? 1 : 3) : new WallSpot(middle, inside, any.Outward < 0 ? 0 : 2);

            // The place when nothing is before it; the first one that is only covered by furniture is kept in "hidden".
            WallSpot? Free(bool alongZ, float line, int outward, float at)
            {
                bool on = false;
                foreach (Shape.Run w in walls) if (w.AlongZ == alongZ && w.Outward == outward && Same(w.Line, line) && at >= w.From + 0.25f && at <= w.To - 0.25f) { on = true; break; }
                if (!on) return null;
                foreach (WallPart p in parts) if (p.Floor == room.Floor && p.AlongZ == alongZ && Same(p.Line, line) && MathF.Abs(p.At - at) < WidthOf(p) / 2f + 0.15f) return null;
                bool low = outward < 0;
                float l = low ? line + Half + 0.01f : line - Half - 0.01f;
                WallSpot spot = alongZ ? new WallSpot(l, at, low ? 1 : 3) : new WallSpot(at, l, low ? 0 : 2);
                if (covers == null)
                {
                    covers = new List<ItemData>();
                    foreach (ItemData i in map.Items)
                    {
                        if (i.Y >= 1.4f || Barrier.IsBox(i)) continue;
                        bool inside = false;
                        foreach (RoomData tile in tiles) if (tile.Contains(i)) { inside = true; break; }
                        if (inside && i.Y + SizeOf(i).height > 1.1f) covers.Add(i);
                    }
                }
                foreach (ItemData i in covers) if (Covers(i, spot.X, spot.Z, 0.08f)) { hidden ??= spot; return null; }
                return spot;
            }
        }

        /// <summary>What the summoning circle and its candles need around their middle.</summary>
        public const float CircleRadius = 1.2f;

        /// <summary>The place with the most free floor around it; "free" is how far it is to the nearest wall or furniture.</summary>
        public static (float x, float z, float free, int floor) RoomiestSpot(MapData map)
        {
            var best = (x: West, z: South, free: 0f, floor: 0);
            foreach (RoomData room in map.Rooms)
                for (float x = room.X + 0.5f; x < room.East - 0.4f; x += 0.1f)
                    for (float z = room.Z + 0.5f; z < room.North - 0.4f; z += 0.1f)
                    {
                        float free = FreeAt(map, x, z, room.Floor, room, best.free);
                        if (free > best.free + 0.001f) best = (x, z, free, room.Floor);
                    }
            return best;
        }

        /// <summary>How far it is to the nearest wall or furniture. Stops looking when it is less than "enough".</summary>
        public static float FreeAt(MapData map, float x, float z, int floor, RoomData room = null, float enough = 0f)
        {
            room ??= RoomAt(map, x, z, floor);
            if (room == null) return 0f;
            float free = Shape.FromWalls(map, room, x, z) - Half;
            foreach (ItemData item in map.Items)
            {
                if (free <= enough) break;
                if (item.Y < 0.5f && Floors.IsOn(item, floor)) free = MathF.Min(free, Away(item, x, z));
            }
            return MathF.Max(0f, free);
        }

        /// <summary>The place in one room with the most free floor around it.</summary>
        public static (float x, float z) FreeSpot(MapData map, RoomData room)
        {
            var alone = new MapData();
            alone.Rooms.AddRange(Shape.Tiles(map, room));
            alone.Items.AddRange(map.Items);
            var (x, z, free, _) = RoomiestSpot(alone);
            return free > 0f ? (x, z) : (room.MiddleX, room.MiddleZ);
        }

        /// <summary>Open places on the floor, spread over the rooms, for the cursed items.</summary>
        /// <param name="circle">The place of the summoning circle, which stays free.</param>
        public static List<(float x, float z, int floor)> OpenSpots(MapData map, int count, (float x, float z, float free, int floor) circle)
        {
            var perRoom = new List<Queue<(float x, float z, int floor)>>();
            foreach (RoomData room in map.Rooms)
            {
                var open = new List<(float x, float z, int floor)>();
                for (float x = room.X + 0.6f; x <= room.East - 0.55f; x += 0.4f)
                    for (float z = room.Z + 0.6f; z <= room.North - 0.55f; z += 0.4f)
                    {
                        if (map.Items.Any(i => i.Y < 0.5f && Floors.IsOn(i, room.Floor) && Covers(i, x, z, 0.25f))) continue;
                        if (circle.floor == room.Floor && MathF.Abs(circle.x - x) < CircleRadius && MathF.Abs(circle.z - z) < CircleRadius) continue;
                        if (map.WallParts.Any(p => p.Floor == room.Floor && IsGap(p.Kind) && MathF.Abs(p.X - x) < 1f && MathF.Abs(p.Z - z) < 1f)) continue;
                        open.Add((x, z, room.Floor));
                    }
                // Along the walls first: nobody wants to trip over a music box in the middle of the room.
                perRoom.Add(new Queue<(float x, float z, int floor)>(open.OrderBy(p => Shape.FromWalls(map, room, p.x, p.z))));
            }
            var spots = new List<(float x, float z, int floor)>();
            while (spots.Count < count && perRoom.Any(q => q.Count > 0))
                foreach (var queue in perRoom)
                    while (queue.Count > 0)
                    {
                        var p = queue.Dequeue();
                        if (spots.Any(s => s.floor == p.floor && MathF.Abs(s.x - p.x) < 0.7f && MathF.Abs(s.z - p.z) < 0.7f)) continue;
                        spots.Add(p);
                        break;
                    }
            int own = spots.Count;
            for (int i = own; i < count; i++) // a full house: use places twice
                spots.Add(own > 0 ? spots[i % own] : map.Rooms.Count > 0 ? (map.Rooms[0].MiddleX, map.Rooms[0].MiddleZ, map.Rooms[0].Floor) : (West, South, 0));
            return spots.Take(count).ToList();
        }

        // ── Items ───────────────────────────────────────────────────────────────

        /// <summary>An angle from 0 up to 360.</summary>
        public static float Degrees(float angle)
        {
            float a = angle % 360f;
            if (a < 0f) a += 360f;
            return a >= 360f ? 0f : a;
        }

        /// <summary>How big an item is before it's turned.</summary>
        public static (float width, float height, float depth) SizeOf(ItemData item) => item.Box is { } box ? (box[0], box[1], box[2]) :
            Catalog.Get(item.Asset) is { } asset ? (asset.Width * item.Size, asset.Height * item.Size, asset.Depth * item.Size) : (0.5f, 0.5f, 0.5f);

        /// <summary>The space it takes from west to east and from south to north, the way it is turned.</summary>
        public static (float width, float depth) Footprint(ItemData item)
        {
            var (w, _, d) = SizeOf(item);
            var (sin, cos) = MathF.SinCos(item.Angle * MathF.PI / 180f);
            (sin, cos) = (MathF.Abs(sin), MathF.Abs(cos));
            return (w * cos + d * sin, w * sin + d * cos);
        }

        /// <summary>A place as seen from the item: its own right and forward. For a mirrored item right is where it would be if it wasn't mirrored.</summary>
        public static (float right, float forward) Own(ItemData item, float x, float z)
        {
            var (right, forward) = Along(item, x, z);
            return (item.Mirror ? -right : right, forward);
        }

        /// <summary>As <see cref="Own"/>, but the same for mirrored items: for sizes and distances.</summary>
        public static (float right, float forward) Along(ItemData item, float x, float z)
        {
            var (sin, cos) = MathF.SinCos(item.Angle * MathF.PI / 180f);
            float dx = x - item.X, dz = z - item.Z;
            return (dx * cos - dz * sin, dx * sin + dz * cos);
        }

        /// <summary>How far a place on the floor is from the item; 0 on or under it.</summary>
        public static float Away(ItemData item, float x, float z)
        {
            if (Stairs.Is(item)) return Stairs.Away(item, x, z);
            var (w, _, d) = SizeOf(item);
            var (right, forward) = Own(item, x, z);
            float dx = MathF.Max(0f, MathF.Abs(right) - w / 2f), dz = MathF.Max(0f, MathF.Abs(forward) - d / 2f);
            return MathF.Sqrt(dx * dx + dz * dz);
        }

        public static bool Covers(ItemData item, float x, float z, float extra = 0f)
        {
            if (Stairs.Is(item)) return Stairs.Away(item, x, z) <= extra;
            var (w, _, d) = SizeOf(item);
            var (right, forward) = Own(item, x, z);
            return MathF.Abs(right) <= w / 2f + extra && MathF.Abs(forward) <= d / 2f + extra;
        }
    }
}
