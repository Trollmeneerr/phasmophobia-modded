using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>A room or a house from above in a few coloured squares: small enough for a card, and it needs no picture file.</summary>
    internal static class FloorPlan
    {
        /// <summary>North is up. Measured in metres from the south-west corner; "Thick" is in units on the screen, for walls and doors that must stay visible.</summary>
        private readonly record struct Part(float X0, float Z0, float X1, float Z1, uint Rgba, bool AlongZ, float Thick);
        private sealed record Drawing(float Width, float Depth, List<Part> Parts);

        private const uint Door = 0xFBBF24FF;
        /// <summary>Every item is one more square to draw each frame, so a card only shows the biggest.</summary>
        private const int MostItems = 60;
        private static readonly ConditionalWeakTable<MapData, Drawing> Known = new();

        /// <summary>In the middle of the given area and as big as fits.</summary>
        public static void Draw(DrawList d, float x, float y, float w, float h, MapData map)
        {
            Drawing plan = Known.GetValue(map, Make);
            if (plan.Parts.Count == 0) return;
            // A small room must look smaller than a big one, but not by all of the difference.
            float scale = MathF.Min(w / MathF.Max(plan.Width, 2.5f), h / MathF.Max(plan.Depth, 2.5f)) * (MathF.Max(plan.Width, plan.Depth) < 4f ? 0.85f : 1f);
            float left = x + (w - plan.Width * scale) / 2f, bottom = y + (h + plan.Depth * scale) / 2f;
            foreach (Part p in plan.Parts)
            {
                float px = left + p.X0 * scale, py = bottom - p.Z1 * scale, pw = (p.X1 - p.X0) * scale, ph = (p.Z1 - p.Z0) * scale;
                if (p.Thick > 0f) { if (p.AlongZ) (px, pw) = (px - p.Thick / 2f, p.Thick); else (py, ph) = (py - p.Thick / 2f, p.Thick); }
                d.Fill(px, py, pw, ph, p.Rgba);
            }
        }

        private static Drawing Make(MapData map)
        {
            var parts = new List<Part>();
            if (map.Rooms.Count == 0) return new Drawing(0f, 0f, parts);
            float x0 = map.Rooms.Min(r => r.X), x1 = map.Rooms.Max(r => r.East), z0 = map.Rooms.Min(r => r.Z), z1 = map.Rooms.Max(r => r.North);
            foreach (RoomData r in map.Rooms) parts.Add(new Part(r.X - x0, r.Z - z0, r.East - x0, r.North - z0, Darker(Looks.Ground(r.Ground).Rgb), false, 0f));
            foreach (var (item, w, h) in map.Items.Select(i => { var (w, h) = Layout.Footprint(i); return (i, w, h); }).Where(i => i.w > 0.2f && i.h > 0.2f).OrderByDescending(i => i.w * i.h).Take(MostItems))
            {
                float ix0 = MathF.Max(item.X - w / 2f, x0), ix1 = MathF.Min(item.X + w / 2f, x1), iz0 = MathF.Max(item.Z - h / 2f, z0), iz1 = MathF.Min(item.Z + h / 2f, z1);
                if (ix0 < ix1 && iz0 < iz1) parts.Add(new Part(ix0 - x0, iz0 - z0, ix1 - x0, iz1 - z0, 0x0B0D12B0, false, 0f));
            }
            foreach (RoomData r in map.Rooms)
                foreach (var (alongZ, line, from, to) in Shape.Walls(map, r))
                    parts.Add(alongZ ? new Part(line - x0, from - z0, line - x0, to - z0, 0xD8DCE6FF, true, 2f) : new Part(from - x0, line - z0, to - x0, line - z0, 0xD8DCE6FF, false, 2f));
            foreach (WallPart p in map.WallParts)
            {
                if (p.Kind is not (WallKind.Door or WallKind.Passage or WallKind.Open)) continue;
                float half = Layout.WidthOf(p) / 2f, x = p.X - x0, z = p.Z - z0;
                parts.Add(p.AlongZ ? new Part(x, z - half, x, z + half, Door, true, 3f) : new Part(x - half, z, x + half, z, Door, false, 3f));
            }
            return new Drawing(x1 - x0, z1 - z0, parts);
        }

        private static uint Darker(int rgb) => (uint)((rgb >> 16 & 255) * 3 / 4) << 24 | (uint)((rgb >> 8 & 255) * 3 / 4) << 16 | (uint)((rgb & 255) * 3 / 4) << 8 | 0xFFu;
    }
}
