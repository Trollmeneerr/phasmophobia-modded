using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>A room or the whole house as in a mirror. What it covers stays the same, so it always fits where it was. Twice gives the same again.</summary>
    public static class Mirroring
    {
        /// <summary>East and west change places in a room, with all in it and on its walls.</summary>
        /// <returns>False when a part of it would be in another room; then nothing is changed.</returns>
        public static bool Room(MapData map, RoomData room)
        {
            List<RoomData> tiles = Shape.Tiles(map, room);
            Area all = Shape.Around(tiles);
            float twice = all.X0 + all.X1;
            foreach (RoomData t in tiles)
            {
                RoomData there = t.Clone();
                there.X = twice - t.East;
                if (map.Rooms.Exists(o => !tiles.Contains(o) && Layout.Overlap(o, there))) return false;
            }
            List<WallPart> parts = Layout.PartsOf(map, tiles);
            List<ItemData> items = Layout.ItemsOf(map, tiles);
            List<PlaceData> places = (map.Places ?? new List<PlaceData>()).Where(p => p.Floor == room.Floor && tiles.Exists(t => t.Contains(p.X, p.Z))).ToList();
            Swap(map, tiles, parts, items, places, false, twice);
            return true;
        }

        /// <summary>The front stays at the front: with doors to the west or east it is north and south that change places.</summary>
        public static bool SwapsNorth(MapData map)
        {
            int west = 0, south = 0;
            foreach (WallPart p in map.WallParts)
                if (p.Kind == WallKind.Door && p.Floor == 0 && Layout.Sides(map, p) is var (low, high) && low == null != (high == null)) { if (p.AlongZ) west++; else south++; }
            return west >= south && west > 0;
        }

        /// <summary>All floors, with the furniture, the cursed items and what the player put in the garden. The truck, the road and what comes by itself stay.</summary>
        public static void House(MapData map)
        {
            if (map.Rooms.Count == 0) return;
            Area all = Shape.Around(map.Rooms);
            bool north = SwapsNorth(map);
            float twice = north ? all.Z0 + all.Z1 : all.X0 + all.X1;
            List<(ItemData item, ItemData was)> garden = map.Items.Where(i => i.Floor == 0 && Layout.RoomAt(map, i) == null && !Placing.OnOutside(map, i) && Surroundings.CantStand(map, i) == null).Select(i => (i, i.Clone())).ToList();
            Swap(map, map.Rooms, map.WallParts, map.Items, map.Places ?? new List<PlaceData>(), north, twice);
            // Not where the truck is now.
            foreach (var (item, was) in garden)
                if (Surroundings.CantStand(map, item) != null) (item.X, item.Z, item.Angle, item.Mirror) = (was.X, was.Z, was.Angle, was.Mirror);
        }

        /// <param name="north">North and south change places, instead of east and west.</param>
        /// <param name="twice">The sum of a place and its mirror image.</param>
        private static void Swap(MapData map, IReadOnlyCollection<RoomData> rooms, IReadOnlyCollection<WallPart> parts, IReadOnlyCollection<ItemData> items, IReadOnlyCollection<PlaceData> places, bool north, float twice)
        {
            float Turned(float angle) => Layout.Degrees((north ? 180f : 0f) - angle);
            foreach (WallPart p in parts)
            {
                bool across = p.AlongZ != north, inner = Layout.Sides(map, p) is { low: not null, high: not null }; // its wall itself changes sides
                if (across && (Layout.Hangs(p.Kind) || inner && p.Kind is WallKind.Door or WallKind.Window)) p.Flip = !p.Flip;
                if (p.Kind == WallKind.Door && !Doors.IsEven(p)) p.Mirror = !p.Mirror;
                // The usual window is even, and as it is it works best; on its side it isn't.
                if (p.Kind == WallKind.Window && (Windows.Get(p.Style).Asset != null || p.Roll % 2 == 1)) Windows.Mirror(p);
            }
            foreach (WallPart p in parts) if (north) p.Z = twice - p.Z; else p.X = twice - p.X;
            foreach (ItemData o in items)
            {
                float looks = Turned(Placing.LooksTo(o));
                if (north) o.Z = twice - o.Z; else o.X = twice - o.X;
                // The game needs its own hiding places as they are; a box is even.
                if (!Barrier.IsBox(o) && CanMirror(o)) o.Mirror = !o.Mirror;
                o.Angle = Placing.Facing(o, looks);
                if (o.Turned != 0f) o.Turned = Hideout.Turn(-o.Turned);
            }
            foreach (PlaceData p in places)
            {
                if (north) p.Z = twice - p.Z; else p.X = twice - p.X;
                p.Angle = Turned(p.Angle) is var angle && north ? Layout.Degrees(angle + 180f) : angle;
            }
            int a = north ? 0 : 1, b = north ? 2 : 3;
            foreach (RoomData t in rooms)
            {
                if (north) t.Z = twice - t.North; else t.X = twice - t.East;
                t.Sides = Other(t.Sides);
                t.SideTints = Other(t.SideTints);
                t.SideSizes = Other(t.SideSizes);
            }

            T[] Other<T>(T[] sides)
            {
                if (sides == null) return null;
                var other = (T[])sides.Clone();
                (other[a], other[b]) = (sides[b], sides[a]);
                return other;
            }
        }

        public static bool CanMirror(ItemData item) => Catalog.Get(item.Asset)?.Hides != true;
    }
}
