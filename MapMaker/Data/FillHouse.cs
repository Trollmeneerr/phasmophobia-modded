using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>"Fill all empty rooms": <see cref="Furnish"/> for every room without furniture whose name says what it is for.</summary>
    public static class FillHouse
    {
        /// <param name="Added">The numbers of what was added.</param>
        /// <param name="Rooms">How many rooms got something.</param>
        /// <param name="Unknown">Empty rooms whose name says nothing.</param>
        /// <param name="NoPlace">Rooms that got nothing: too small, or the map is full.</param>
        public sealed record Result(List<int> Added, int Rooms, List<string> Unknown, List<string> NoPlace);

        /// <summary>No furniture on its floor. Rugs, stairs and what hangs on the walls don't count.</summary>
        public static bool IsEmpty(MapData map, RoomData room)
        {
            List<RoomData> tiles = Shape.Tiles(map, room);
            return !map.Items.Exists(i => i.Floor == room.Floor && !Stairs.Is(i.Asset) && !Placing.IsFlat(i) && Catalog.Get(i.Asset) is not { Stands: not Stands.Floor } && tiles.Exists(t => Layout.IsIn(map, t, i)));
        }

        /// <param name="amount">0, 1 or 2: see <see cref="Furnish.Amounts"/>.</param>
        /// <param name="seed">The same number gives the same house.</param>
        public static Result Fill(MapData map, int amount, bool old, int seed)
        {
            var result = new Result(new(), 0, new(), new());
            var todo = new List<(RoomData room, Furnish.Kind kind, float area)>();
            foreach (RoomData room in Shape.Mains(map))
            {
                if (!IsEmpty(map, room)) continue;
                if (Furnish.Guess(room.Name) is { } kind) todo.Add((room, kind, Shape.Tiles(map, room).Sum(t => t.Width * t.Depth)));
                else result.Unknown.Add(room.Name);
            }
            float area = todo.Sum(t => t.area);
            int rooms = 0;
            foreach (var (room, kind, own) in todo)
            {
                // By size, and what a room leaves is for the next ones: or the last room would stay empty in a map that is almost full.
                float part = own / area;
                area -= own;
                int items = MapFile.MaxItems - map.Items.Count, views = Furnish.ViewsLeft(map);
                List<int> added = Furnish.Fill(map, room, kind, amount, old, seed + room.Id * 7919, new Furnish.Share((int)(items * part), (int)(views * part)));
                if (added.Count == 0) { result.NoPlace.Add(room.Name); continue; }
                result.Added.AddRange(added);
                rooms++;
            }
            return result with { Rooms = rooms };
        }
    }
}
