using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>Gives a ready-made house its windows: where a room has an outer wall without furniture in front of the glass.</summary>
    public static class HouseWindows
    {
        private const int Most = 14, PerRoom = 2, Spare = 100;

        /// <returns>How many were added.</returns>
        public static int Add(MapData map)
        {
            int added = 0;
            foreach (RoomData room in map.Rooms.OrderByDescending(r => r.Width * r.Depth))
            {
                int here = 0;
                foreach (var (alongZ, line, from, to) in Shape.Walls(map, room).OrderByDescending(e => e.to - e.from))
                {
                    if (here >= PerRoom || added >= Most || MapCheck.Views(map) > MapCheck.MaxViews - Spare) break;
                    if (Best(map, room, alongZ, line, from, to) is not { } window) continue;
                    window.Id = map.TakeId();
                    map.WallParts.Add(window);
                    (here, added) = (here + 1, added + 1);
                }
            }
            return added;
        }

        private static WallPart Best(MapData map, RoomData room, bool alongZ, float line, float from, float to)
        {
            // A big one first; a bathroom only has a small one, high up.
            bool wash = room.Name.Contains("ath", StringComparison.OrdinalIgnoreCase) || room.Name.Contains("oilet", StringComparison.OrdinalIgnoreCase) || room.Name.Contains("hower", StringComparison.OrdinalIgnoreCase);
            foreach (string size in wash ? new[] { "small" } : new[] { "large", "medium", "small" })
            {
                WindowData data = Windows.Get(size);
                if (data.Width > (to - from) * 0.6f) continue;
                float middle = (from + to) / 2f;
                var fitting = new List<WallPart>();
                for (float at = from + data.Width / 2f + 0.3f; at <= to - data.Width / 2f - 0.3f; at += 0.25f)
                {
                    var part = new WallPart { Floor = room.Floor, Kind = WallKind.Window, Style = size, AlongZ = alongZ, Line = line, At = at };
                    var (low, high) = Layout.Sides(map, part);
                    if (low == null == (high == null) || Layout.Problem(map, part) != null || Layout.TakesHung(map, part)) continue;
                    if (map.Items.Any(i => i.Floor == room.Floor && InFront(i, part, data, high == null ? -1f : 1f)) || map.WallParts.Any(p => p.Floor == room.Floor && p.Kind == WallKind.Closet && p.AlongZ == alongZ && MathF.Abs(p.Line - line) < 0.01f && MathF.Abs(p.At - at) < data.Width / 2f + 0.9f)) continue;
                    fitting.Add(part);
                }
                if (fitting.Count > 0) return fitting.OrderBy(p => MathF.Abs(p.At - middle)).First();
            }
            return null;
        }

        /// <summary>Something within half a metre of the wall that covers part of the glass.</summary>
        private static bool InFront(ItemData item, WallPart part, WindowData data, float inward)
        {
            float height = Layout.SizeOf(item).height;
            if (Barrier.IsBox(item) || item.Y >= data.To || item.Y + height <= data.From + 0.05f) return false;
            var (w, d) = Layout.Footprint(item);
            float along = part.AlongZ ? item.Z : item.X, half = (part.AlongZ ? d : w) / 2f, across = ((part.AlongZ ? item.X : item.Z) - part.Line) * inward, deep = (part.AlongZ ? w : d) / 2f;
            return MathF.Abs(along - part.At) < half + data.Width / 2f && across + deep > -0.2f && across - deep < 0.5f;
        }
    }
}
