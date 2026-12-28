using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// Walls of a room with a look or colour of their own. A wall that goes on along another rectangle of the same room is
    /// one wall. Sides are 0 north, 1 east, 2 south and 3 west.
    /// </summary>
    public static class OwnWalls
    {
        /// <summary>The line in the middle of the wall on that side, and which way is out of the room.</summary>
        public static (bool alongZ, float line, int outward) LineOf(RoomData tile, int side) =>
            (side % 2 == 1, side switch { 0 => tile.North, 1 => tile.East, 2 => tile.Z, _ => tile.X }, side < 2 ? 1 : -1);

        /// <summary>The straight pieces of wall on that side of a rectangle, from corner to corner; none where its room goes on.</summary>
        public static List<Shape.Run> Runs(MapData map, RoomData tile, int side)
        {
            var (alongZ, line, outward) = LineOf(tile, side);
            float from = alongZ ? tile.Z : tile.X, to = alongZ ? tile.North : tile.East;
            return Shape.Runs(map, tile).FindAll(r => r.AlongZ == alongZ && r.Outward == outward && Near(r.Line, line) && r.From < to - 0.01f && r.To > from + 0.01f);
        }

        /// <summary>The rectangles that make this wall together.</summary>
        public static List<RoomData> Along(MapData map, RoomData tile, int side)
        {
            if (!Shape.IsJoined(map, tile)) return new List<RoomData> { tile };
            List<Shape.Run> runs = Runs(map, tile, side);
            float line = LineOf(tile, side).line;
            return Shape.Tiles(map, tile).FindAll(t => Near(LineOf(t, side).line, line) && Runs(map, t, side).Exists(runs.Contains));
        }

        private static bool Near(float a, float b) => MathF.Abs(a - b) < 0.01f;

        /// <param name="side">-1: the whole room; then no wall has its own any more.</param>
        /// <param name="look">Null for one wall: as the room.</param>
        public static void Look(MapData map, RoomData tile, int side, string look)
        {
            if (side < 0) foreach (RoomData t in Shape.Tiles(map, tile)) (t.Wall, t.Sides) = (look, null);
            else foreach (RoomData t in Along(map, tile, side)) t.Sides = With(t.Sides, side, look);
        }

        /// <param name="side">-1: the whole room; then no wall has its own any more.</param>
        /// <param name="tint">Null: no colour, also when the room has one.</param>
        public static void Tint(MapData map, RoomData tile, int side, string tint)
        {
            if (side < 0) foreach (RoomData t in Shape.Tiles(map, tile)) (t.WallTint, t.SideTints) = (tint, null);
            else foreach (RoomData t in Along(map, tile, side)) t.SideTints = With(t.SideTints, side, tint ?? (t.WallTint == null ? null : Paints.None));
        }

        /// <param name="side">-1: the whole room; then no wall has its own any more.</param>
        /// <param name="size">How big the pattern is, see <see cref="TextureSize"/>.</param>
        public static void Size(MapData map, RoomData tile, int side, float size)
        {
            if (side < 0) foreach (RoomData t in Shape.Tiles(map, tile)) (t.WallSize, t.SideSizes) = (TextureSize.Whole(size), null);
            else foreach (RoomData t in Along(map, tile, side)) t.SideSizes = With(t.SideSizes, side, TextureSize.Clean(size) is var own && own == TextureSize.Of(t.WallSize) ? 0f : own);
        }

        private static float[] With(float[] all, int side, float one)
        {
            all = (float[])all?.Clone() ?? new float[4];
            all[side] = one;
            return Array.Exists(all, a => a != 0f) ? all : null;
        }

        /// <summary>All sizes that a pattern in the map has.</summary>
        public static HashSet<float> Sizes(MapData map)
        {
            var all = new HashSet<float> { TextureSize.Of(map.ShellSize) };
            foreach (RoomData r in map.Rooms)
            {
                all.UnionWith(new[] { TextureSize.Of(r.WallSize), TextureSize.Of(r.GroundSize), TextureSize.Of(r.CeilingSize) });
                if (r.SideSizes != null) all.UnionWith(r.SideSizes);
            }
            foreach (WallPart p in map.WallParts) if (p.Kind == WallKind.Closet) { all.Add(p.InWallSize); all.Add(p.InGroundSize); }
            return all;
        }

        /// <summary>The wall is as the others again.</summary>
        public static void AsRoom(MapData map, RoomData tile, int side)
        {
            foreach (RoomData t in Along(map, tile, side)) (t.Sides, t.SideTints, t.SideSizes) = (With(t.Sides, side, null), With(t.SideTints, side, null), With(t.SideSizes, side, 0f));
        }

        /// <summary>Another list, as the old one can be in a step of Undo.</summary>
        private static string[] With(string[] all, int side, string one)
        {
            all = (string[])all?.Clone() ?? new string[4];
            all[side] = one;
            return Array.Exists(all, a => a != null) ? all : null;
        }

        /// <summary>Everything in the map with one colour gets another.</summary>
        public static void Recolour(MapData map, string from, string to)
        {
            string As(string now) => now == from ? to : now;
            foreach (RoomData r in map.Rooms)
            {
                (r.WallTint, r.GroundTint, r.CeilingTint) = (As(r.WallTint), As(r.GroundTint), As(r.CeilingTint));
                if (r.SideTints != null && Array.IndexOf(r.SideTints, from) >= 0) r.SideTints = Array.ConvertAll(r.SideTints, As);
            }
            foreach (WallPart p in map.WallParts) (p.Tint, p.InWallTint, p.InGroundTint) = (As(p.Tint), As(p.InWallTint), As(p.InGroundTint));
            foreach (ItemData i in map.Items) i.Tint = As(i.Tint);
        }

        /// <summary>All colours that something in the map has.</summary>
        public static HashSet<string> Colours(MapData map)
        {
            var all = new HashSet<string>(StringComparer.Ordinal);
            void Add(string tint) { if (tint != null) all.Add(tint); }
            foreach (RoomData r in map.Rooms)
            {
                Add(r.WallTint); Add(r.GroundTint); Add(r.CeilingTint);
                if (r.SideTints != null) foreach (string t in r.SideTints) Add(t);
            }
            foreach (WallPart p in map.WallParts) { Add(p.Tint); Add(p.InWallTint); Add(p.InGroundTint); }
            foreach (ItemData i in map.Items) Add(i.Tint);
            return all;
        }
    }
}
