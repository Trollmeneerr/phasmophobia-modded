using System;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// How far a light can shine before it is in another room or outside. A light without shadows doesn't stop at a wall, so
    /// it has to end there, or get shadows.
    /// </summary>
    public static class Spill
    {
        private const float Wall = Layout.Half * 2f;

        /// <summary>From a place in a room to the other side of the nearest wall, or of the floor or ceiling when there is a room behind it; from outside to the nearest room.</summary>
        public static float Free(MapData map, float x, float y, float z)
        {
            RoomData own = Layout.RoomAt(map, x, z, Floors.At(y));
            if (own == null) return FromRooms(map, x, y, z);
            float free = float.MaxValue;
            foreach (RoomData tile in Shape.Tiles(map, own))
                foreach (var (alongZ, line, from, to) in Shape.Walls(map, tile))
                {
                    float at = alongZ ? z : x, aside = at - Math.Clamp(at, from, to), across = (alongZ ? x : z) - line;
                    free = MathF.Min(free, MathF.Sqrt(aside * aside + across * across) + Layout.Half);
                }
            foreach (RoomData other in map.Rooms) if (other.Floor != own.Floor) free = MathF.Min(free, Away(other, x, y, z));
            return free;
        }

        /// <summary>To the nearest room; 0 inside one.</summary>
        public static float FromRooms(MapData map, float x, float y, float z) => map.Rooms.Count == 0 ? float.MaxValue : map.Rooms.Min(r => Away(r, x, y, z));

        /// <summary>To the air of a room, without its walls.</summary>
        private static float Away(RoomData r, float x, float y, float z)
        {
            float low = Layout.BaseOf(r.Floor);
            float dx = x - Math.Clamp(x, r.X + Layout.Half, r.East - Layout.Half), dy = y - Math.Clamp(y, low, low + Layout.Height), dz = z - Math.Clamp(z, r.Z + Layout.Half, r.North - Layout.Half);
            return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>How far a lamp without shadows may shine: until just behind its nearest wall, but far enough to be seen as a lamp.</summary>
        public static float Within(float range, float free) => MathF.Min(range, MathF.Max(free, 0.6f));

        /// <summary>Whether the light of a window (a cone, "down" degrees below level) comes in another room than its own.</summary>
        public static bool Leaves(MapData map, WindowLight w, float down, float wide)
        {
            RoomData own = Layout.RoomAt(map, w.X, w.Z, Floors.At(w.Y));
            if (own == null) return false;
            const float rad = MathF.PI / 180f;
            for (float tilt = 0f; tilt <= wide / 2f; tilt += wide / 8f)
                for (float turn = 0f; turn < 360f; turn += 30f)
                {
                    // Around a cone that looks north and level, then down, then the way the window looks.
                    float x = MathF.Sin(tilt * rad) * MathF.Cos(turn * rad), y = MathF.Sin(tilt * rad) * MathF.Sin(turn * rad), z = MathF.Cos(tilt * rad);
                    (y, z) = (y * MathF.Cos(down * rad) - z * MathF.Sin(down * rad), y * MathF.Sin(down * rad) + z * MathF.Cos(down * rad));
                    (x, z) = (x * MathF.Cos(w.Way * rad) + z * MathF.Sin(w.Way * rad), z * MathF.Cos(w.Way * rad) - x * MathF.Sin(w.Way * rad));
                    for (float far = 0.25f; far < w.Range; far += 0.25f)
                    {
                        float ax = w.X + x * far, ay = w.Y + y * far, az = w.Z + z * far;
                        int floor = Floors.At(ay);
                        if (Layout.RoomAt(map, ax, az, floor) is { } there && !Shape.Together(there, own) && Away(there, ax, ay, az) < 0.01f) return true;
                    }
                }
            return false;
        }
    }
}
