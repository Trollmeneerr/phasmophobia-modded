using System;
using System.Collections.Generic;

namespace MapMaker.Data
{
    /// <summary>
    /// Pieces of a house, such as an archway, a window frame, a pillar or a pipe, may stand in windows, in passages, in walls
    /// and in other things: that is what they are for. In an opening they turn with the wall and come to the middle of its thickness.
    /// </summary>
    public static class InOpening
    {
        public const string Group = "Building parts";
        /// <summary>Not exactly on the line between two rooms: a thing there would be in neither of them.</summary>
        private const float BesideLine = 0.005f;
        /// <summary>How near the mouse has to be to the middle of a wall to mean the opening in it.</summary>
        private const float Near = 0.22f;
        private const float MiddleReach = 0.12f;

        /// <summary>Not stairs, which have to come out somewhere, and not invisible walls, which have their own rules.</summary>
        public static bool MayBeAnywhere(ItemData item) => Catalog.Get(item.Asset) is { Group: Group } && !Stairs.Is(item) && !Barrier.Is(item);

        /// <summary>The passage, missing wall or window at a place on the floor, or null.</summary>
        public static WallPart At(MapData map, int floor, float x, float z, bool windows)
        {
            foreach (WallPart p in map.WallParts)
                if (p.Floor == floor && (Layout.CanWiden(p.Kind) || windows && p.Kind == WallKind.Window)
                    && MathF.Abs((p.AlongZ ? x : z) - p.Line) <= Near && MathF.Abs((p.AlongZ ? z : x) - p.At) <= Layout.WidthOf(p) / 2f) return p;
            return null;
        }

        /// <summary>What an item in an opening keeps to, or null when it is in none.</summary>
        public static Hold? HoldOf(MapData map, ItemData item) => MayBeAnywhere(item) && At(map, item.Floor, item.X, item.Z, true) is { } part && Math.Abs(item.Y - HeightIn(part, item)) < 1f ? new Hold(HoldKind.Opening, part.Id) : null;

        /// <summary>The way an item has to be turned to look out of the opening, on the side it already looks to.</summary>
        public static float Across(WallPart part, ItemData item)
        {
            float one = Placing.Facing(item, part.AlongZ ? 90f : 0f), other = Layout.Degrees(one + 180f);
            return Apart(one, item.Angle) <= Apart(other, item.Angle) ? one : other;
        }
        private static float Apart(float a, float b) => MathF.Abs(MathF.IEEERemainder(a - b, 360f));

        /// <summary>The usual height in an opening: on the sill of a window, or in its middle for what hangs; else as anywhere.</summary>
        public static float HeightIn(WallPart part, ItemData item)
        {
            if (part.Kind != WallKind.Window) return Placing.RestHeight(Array.Empty<ItemData>(), item);
            WindowSize hole = Windows.SizeOf(part);
            float high = Layout.SizeOf(item).height;
            if (Catalog.Get(item.Asset)?.Stands == Stands.Floor) return high > hole.Height * 1.2f ? 0f : hole.Sill;
            return MathF.Max(0f, hole.Sill + (hole.Height - high) / 2f);
        }

        /// <summary>Puts an item in an opening. A turn by the player stays, as at a wall.</summary>
        /// <param name="steps">Shift: in steps, and easily in the middle.</param>
        public static void Into(MapData map, ItemData item, WallPart part, float x, float z, Hanging hanging, bool steps)
        {
            var hold = new Hold(HoldKind.Opening, part.Id);
            if (hanging.At != hold)
            {
                item.Angle = Layout.Degrees(hanging.Basis + hanging.Turn);
                (hanging.At, hanging.Basis, hanging.Turn) = (hold, Across(part, item), 0f);
            }
            item.Angle = Layout.Degrees(hanging.Basis + hanging.Turn);
            float at = part.AlongZ ? z : x;
            if (steps)
            {
                at = MathF.Round(at / 0.05f) * 0.05f;
                if (MathF.Abs(at - part.At) < MiddleReach)
                {
                    at = part.At;
                    hanging.Guides.Add(part.AlongZ ? new Guide(part.Line - 0.8f, at, part.Line + 0.8f, at) : new Guide(at, part.Line - 0.8f, at, part.Line + 0.8f));
                }
            }
            float line = part.Line + (Layout.Sides(map, part).low != null ? -BesideLine : BesideLine);
            (item.X, item.Z) = part.AlongZ ? (line, at) : (at, line);
            item.Y = HeightIn(part, item);
        }

        /// <summary>Whether nobody can walk through a door or passage any more because of this piece. An archway leaves its middle free.</summary>
        public static bool Blocks(WallPart part, ItemData item)
        {
            if (!MapCheck.InTheWay(part, item)) return false;
            float half = Layout.WidthOf(part) / 2f;
            for (float a = -half + Walkable.Radius; a <= half - Walkable.Radius + 0.001f; a += 0.05f)
            {
                bool free = true;
                for (float b = -0.4f; b < 0.41f && free; b += 0.1f)
                    free = (part.AlongZ ? Solid.Away(item, part.Line + b, part.At + a) : Solid.Away(item, part.At + a, part.Line + b)) >= Walkable.Radius - 0.001f;
                if (free) return false;
            }
            return true;
        }
    }
}
