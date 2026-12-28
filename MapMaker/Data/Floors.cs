using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// The floors of a house. Rooms, wall parts and items each say on which floor they are, and their heights are measured
    /// from that floor. Nearly all rules look at one floor at a time: <see cref="On"/> gives that part of a map.
    /// </summary>
    public static class Floors
    {
        public const int Lowest = -1, Highest = 2;

        public static bool Exists(int floor) => floor >= Lowest && floor <= Highest;

        public static string NameOf(int floor) => floor switch { < 0 => "Basement", 0 => "Ground floor", 1 => "1st floor", _ => "2nd floor" };

        /// <summary>The floors with rooms on them, from low to high.</summary>
        public static List<int> Used(MapData map)
        {
            var used = new List<int>();
            for (int floor = Lowest; floor <= Highest; floor++) if (map.Rooms.Exists(r => r.Floor == floor)) used.Add(floor);
            return used;
        }

        /// <summary>The floor that somebody is on whose feet, or a thing whose underside, is at this height in the world.</summary>
        public static int At(float height) => Math.Clamp((int)MathF.Floor((height + 0.3f) / Layout.Storey), Lowest, Highest);

        /// <summary>
        /// Only what is on one floor: the same rooms, wall parts and items, not copies. For looking only: what is added to
        /// it or removed from it isn't added to the map. A map with only that floor is given back as it is.
        /// </summary>
        public static MapData On(MapData map, int floor)
        {
            if (!map.Rooms.Exists(r => r.Floor != floor) && !map.WallParts.Exists(p => p.Floor != floor) && !map.Items.Exists(i => i.Floor != floor) && map.Places?.Exists(p => p.Floor != floor) != true) return map;
            return new MapData
            {
                Format = map.Format, Name = map.Name, NextId = map.NextId, Surroundings = map.Surroundings, Shell = map.Shell, ShellSize = map.ShellSize, Roof = map.Roof, Night = map.Night, Bright = map.Bright, Without = map.Without, Plants = map.Plants,
                Rooms = map.Rooms.FindAll(r => r.Floor == floor), WallParts = map.WallParts.FindAll(p => p.Floor == floor), Items = map.Items.FindAll(i => i.Floor == floor),
                Places = map.Places?.FindAll(p => p.Floor == floor)
            };
        }

        /// <summary>Whether something is in the way on a floor: it stands there, or it is a staircase that comes up there.</summary>
        public static bool IsOn(ItemData item, int floor) => item.Floor == floor || item.Floor == floor - 1 && Stairs.Is(item);

        /// <summary>A room with what is in it and on its own walls goes to another floor; doors to rooms that stay behind are lost.</summary>
        public static void Move(MapData map, RoomData room, int to)
        {
            List<RoomData> tiles = Shape.Tiles(map, room);
            var items = map.Items.FindAll(i => tiles.Exists(t => Layout.IsIn(map, t, i)));
            foreach (WallPart part in map.WallParts.ToList())
            {
                var (low, high) = Layout.Sides(map, part);
                bool mine = low != null && tiles.Contains(low), its = high != null && tiles.Contains(high);
                if (!mine && !its) continue;
                bool shared = !mine && low != null || !its && high != null;
                if (Layout.Hangs(part.Kind) ? tiles.Contains(Layout.RoomOf(map, part)) : !shared) part.Floor = to;
                else if (!Layout.Hangs(part.Kind)) map.WallParts.Remove(part);
            }
            foreach (ItemData item in items) item.Floor = to;
            foreach (RoomData tile in tiles) tile.Floor = to;
        }

        /// <summary>Empty rooms with the same walls as those of another floor.</summary>
        /// <returns>How many.</returns>
        public static int CopyOutline(MapData map, int from, int to)
        {
            var like = map.Rooms.FindAll(r => r.Floor == from);
            if (map.Rooms.Count + like.Count > MapFile.MaxRooms) return 0;
            var ids = like.ToDictionary(r => r.Id, _ => map.TakeId());
            foreach (RoomData r in like)
                map.Rooms.Add(new RoomData
                {
                    Id = ids[r.Id], PartOf = r.PartOf != 0 && ids.TryGetValue(r.PartOf, out int main) ? main : 0, Floor = to, X = r.X, Z = r.Z, Width = r.Width, Depth = r.Depth,
                    Wall = r.Wall, Ground = to < 0 ? "concrete" : r.Ground, Name = r.PartOf != 0 ? map.Rooms.Find(o => ids.TryGetValue(r.PartOf, out int id) && o.Id == id)?.Name ?? r.Name : Presets.FreeName(map, to < 0 ? "Basement" : "Room")
                });
            return like.Count;
        }

        /// <summary>What is left of a rectangle when others are cut out of it, in rectangles that don't overlap.</summary>
        public static List<Area> Minus(Area whole, IEnumerable<Area> holes)
        {
            const float tiny = 0.005f;
            var left = new List<Area> { whole };
            foreach (Area h in holes)
            {
                var next = new List<Area>();
                foreach (Area p in left)
                {
                    float x0 = MathF.Max(p.X0, h.X0), x1 = MathF.Min(p.X1, h.X1), z0 = MathF.Max(p.Z0, h.Z0), z1 = MathF.Min(p.Z1, h.Z1);
                    if (x1 - x0 < tiny || z1 - z0 < tiny) { next.Add(p); continue; }
                    if (x0 - p.X0 > tiny) next.Add(p with { X1 = x0 });
                    if (p.X1 - x1 > tiny) next.Add(p with { X0 = x1 });
                    if (z0 - p.Z0 > tiny) next.Add(new Area(x0, p.Z0, x1, z0));
                    if (p.Z1 - z1 > tiny) next.Add(new Area(x0, z1, x1, p.Z1));
                }
                left = next;
            }
            return left;
        }

        /// <summary>The parts of a room's ceiling without a room above them: there is a roof there.</summary>
        public static List<Area> Uncovered(MapData map, RoomData room) =>
            Minus(AreaOf(room), map.Rooms.Where(r => r.Floor == room.Floor + 1).Select(AreaOf));

        public static Area AreaOf(RoomData r) => new(r.X, r.Z, r.East, r.North);

        /// <summary>
        /// Where the ground around the house has to make room for a basement: its rooms with their walls, and the closets behind them.
        /// </summary>
        public static List<Area> Dug(MapData map)
        {
            const float wall = Layout.Half;
            var dug = map.Rooms.Where(r => r.Floor < 0).Select(r => new Area(r.X - wall, r.Z - wall, r.East + wall, r.North + wall)).ToList();
            foreach (WallPart part in map.WallParts) if (part.Floor < 0 && Layout.ClosetArea(map, part) is { } behind) dug.Add(behind);
            return dug;
        }
    }
}
