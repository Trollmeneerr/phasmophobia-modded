using System;
using System.Collections.Generic;

namespace MapMaker.Data
{
    /// <summary>How rooms follow the mouse. Step: whole steps on the map; Reach: from how far an edge is pulled onto that of another room; LinesUp: also with rooms further away.</summary>
    public readonly record struct RoomStep(float Step, float Reach, bool LinesUp)
    {
        public static readonly RoomStep Free = new(0.05f, 0.25f, false), Grid = new(Layout.Snap, RoomEdges.Safe, true), Exact = new(0.01f, RoomEdges.Safe, false);

        public float Round(float value) => Step == Layout.Snap ? Layout.Snapped(value) : MathF.Round(value / Step) * Step;
    }

    /// <summary>
    /// Where the edges of a room go when it is moved, drawn or resized. Rooms can be anywhere, but two walls that nearly
    /// touch would leave a slit or lie in each other: an edge that comes that close to one of another room goes exactly onto it.
    /// </summary>
    public static class RoomEdges
    {
        /// <summary>Two walls with a slit between them, or in each other: each is 0.1 m on both sides of its line.</summary>
        public const float Safe = 2f * Layout.Half;
        private const float Tiny = 0.01f, Bit = 0.001f;
        /// <summary>With steps, others further away are only followed when they are about as near as the next step.</summary>
        private const float LineUp = 0.12f;

        /// <summary>How far a room has to go to come to a place with its south-west corner, or near that.</summary>
        /// <param name="tiles">All rectangles of the room, as they are now.</param>
        /// <param name="only">1: only west and east, 3: only south and north; the other place is taken as it is given.</param>
        public static (float dx, float dz) Move(MapData map, List<RoomData> tiles, float x, float z, RoomStep how, int only = 0)
        {
            RoomData first = tiles[0];
            bool goesX = only != 3, goesZ = only != 1;
            float dx = (goesX ? how.Round(x) : x) - first.X, dz = (goesZ ? how.Round(z) : z) - first.Z;
            if (how.LinesUp)
            {
                if (goesX) dx += Along(map, tiles, true, x - first.X, dx);
                if (goesZ) dz += Along(map, tiles, false, z - first.Z, dz);
            }
            // Where it goes in one direction changes what it is beside in the other.
            for (int n = 0; n < 5; n++)
            {
                float byX = goesX ? Pull(map, tiles, true, dx, dz, how.Reach) : 0f;
                dx += byX;
                float byZ = goesZ ? Pull(map, tiles, false, dx, dz, how.Reach) : 0f;
                dz += byZ;
                if (byX == 0f && byZ == 0f) break;
            }
            // Whole centimetres, so that small differences don't add up.
            return (goesX ? Neat(first.X + dx) - first.X : dx, goesZ ? Neat(first.Z + dz) - first.Z : dz);
        }

        /// <summary>Puts the edges that are pulled (all others stay) in their place.</summary>
        /// <param name="self">The room that is resized; null for a new one.</param>
        public static Area Place(MapData map, RoomData self, int floor, Area a, bool west, bool east, bool south, bool north, RoomStep how)
        {
            Area asked = a;
            if (west) a = a with { X0 = how.Round(a.X0) };
            if (east) a = a with { X1 = how.Round(a.X1) };
            if (south) a = a with { Z0 = how.Round(a.Z0) };
            if (north) a = a with { Z1 = how.Round(a.Z1) };
            if (how.LinesUp)
            {
                if (west) a = a with { X0 = a.X0 + Along(map, self, floor, true, asked.X0, a.X0) };
                if (east) a = a with { X1 = a.X1 + Along(map, self, floor, true, asked.X1, a.X1) };
                if (south) a = a with { Z0 = a.Z0 + Along(map, self, floor, false, asked.Z0, a.Z0) };
                if (north) a = a with { Z1 = a.Z1 + Along(map, self, floor, false, asked.Z1, a.Z1) };
            }
            for (int n = 0; n < 5; n++)
            {
                Area was = a;
                if (west) a = a with { X0 = Neat(a.X0 + Nearest(map, null, self, floor, a, true, true, false, how.Reach)) };
                if (east) a = a with { X1 = Neat(a.X1 + Nearest(map, null, self, floor, a, true, false, true, how.Reach)) };
                if (south) a = a with { Z0 = Neat(a.Z0 + Nearest(map, null, self, floor, a, false, true, false, how.Reach)) };
                if (north) a = a with { Z1 = Neat(a.Z1 + Nearest(map, null, self, floor, a, false, false, true, how.Reach)) };
                if (a == was) break;
            }
            return a;
        }

        /// <summary>A room beside this one with a slit between them, too narrow for two walls; null when there is none.</summary>
        public static RoomData Slit(MapData map, RoomData tile, out float wide)
        {
            foreach (RoomData o in map.Rooms)
            {
                if (o == tile || o.Floor != tile.Floor) continue;
                float x = MathF.Max(o.X - tile.East, tile.X - o.East), z = MathF.Max(o.Z - tile.North, tile.Z - o.North);
                if (x > Tiny && x < Safe - Bit && z < -Tiny) { wide = x; return o; }
                if (z > Tiny && z < Safe - Bit && x < -Tiny) { wide = z; return o; }
            }
            wide = 0f;
            return null;
        }

        private static float Neat(float value) => MathF.Round(value * 100f) / 100f;

        private static Area Shifted(RoomData t, float dx, float dz) => new(t.X + dx, t.Z + dz, t.East + dx, t.North + dz);

        private static float Pull(MapData map, List<RoomData> tiles, bool alongX, float dx, float dz, float reach)
        {
            float facing = float.NaN, other = float.NaN;
            foreach (RoomData t in tiles) Nearest(map, tiles, null, t.Floor, Shifted(t, dx, dz), alongX, true, true, reach, ref facing, ref other);
            return !float.IsNaN(facing) ? facing : float.IsNaN(other) ? 0f : other;
        }

        private static float Nearest(MapData map, List<RoomData> tiles, RoomData self, int floor, Area a, bool alongX, bool low, bool high, float reach)
        {
            float facing = float.NaN, other = float.NaN;
            Nearest(map, tiles, self, floor, a, alongX, low, high, reach, ref facing, ref other);
            return !float.IsNaN(facing) ? facing : float.IsNaN(other) ? 0f : other;
        }

        /// <summary>The way to the nearest edge of another room that is beside, above or under it. A wall that it stands against ("facing") goes before one it is only in line with.</summary>
        private static void Nearest(MapData map, List<RoomData> tiles, RoomData self, int floor, Area a, bool alongX, bool low, bool high, float reach, ref float facing, ref float other)
        {
            var (a0, a1, b0, b1) = alongX ? (a.X0, a.X1, a.Z0, a.Z1) : (a.Z0, a.Z1, a.X0, a.X1);
            foreach (RoomData o in map.Rooms)
            {
                if (o == self || Math.Abs(o.Floor - floor) > 1 || tiles != null && tiles.Contains(o)) continue;
                var (o0, o1, p0, p1) = alongX ? (o.X, o.East, o.Z, o.North) : (o.Z, o.North, o.X, o.East);
                float apart = MathF.Max(p0 - b1, b0 - p1);
                if (apart > reach + Bit) continue;
                bool beside = o.Floor == floor && apart < -Tiny;
                if (low) { Take(o1 - a0, beside, ref facing, ref other); Take(o0 - a0, false, ref facing, ref other); }
                if (high) { Take(o0 - a1, beside, ref facing, ref other); Take(o1 - a1, false, ref facing, ref other); }
            }

            void Take(float by, bool beside, ref float facing, ref float other)
            {
                if (MathF.Abs(by) > reach + Bit) return;
                if (beside) { if (float.IsNaN(facing) || MathF.Abs(by) < MathF.Abs(facing)) facing = by; }
                else if (float.IsNaN(other) || MathF.Abs(by) < MathF.Abs(other)) other = by;
            }
        }

        // ── In line with rooms further away ─────────────────────────────────────

        /// <summary>With steps: from the whole step to the line of another room, when that is about as near.</summary>
        /// <param name="asked">Where the mouse wants it, and "step" the nearest whole step.</param>
        private static float Along(MapData map, List<RoomData> tiles, bool alongX, float asked, float step)
        {
            float best = float.NaN;
            foreach (RoomData t in tiles)
                foreach (RoomData o in map.Rooms)
                {
                    if (o.Floor != t.Floor || tiles.Contains(o)) continue;
                    var (a0, a1, o0, o1) = alongX ? (t.X, t.East, o.X, o.East) : (t.Z, t.North, o.Z, o.North);
                    Better(o0 - a0, asked, ref best);
                    Better(o1 - a1, asked, ref best);
                    Better(o1 - a0, asked, ref best);
                    Better(o0 - a1, asked, ref best);
                }
            return float.IsNaN(best) ? 0f : best - step;
        }

        private static float Along(MapData map, RoomData self, int floor, bool alongX, float asked, float step)
        {
            float best = float.NaN;
            foreach (RoomData o in map.Rooms)
            {
                if (o == self || o.Floor != floor) continue;
                Better(alongX ? o.X : o.Z, asked, ref best);
                Better(alongX ? o.East : o.North, asked, ref best);
            }
            return float.IsNaN(best) ? 0f : best - step;
        }

        private static void Better(float to, float asked, ref float best)
        {
            if (MathF.Abs(to - asked) < LineUp && !(MathF.Abs(best - asked) <= MathF.Abs(to - asked))) best = to;
        }

        /// <summary>Lines through the edges that are exactly in line with a room that it doesn't touch, for the picture.</summary>
        public static void Guides(MapData map, List<RoomData> tiles, List<Guide> guides)
        {
            guides.Clear();
            foreach (RoomData t in tiles)
                foreach (RoomData o in map.Rooms)
                {
                    if (guides.Count >= 4) return;
                    if (o.Floor != t.Floor || tiles.Contains(o) || Shape.Shared(o, t) > 0f) continue;
                    float z0 = MathF.Min(o.Z, t.Z), z1 = MathF.Max(o.North, t.North), x0 = MathF.Min(o.X, t.X), x1 = MathF.Max(o.East, t.East);
                    if (Same(t.X, o.X) || Same(t.X, o.East)) Add(new Guide(t.X, z0, t.X, z1));
                    if (Same(t.East, o.X) || Same(t.East, o.East)) Add(new Guide(t.East, z0, t.East, z1));
                    if (Same(t.Z, o.Z) || Same(t.Z, o.North)) Add(new Guide(x0, t.Z, x1, t.Z));
                    if (Same(t.North, o.Z) || Same(t.North, o.North)) Add(new Guide(x0, t.North, x1, t.North));
                }

            static bool Same(float a, float b) => MathF.Abs(a - b) < Bit;
            void Add(Guide guide) { if (!guides.Contains(guide)) guides.Add(guide); }
        }
    }
}
