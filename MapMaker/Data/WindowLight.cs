using System;
using System.Collections.Generic;

namespace MapMaker.Data
{
    /// <summary>The light of the sky that comes in by a window: where it shines from, and which way (degrees, clockwise from north) and how far.</summary>
    public readonly record struct WindowLight(float X, float Y, float Z, float Way, float Range)
    {
        private const float Most = 5f, Least = 2f, Inside = 0.05f;

        /// <summary>One for each window between a room and the outside.</summary>
        public static List<WindowLight> Of(MapData map)
        {
            var lights = new List<WindowLight>();
            foreach (WallPart part in map.WallParts)
            {
                if (part.Kind != WallKind.Window || Layout.Problem(map, part) != null) continue;
                var (low, high) = Layout.Sides(map, part);
                if (low == null == (high == null)) continue;
                RoomData room = low ?? high;
                float into = high != null ? 1f : -1f, line = part.Line + into * (Layout.Half + Inside);
                if (Windows.Get(part.Style).Dark || Curtains.Get(part.Curtain) is { Closed: true }) continue;
                WindowSize data = Windows.SizeOf(part);
                // It has no shadows, so it may not reach the room behind this one.
                float range = Math.Clamp(part.AlongZ ? room.Width : room.Depth, Least, Most);
                lights.Add(new WindowLight(part.AlongZ ? line : part.X, (data.From + data.To) / 2f + Layout.BaseOf(part.Floor), part.AlongZ ? part.Z : line, part.AlongZ ? (into > 0f ? 90f : 270f) : into > 0f ? 0f : 180f, range));
            }
            return lights;
        }
    }
}
