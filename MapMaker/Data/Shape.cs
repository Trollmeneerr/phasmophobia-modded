using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// Rooms of more than one rectangle, such as an L or a U. Every rectangle stays a <see cref="RoomData"/> with its own
    /// place and size; the others name the first one in <see cref="RoomData.PartOf"/>. Between them there is no wall, and
    /// the game sees them as one room with one name, one look and one light switch.
    /// </summary>
    public static class Shape
    {
        /// <summary>Rectangles have to share at least this much of a wall, or nobody could walk from one to the other: the walls beside it take 0.2 of it.</summary>
        public const float LeastShared = Layout.MinRoom;
        private const float Tiny = 0.01f;

        public static bool Together(RoomData a, RoomData b) =>
            a == b || a != null && b != null && (a.PartOf != 0 || b.PartOf != 0) && KeyOf(a) == KeyOf(b);

        public static int KeyOf(RoomData room) => room.PartOf != 0 ? room.PartOf : room.Id;

        /// <summary>The rectangle that stands for the whole room.</summary>
        public static RoomData Main(MapData map, RoomData room) => room == null || room.PartOf == 0 ? room : map.Rooms.Find(r => r.Id == room.PartOf) ?? room;

        public static IEnumerable<RoomData> Mains(MapData map) => map.Rooms.Where(r => r.PartOf == 0);

        public static bool IsJoined(MapData map, RoomData room) => room.PartOf != 0 || map.Rooms.Exists(r => r.PartOf != 0 && r.PartOf == room.Id);

        /// <summary>All rectangles of the room, the main one first.</summary>
        public static List<RoomData> Tiles(MapData map, RoomData room)
        {
            RoomData main = Main(map, room);
            var tiles = new List<RoomData> { main };
            foreach (RoomData r in map.Rooms) if (r != main && Together(r, main)) tiles.Add(r);
            return tiles;
        }

        /// <summary>The whole room, from corner to corner.</summary>
        public static Area Around(IReadOnlyCollection<RoomData> tiles) => new(tiles.Min(r => r.X), tiles.Min(r => r.Z), tiles.Max(r => r.East), tiles.Max(r => r.North));

        /// <summary>How long the wall is that two rectangles share; 0 when they don't touch, or are on different floors.</summary>
        public static float Shared(RoomData a, RoomData b)
        {
            if (a.Floor != b.Floor) return 0f;
            bool Same(float p, float q) => MathF.Abs(p - q) < Tiny;
            float alongZ = MathF.Min(a.North, b.North) - MathF.Max(a.Z, b.Z), alongX = MathF.Min(a.East, b.East) - MathF.Max(a.X, b.X);
            if (Same(a.East, b.X) || Same(b.East, a.X)) return MathF.Max(0f, alongZ);
            return Same(a.North, b.Z) || Same(b.North, a.Z) ? MathF.Max(0f, alongX) : 0f;
        }

        /// <summary>Why these two can't be one room, or null.</summary>
        public static string CantJoin(MapData map, RoomData a, RoomData b) =>
            Together(a, b) ? "They are one room already"
            : Tiles(map, a).Any(p => Tiles(map, b).Any(q => Shared(p, q) >= LeastShared - Tiny)) ? null
            : $"Only rooms that share at least {LeastShared:0.#} m of wall can be one room";

        /// <summary>Makes one room of two. It gets the name and look of the first.</summary>
        public static void Join(MapData map, RoomData room, RoomData other)
        {
            RoomData main = Main(map, room);
            foreach (RoomData tile in Tiles(map, other)) { tile.PartOf = main.Id; Share(main, tile); }
            Tidy(map);
        }

        /// <summary>A rectangle becomes a room of its own again.</summary>
        public static void Split(MapData map, RoomData tile)
        {
            var rest = Tiles(map, tile).Where(r => r != tile).ToList();
            if (rest.Count == 0) return;
            tile.PartOf = 0;
            foreach (RoomData r in rest) r.PartOf = r == rest[0] ? 0 : rest[0].Id;
            tile.Name = Presets.FreeName(map, tile.Name);
            Tidy(map);
        }

        /// <summary>
        /// After every change: rectangles that don't touch their room any more become rooms of their own, and wall parts
        /// that are in the middle of a room now go.
        /// </summary>
        /// <returns>How many rooms came apart.</returns>
        public static int Tidy(MapData map)
        {
            if (map.Rooms.All(r => r.PartOf == 0)) return 0;
            int apart = 0;
            foreach (var group in map.Rooms.GroupBy(KeyOf).Where(g => g.Count() > 1 || g.First().PartOf != 0).ToList())
            {
                var left = group.OrderBy(r => r.PartOf == 0 ? 0 : 1).ToList();
                for (bool first = true; left.Count > 0; first = false)
                {
                    var near = new List<RoomData> { left[0] };
                    for (int n = 0; n < near.Count; n++) near.AddRange(left.Where(r => !near.Contains(r) && Shared(near[n], r) >= LeastShared - Tiny).ToList());
                    left.RemoveAll(near.Contains);
                    foreach (RoomData r in near) r.PartOf = r == near[0] ? 0 : near[0].Id;
                    if (first) continue;
                    apart++;
                    string name = Presets.FreeName(map, near[0].Name);
                    foreach (RoomData r in near) r.Name = name;
                }
            }
            map.WallParts.RemoveAll(p => Layout.Sides(map, p) is { low: { } low, high: { } high } && Together(low, high));
            return apart;
        }

        /// <summary>Whether parts of a room only hang together over less than a metre: versions before 0.9.4 take those apart.</summary>
        internal static bool IsNarrow(MapData map)
        {
            foreach (var group in map.Rooms.GroupBy(KeyOf))
            {
                var tiles = group.ToList();
                var near = new List<RoomData> { tiles[0] };
                for (int n = 0; n < near.Count; n++) near.AddRange(tiles.FindAll(r => !near.Contains(r) && Shared(near[n], r) >= 1f - Tiny));
                if (near.Count < tiles.Count) return true;
            }
            return false;
        }

        /// <summary>One name and one look. What was changed on one rectangle is taken over by the others.</summary>
        /// <param name="before">The map before the change.</param>
        public static void ShareLooks(MapData map, MapData before)
        {
            foreach (var group in map.Rooms.Where(r => r.PartOf != 0).GroupBy(r => r.PartOf).ToList())
            {
                RoomData main = map.Rooms.Find(r => r.Id == group.Key);
                if (main == null) continue;
                RoomData changed = group.Prepend(main).FirstOrDefault(r => before?.Rooms.Find(o => o.Id == r.Id) is { } was && LookOf(was) != LookOf(r)) ?? main;
                foreach (RoomData r in group.Prepend(main)) if (r != changed) Share(changed, r);
            }
        }

        private static (string, string, string, string, string, string, string, bool, bool, string, float, string, float, float, float) LookOf(RoomData r) =>
            (r.Name, r.Wall, r.Ground, r.Ceiling, r.WallTint, r.GroundTint, r.CeilingTint, r.OwnLight, r.NoSwitch, r.LampStyle, r.LampBright, r.LampColour, r.WallSize, r.GroundSize, r.CeilingSize);

        private static void Share(RoomData from, RoomData to)
        {
            if (to.Wall != from.Wall) to.Sides = null; // painted as a whole
            if (to.WallTint != from.WallTint) to.SideTints = null;
            if (to.WallSize != from.WallSize) to.SideSizes = null;
            (to.Name, to.Wall, to.Ground, to.Ceiling, to.WallTint, to.GroundTint, to.CeilingTint, to.OwnLight, to.NoSwitch, to.LampStyle, to.LampBright, to.LampColour, to.WallSize, to.GroundSize, to.CeilingSize) = LookOf(from);
        }

        // ── Walls ───────────────────────────────────────────────────────────────

        /// <summary>The walls of one rectangle, without the parts where its room goes on.</summary>
        public static IEnumerable<(bool alongZ, float line, float from, float to)> Walls(MapData map, RoomData tile)
        {
            if (!IsJoined(map, tile)) return Layout.EdgesOf(tile);
            var others = Tiles(map, tile).Where(r => r != tile).ToList();
            return Layout.EdgesOf(tile).SelectMany(e => Layout.Free(others, e.alongZ, e.line, Layout.Outward(tile, e.alongZ, e.line), e.from, e.to).Select(f => (e.alongZ, e.line, f.from, f.to)));
        }

        /// <summary>A straight wall of a room, from corner to corner, also when it goes on along another rectangle. Outward: -1 is to the west or south.</summary>
        public readonly record struct Run(RoomData Room, bool AlongZ, float Line, int Outward, float From, float To);

        public static List<Run> Runs(MapData map)
        {
            var runs = new List<Run>();
            foreach (RoomData main in Mains(map)) Runs(map, main, runs);
            return runs;
        }

        public static List<Run> Runs(MapData map, RoomData room, List<Run> runs = null)
        {
            runs ??= new List<Run>();
            RoomData main = Main(map, room);
            if (!IsJoined(map, main)) { foreach (var (alongZ, line, from, to) in Layout.EdgesOf(main)) runs.Add(new Run(main, alongZ, line, Layout.Outward(main, alongZ, line), from, to)); return runs; }
            var pieces = Tiles(map, main).SelectMany(t => Walls(map, t).Select(w => new Run(main, w.alongZ, w.line, Layout.Outward(t, w.alongZ, w.line), w.from, w.to)))
                .OrderBy(p => p.AlongZ).ThenBy(p => p.Outward).ThenBy(p => MathF.Round(p.Line / Tiny)).ThenBy(p => p.From);
            int start = runs.Count;
            foreach (Run p in pieces)
                if (runs.Count > start && runs[^1] is var last && last.AlongZ == p.AlongZ && last.Outward == p.Outward && MathF.Abs(last.Line - p.Line) < Tiny && p.From < last.To + Tiny) runs[^1] = last with { To = MathF.Max(last.To, p.To) };
                else runs.Add(p);
            return runs;
        }

        /// <summary>How far a place in a rectangle is from the nearest wall of the whole room, not counting the wall's own thickness.</summary>
        public static float FromWalls(MapData map, RoomData tile, float x, float z)
        {
            if (!IsJoined(map, tile)) return MathF.Min(MathF.Min(x - tile.X, tile.East - x), MathF.Min(z - tile.Z, tile.North - z));
            float near = float.MaxValue;
            foreach (Run w in Runs(map, tile))
            {
                float along = w.AlongZ ? z : x, past = MathF.Max(0f, MathF.Max(w.From - along, along - w.To)), away = MathF.Abs((w.AlongZ ? x : z) - w.Line);
                near = MathF.Min(near, MathF.Sqrt(past * past + away * away));
            }
            return near;
        }
    }
}
