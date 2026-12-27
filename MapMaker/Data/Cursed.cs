using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace MapMaker.Data
{
    /// <summary>Where the player wants one of the cursed items. Y is the height of what it lies on, above its own floor.</summary>
    public sealed class PlaceData
    {
        public string Kind { get; set; } = "";
        /// <summary>As <see cref="RoomData.Floor"/>.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Floor { get; set; }
        public float X { get; set; }
        public float Z { get; set; }
        public float Y { get; set; }
        /// <summary>How it is turned, in degrees; 0: as in the game's own test level.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Angle { get; set; }
        public PlaceData Clone() => (PlaceData)MemberwiseClone();
    }

    /// <summary>The sizes are in metres, as it lies at angle 0. Made with Tools/catalog/cursed.py.</summary>
    /// <param name="Word">In the name of its spot in the game, and of the item itself.</param>
    /// <param name="Rest">How high its zero point is above what it lies on: just enough to touch nothing at the start.</param>
    /// <param name="MidX">From its zero point to its middle, and so is MidZ.</param>
    public sealed record CursedKind(string Id, string Name, string Word, float Width, float Height, float Depth, float Rest, float MidX = 0f, float MidZ = 0f)
    {
        /// <summary>Of its picture.</summary>
        public string Picture { get; } = "cursed." + Id;
    }

    /// <summary>Own: chosen by the player. Free: how far it is to the nearest wall or furniture, only for the circle.</summary>
    public readonly record struct CursedSpot(CursedKind Kind, float X, float Y, float Z, bool Own, float Free, int Floor = 0, float Angle = 0f);

    /// <summary>
    /// The seven cursed items. The game has one spot for each kind and chooses by itself which of them is there. Without a
    /// place of the player they get one by themselves.
    /// </summary>
    public static class Cursed
    {
        public static readonly CursedKind[] All =
        {
            new("circle", "Summoning circle", "Summoning", 2.09f, 0.22f, 2.09f, 0.006f), new("ouija", "Ouija board", "Ouija", 0.59f, 0.03f, 0.39f, 0.01f, 0f, -0.04f),
            new("music", "Music box", "Music", 0.1f, 0.12f, 0.1f, 0.01f, 0.01f), new("tarot", "Tarot cards", "Tarot", 0.07f, 0.02f, 0.13f, 0.012f),
            new("mirror", "Haunted mirror", "Mirror", 0.46f, 0.04f, 0.58f, 0.013f), new("voodoo", "Voodoo doll", "Voodoo", 0.24f, 0.32f, 0.1f, 0.224f, 0f, -0.01f),
            new("paw", "Monkey paw", "Monkey", 0.11f, 0.06f, 0.25f, 0.05f, -0.01f, 0.13f)
        };
        public const string Circle = "circle";
        /// <summary>A small thing, to look for a place to put it.</summary>
        private static readonly string Small = Catalog.All.First(a => a.Stands == Stands.Top && a.Width < 0.15f && a.Depth < 0.15f && a.Height < 0.2f).Id;

        public static CursedKind Get(string id) => Array.Find(All, k => k.Id == id);

        /// <summary>Which one it is, by the names of the game's spot and of what that is in.</summary>
        public static CursedKind Of(string name, string parent) => Array.Find(All, k => name.Contains(k.Word, StringComparison.OrdinalIgnoreCase)) ?? Array.Find(All, k => parent.Contains(k.Word, StringComparison.OrdinalIgnoreCase));

        public static ItemData Probe(float x = 0f, float z = 0f, int floor = 0) => new() { Asset = Small, X = x, Z = z, Floor = floor };

        /// <summary>One for every kind, in the order of <see cref="All"/>.</summary>
        public static List<CursedSpot> Spots(MapData map)
        {
            var spots = new CursedSpot[All.Length];
            var own = new bool[All.Length];
            for (int n = 0; n < All.Length; n++)
            {
                if (map.Places?.Find(p => p.Kind == All[n].Id) is not { } place || Layout.RoomAt(map, place.X, place.Z, place.Floor) == null) continue;
                bool circle = All[n].Id == Circle;
                own[n] = true;
                spots[n] = new CursedSpot(All[n], place.X, circle ? 0f : HeightAt(map, place), place.Z, true, circle ? Layout.FreeAt(map, place.X, place.Z, place.Floor) : 0f, place.Floor, place.Angle);
            }
            var round = own[0] ? (x: spots[0].X, z: spots[0].Z, free: spots[0].Free, floor: spots[0].Floor) : Layout.RoomiestSpot(map);
            if (!own[0]) spots[0] = new CursedSpot(All[0], round.x, 0f, round.z, false, round.free, round.floor);
            int left = own.Count(o => !o) - (own[0] ? 0 : 1);
            if (left == 0) return spots.ToList();
            // More than are needed, as some may be next to one that the player placed.
            var open = Layout.OpenSpots(map, All.Length * 2, round);
            var free = open.Where(o => !spots.Where((_, n) => own[n]).Any(s => s.Floor == o.floor && MathF.Abs(s.X - o.x) < 0.5f && MathF.Abs(s.Z - o.z) < 0.5f)).DefaultIfEmpty(open[0]).ToList();
            for (int n = 1, k = 0; n < All.Length; n++)
                if (!own[n]) { var (x, z, floor) = free[k++ % free.Count]; spots[n] = new CursedSpot(All[n], x, 0f, z, false, 0f, floor); }
            return spots.ToList();
        }

        /// <summary>The shelf or table at the height it was put on, or the floor when that is gone.</summary>
        private static float HeightAt(MapData map, PlaceData place)
        {
            if (place.Y < 0.03f) return 0f;
            float best = 0f;
            foreach (ItemData o in map.Items)
            {
                if (o.Floor != place.Floor || Catalog.Get(o.Asset) is not { Table: true } on || !Layout.Covers(o, place.X, place.Z, 0.05f)) continue;
                var (r, f) = Layout.Own(o, place.X, place.Z);
                foreach (Shelf s in on.Shelves)
                    if (o.Y + s.Y * o.Size is var y && MathF.Abs(y - place.Y) < MathF.Abs(best - place.Y) && r >= s.X0 * o.Size && r <= s.X1 * o.Size && f >= s.Z0 * o.Size && f <= s.Z1 * o.Size) best = y;
            }
            return best;
        }

        public static void Put(MapData map, string kind, float x, float y, float z, int floor = 0, float angle = 0f)
        {
            Reset(map, kind);
            (map.Places ??= new List<PlaceData>()).Add(new PlaceData { Kind = kind, X = x, Y = y, Z = z, Floor = floor, Angle = angle });
        }

        /// <summary>The player chose where it is.</summary>
        public static bool IsOwn(MapData map, string kind)
        {
            if (map.Places != null) foreach (PlaceData p in map.Places) if (p.Kind == kind) return true;
            return false;
        }

        /// <summary>Where the zero point of the item has to be in the game.</summary>
        public static (float x, float y, float z) ZeroOf(in CursedSpot spot)
        {
            var (sin, cos) = MathF.SinCos(spot.Angle * MathF.PI / 180f);
            CursedKind k = spot.Kind;
            return (spot.X - (k.MidX * cos + k.MidZ * sin), Layout.BaseOf(spot.Floor) + spot.Y + k.Rest, spot.Z - (k.MidZ * cos - k.MidX * sin));
        }

        /// <summary>It gets a place by itself again.</summary>
        /// <returns>False when it had one already.</returns>
        public static bool Reset(MapData map, string kind)
        {
            bool had = map.Places?.RemoveAll(p => p.Kind == kind) > 0;
            if (map.Places?.Count == 0) map.Places = null;
            return had;
        }
    }
}
