using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace MapMaker.Data
{
    /// <summary>A ready-made room. Group: Living, Kitchen, Bedroom and so on.</summary>
    public sealed record RoomPreset(string Name, string Group, MapData Room);

    /// <summary>A house to start from.</summary>
    public sealed record StartPreset(string Name, string Description, string Size, MapData Map);

    /// <summary>Ready-made rooms and houses, and turning a room into a preset. A preset is simply a map with one room at 0,0, that may have more parts.</summary>
    public static class Presets
    {
        public const string Empty = "Empty plot", First = "Small house";
        private static readonly string[] GroupOrder = { "Living", "Kitchen", "Dining", "Bedroom", "Kids", "Bathroom", "Hallway", "Work", "Hobby", "Utility", "Garage" };
        private static List<RoomPreset> _rooms;
        private static List<StartPreset> _starts;

        /// <summary>What couldn't be read of the files in the mod: those lines are left out.</summary>
        public static List<TextNote> Notes { get; } = new();

        /// <summary>From Data/rooms, read the first time they are needed; by group and name.</summary>
        public static IReadOnlyList<RoomPreset> Rooms => _rooms ??= Files("rooms").Select(f => RoomText.Read(f.name, f.text)).Where(Usable)
            .Select(r => new RoomPreset(r.Map.Name, r.Group == "" ? "Other" : r.Group, r.Map)).DistinctBy(r => r.Name)
            .OrderBy(r => Array.IndexOf(GroupOrder, r.Group) is var n && n < 0 ? 99 : n).ThenBy(r => r.Group, StringComparer.Ordinal).ThenBy(r => r.Name, StringComparer.Ordinal).ToList();

        /// <summary>From Data/houses, from small to big; the first one is an empty plot.</summary>
        public static IReadOnlyList<StartPreset> Starts => _starts ??= Files("houses").Select(f => RoomText.Read(f.name, f.text, RoomNamed)).Where(Usable).DistinctBy(h => h.Map.Name).Select(WithWindows)
            .OrderBy(h => Size(h.Map)).Select(h => new StartPreset(h.Map.Name, h.About, $"{h.Map.Rooms.Count} rooms, {Size(h.Map):0} m2{(Floors.Used(h.Map).Count is var floors && floors > 1 ? $", {floors} floors" : "")}", h.Map))
            .Prepend(new StartPreset(Empty, "Draw your own rooms", "", new MapData { Name = "My map" })).ToList();

        /// <summary>Hiding places to put down, from Data/spots: each as somebody saves an own one. They are made to stand with their back to a wall.</summary>
        public static IReadOnlyList<MapData> Spots => _spots ??= Files("spots").Select(f => MapFile.Read(f.text)).OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
        private static List<MapData> _spots;

        public static MapData RoomNamed(string name) => Rooms.FirstOrDefault(r => r.Name == name)?.Room;

        /// <summary>A new map from one of the houses; an empty one when there is no house with that name.</summary>
        public static MapData Start(string name) => MapFile.Copy((Starts.FirstOrDefault(s => s.Name == name) ?? Starts[0]).Map);

        private static float Size(MapData map) => map.Rooms.Sum(r => r.Width * r.Depth);

        private static TextMap WithWindows(TextMap house) { HouseWindows.Add(house.Map); return house; }

        private static bool Usable(TextMap read) { Notes.AddRange(read.Notes); return read.Usable; }

        private static IEnumerable<(string name, string text)> Files(string folder)
        {
            string start = $"MapMaker.{folder}.";
            Assembly mod = typeof(Presets).Assembly;
            foreach (string name in mod.GetManifestResourceNames().Where(n => n.StartsWith(start, StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal))
            {
                using var reader = new StreamReader(mod.GetManifestResourceStream(name));
                yield return (name[start.Length..], reader.ReadToEnd());
            }
        }

        /// <summary>The room with its items and light switches, moved to 0,0. Doors stay behind: they depend on the rooms around it.</summary>
        public static MapData FromRoom(MapData map, RoomData room)
        {
            var preset = new MapData { Name = room.Name };
            List<RoomData> tiles = Shape.Tiles(map, room);
            preset.Rooms.AddRange(tiles);
            preset.Items.AddRange(map.Items.Where(i => tiles.Exists(t => Layout.IsIn(map, t, i))));
            preset.WallParts.AddRange(map.WallParts.Where(p => p.Kind == WallKind.Switch && tiles.Contains(Layout.RoomOf(map, p))));
            preset = MapFile.Copy(preset);
            Area all = Shape.Around(tiles);
            foreach (ItemData item in preset.Items) { item.X -= all.X0; item.Z -= all.Z0; item.Floor = 0; }
            foreach (WallPart part in preset.WallParts) { part.X -= all.X0; part.Z -= all.Z0; part.Floor = 0; }
            foreach (RoomData tile in preset.Rooms) { tile.X -= all.X0; tile.Z -= all.Z0; tile.Floor = 0; }
            return preset;
        }

        /// <summary>Every room of the map as a preset called "Kitchen (My house)". A second kitchen gets a number, and the same one every time: by the order in which they were made.</summary>
        public static List<MapData> AllRooms(MapData map)
        {
            var made = new List<MapData>();
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase); // for Windows "Hall" and "hall" are one file
            foreach (RoomData room in Shape.Mains(map).OrderBy(r => r.Id))
            {
                MapData preset = FromRoom(map, room);
                string name = NameOf(room.Name, "", map.Name);
                for (int n = 2; !taken.Add(MapStore.FileName(name)); n++) name = NameOf(room.Name, $" {n}", map.Name);
                preset.Name = name;
                made.Add(preset);
            }
            return made;
        }

        /// <summary>Both names, with as much of each as fits; the shorter one leaves its place to the other.</summary>
        private static string NameOf(string room, string number, string map)
        {
            int both = MapFile.MaxName - number.Length - 3, half = both / 2;
            string from = Short(map, Math.Max(half, both - room.Length));
            return $"{Short(room, both - from.Length)}{number} ({from})";
        }

        /// <summary>The end stays: that is where names such as "My house 1" and "My house 2" differ.</summary>
        private static string Short(string name, int most) => name.Length <= most ? name : $"{name[..(most - 6)].TrimEnd()}~{name[^5..].TrimStart()}";

        /// <summary>Adds a preset with its south-west corner at the given place.</summary>
        public static RoomData Place(MapData map, MapData preset, float x, float z, int floor = 0)
        {
            MapData copy = MapFile.Copy(preset);
            RoomData room = copy.Rooms[0];
            string name = FreeName(map, room.Name);
            foreach (RoomData tile in copy.Rooms)
            {
                (tile.X, tile.Z, tile.Name, tile.Floor) = (tile.X + x, tile.Z + z, name, floor);
                (tile.Id, tile.PartOf) = (map.TakeId(), tile == room ? 0 : room.Id);
                map.Rooms.Add(tile);
            }
            var switches = new Dictionary<int, int>();
            foreach (WallPart part in copy.WallParts.Where(p => p.Kind == WallKind.Switch))
            {
                part.Floor = floor;
                part.X += x;
                part.Z += z;
                switches[part.Id] = map.TakeId();
                part.Id = switches[part.Id];
                map.WallParts.Add(part);
            }
            var numbers = copy.Items.ToDictionary(i => i.Id, _ => map.TakeId());
            Hideout.Renumber(copy.Items, numbers);
            foreach (ItemData item in copy.Items)
            {
                item.Switches = item.Switches?.Select(s => switches[s]).ToArray();
                item.Floor = floor;
                item.X += x;
                item.Z += z;
                item.Id = numbers[item.Id];
                map.Items.Add(item);
            }
            return room;
        }

        public static string FreeName(MapData map, string name)
        {
            string basis = name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9', ' '), free = name;
            if (basis == "") basis = name;
            for (int n = 2; map.Rooms.Any(r => r.Name == free); n++) free = $"{basis} {n}";
            return free;
        }
    }
}
