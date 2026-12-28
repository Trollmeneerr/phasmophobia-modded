using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// What makes the outside of the house look finished: a plinth, a raised edge around a flat roof, a porch at each front
    /// door, and a wall around the closets that stick out. Only for a map with its own outer walls or a roof.
    /// </summary>
    public static class Shell
    {
        // Both are in Test_Level. Stone is a floor: the concrete for walls would have to come from another map.
        private const string Stone = "concrete", White = "offwhite";
        internal const float Out = 0.03f;
        private const float Plinth = 0.3f, RoofTop = Layout.Height + 0.25f;
        internal const float EdgeTop = Layout.Height + 0.55f;

        public static List<Block> Blocks(MapData map)
        {
            var blocks = new List<Block>();
            if (map.Shell != null)
            {
                var doors = map.WallParts.Where(p => p.Kind == WallKind.Door && Layout.Problem(map, p) == null).ToList();
                var closets = map.WallParts.Where(p => p.Kind == WallKind.Closet && Layout.Problem(map, p) == null).ToList();
                foreach (var (floor, alongZ, line, outward, a, b) in Layout.OuterWalls(map))
                {
                    if (floor != 0) continue;
                    // Around the corner of the house, but not into another room.
                    float beside = line + outward * Layout.Half / 2f, corner = alongZ ? Layout.Half + Out : Out;
                    float Corner(float at) => map.Rooms.Any(r => r.Floor == 0 && (alongZ ? r.Contains(beside, at) : r.Contains(at, beside))) ? 0f : corner;
                    float from = a - Corner(a - 0.05f);
                    // Also not through a closet: it stood in the way at the bottom of its doorway.
                    foreach (WallPart door in doors.Concat(closets).Where(d => d.Floor == 0 && d.AlongZ == alongZ && MathF.Abs(d.Line - line) < 0.01f && d.At > a && d.At < b).OrderBy(d => d.At))
                    {
                        Along(blocks, alongZ, line, outward, from, door.At - Side(door), Layout.Half, Layout.Half + Out, -0.1f, Plinth, Stone, BlockKind.Floor);
                        from = door.At + Side(door);
                    }
                    Along(blocks, alongZ, line, outward, from, b + Corner(b + 0.05f), Layout.Half, Layout.Half + Out, -0.1f, Plinth, Stone, BlockKind.Floor);
                }
                foreach (WallPart door in doors)
                {
                    var (low, high) = Layout.Sides(map, door);
                    if (low == null != (high == null)) Porch(blocks, door, low == null ? -1 : 1);
                }
                foreach (WallPart closet in closets.Where(p => p.Floor >= 0))
                    Closet(blocks, closet, Layout.Sides(map, closet).low == null ? -1 : 1, map.Shell, TextureSize.Of(map.ShellSize), doors);
            }
            if (Roof.Parts(map.Roof).kind == Roof.Flat) FlatRoof(map, blocks);
            return blocks;
        }

        /// <summary>Half the width of a front door with its frame, or of a whole closet.</summary>
        private static float Side(WallPart door) => door.Kind == WallKind.Closet ? Layout.ClosetWidth / 2f : Doors.IsGarage(door) ? Doors.GarageWide / 2f + 0.1f : 0.56f;

        /// <summary>A block beside a wall's line: "near" and "far" are how far it is from it, to the outside.</summary>
        private static void Along(List<Block> blocks, bool alongZ, float line, int outward, float a, float b, float near, float far, float y0, float y1, string look, BlockKind kind = BlockKind.Wall, int floor = 0, float size = 1f)
        {
            if (b - a < 0.01f) return;
            float l0 = MathF.Min(line + outward * near, line + outward * far), l1 = MathF.Max(line + outward * near, line + outward * far);
            blocks.Add(alongZ ? new Block(l0, y0, a, l1, y1, b, look, kind, floor, Size: size) : new Block(a, y0, l0, b, y1, l1, look, kind, floor, Size: size));
        }

        private static void Porch(List<Block> blocks, WallPart door, int outward)
        {
            const float half = 0.95f, deep = 1.35f, post = 0.1f, under = 2.35f;
            void Part(float a, float b, float near, float far, float y0, float y1, string look, BlockKind kind = BlockKind.Wall) =>
                Along(blocks, door.AlongZ, door.Line, outward, door.At + a, door.At + b, near, far, y0, y1, look, kind);
            if (Doors.IsGarage(door))
            {
                // Only the start of a drive: a car goes in here, and the door comes up.
                Part(-Side(door), Side(door), Layout.Half, 2f, -0.1f, -0.002f, Stone, BlockKind.Floor);
                return;
            }
            Part(-half, half, Layout.Half, deep, -0.1f, -0.002f, Stone, BlockKind.Floor);
            Part(-half, half, Layout.Half, deep, under, under + 0.1f, White);
            Part(-half, -half + post, deep - post, deep, 0f, under, White);
            Part(half - post, half, deep - post, deep, 0f, under, White);
        }

        private static void Closet(List<Block> blocks, WallPart closet, int outward, string look, float size, List<WallPart> doors)
        {
            const float half = Layout.ClosetWidth / 2f, deep = Layout.ClosetDepth, thick = 0.06f, top = Layout.Height + 0.08f;
            float up = Layout.BaseOf(closet.Floor);
            void Part(float a, float b, float near, float far, float y0, float y1, string with, BlockKind kind = BlockKind.Wall) => Along(blocks, closet.AlongZ, closet.Line, outward, closet.At + a, closet.At + b, near, far, y0 + up, y1 + up, with, kind, closet.Floor, kind == BlockKind.Wall ? size : 1f);
            Part(-half - thick, half + thick, deep, deep + thick, -0.1f, top, look);
            // Not where it would stand in a doorway beside it.
            bool Free(float side) => !doors.Any(d => d.Floor == closet.Floor && d.AlongZ == closet.AlongZ && MathF.Abs(d.Line - closet.Line) < 0.01f && MathF.Abs(d.At - closet.At - side) < (Doors.IsGarage(d) ? Side(d) : 0.6f));
            if (Free(-half)) Part(-half - thick, -half, Layout.Half, deep, -0.1f, top, look);
            if (Free(half)) Part(half, half + thick, Layout.Half, deep, -0.1f, top, look);
            Part(-half - thick - 0.05f, half + thick + 0.05f, Layout.Half, deep + thick + 0.05f, top, top + 0.06f, Stone, BlockKind.Floor);
        }

        /// <summary>On every room that has no other one above it, at any floor, with a raised edge where the house ends there.</summary>
        private static void FlatRoof(MapData map, List<Block> blocks)
        {
            foreach (RoomData r in map.Rooms)
                if (r.Floor >= 0 && Layout.BaseOf(r.Floor) is var up)
                    foreach (Area a in Floors.Uncovered(map, r)) blocks.Add(new Block(a.X0, Layout.Height + 0.1f + up, a.Z0, a.X1, RoofTop + up, a.Z1, Stone, BlockKind.Floor, r.Floor));
            foreach (var (floor, alongZ, line, outward, from, to) in Layout.OuterWalls(map))
            {
                if (floor < 0) continue;
                float corner = alongZ ? Layout.Half + 0.05f : 0.05f, up = Layout.BaseOf(floor);
                foreach (var (a, b) in Open(map, floor + 1, alongZ, line, outward, from, to))
                    Along(blocks, alongZ, line, outward, a - (a == from && !Above(map, floor, alongZ, line, a - 0.15f) ? corner : 0f), b + (b == to && !Above(map, floor, alongZ, line, b + 0.15f) ? corner : 0f), -Layout.Half, Layout.Half + 0.05f, Layout.Height + 0.1f + up, EdgeTop + up, map.Shell ?? White, BlockKind.Wall, floor);
            }
        }

        /// <summary>Whether a room of the next floor begins right after the end of a wall, so an edge can't go around the corner there.</summary>
        internal static bool Above(MapData map, int floor, bool alongZ, float line, float at) =>
            map.Rooms.Exists(r => r.Floor == floor + 1 && (alongZ ? r.Contains(line - 0.05f, at) || r.Contains(line + 0.05f, at) : r.Contains(at, line - 0.05f) || r.Contains(at, line + 0.05f)));

        /// <summary>The parts of an outer wall on which no wall of the next floor stands.</summary>
        internal static List<(float from, float to)> Open(MapData map, int above, bool alongZ, float line, int outward, float from, float to)
        {
            var open = new List<(float from, float to)> { (from, to) };
            float inside = line - outward * 0.05f, outside = line + outward * 0.05f; // a room above may also begin on this line, and hang over
            foreach (RoomData r in map.Rooms)
            {
                if (r.Floor != above || !(alongZ ? inside > r.X && inside < r.East || outside > r.X && outside < r.East : inside > r.Z && inside < r.North || outside > r.Z && outside < r.North)) continue;
                float a = alongZ ? r.Z : r.X, b = alongZ ? r.North : r.East;
                open = open.SelectMany(p => new[] { (p.from, to: MathF.Min(p.to, a)), (from: MathF.Max(p.from, b), p.to) }).Where(p => p.Item2 - p.Item1 > 0.01f).Distinct().ToList();
            }
            return open;
        }
    }
}
