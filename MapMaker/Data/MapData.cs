using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MapMaker.Data
{
    /// <summary>What can sit on the line of a wall. Open: the wall is gone there. Switch: a light switch the player placed.</summary>
    public enum WallKind { Door, Passage, Closet, Breaker, Window, Open, Switch }

    /// <summary>How a lamp among the furniture is switched. Room: with the switch of its room. Own: by clicking the lamp itself. Switches: with the switches it names.</summary>
    public enum LampControl { Room, Own, Switches }

    /// <summary>One custom map. Metres, in Test_Level's own coordinates, so nothing has to be converted when it's played.</summary>
    public sealed class MapData
    {
        /// <summary>1: items in quarter turns. 2: any angle, size, own name and pack. 3: windows, open walls, switches, and what is around the house.</summary>
        /// <summary>Usual: what every version since 0.5 reads. Newest: with a moved truck or environment, or surroundings of now, which older versions would lose without a word.</summary>
        public const int UsualFormat = 3, NewestFormat = 10;
        public int Format { get; set; } = UsualFormat;
        /// <summary>As old as can be, so that friends with an older version can open it: 4 knows a moved truck and garden, 5 garage doors,
        /// 6 own colours, and switches with their own height or look, 7 curtains, double doors, more fuse boxes and own hiding places,
        /// 8 hiding places in which something turns, and closets with a colour, 9 what <see cref="NeedsNewest"/> names, 10 textures in another size.</summary>
        internal int NeededFormat => HasSizes ? 10 : NeedsNewest ? 9 : Items.Exists(i => i.Turned != 0f) || WallParts.Exists(p => p.Kind == WallKind.Closet && p.Tint != null) ? 8 : WallParts.Exists(p => p.Curtain != null || Doors.IsDouble(p) || p.Kind == WallKind.Breaker && p.Style != null)
            || WallParts.FindAll(p => p.Kind == WallKind.Breaker).Count > 1 || Items.Exists(Hideout.Is) ? 7 : Rooms.Exists(r => r.WallTint != null || r.GroundTint != null || r.CeilingTint != null)
            || WallParts.Exists(p => p.Tint != null || p.Kind == WallKind.Switch && (p.Sill != 0f || p.Style != null)) || Items.Exists(i => i.Tint != null) ? 6 :
            WallParts.Exists(Doors.IsGarage) ? 5 : Truck != null || Around != null || Outlook != 0 ? 4 : UsualFormat;
        /// <summary>Any colour, a colour for one wall, small rooms, the inside of a closet, a moved curtain, and things that can be picked up or walked through.
        /// Also what older versions would change by themselves: openings under 0.9 m, and parts of one room that share less than a metre.</summary>
        private bool NeedsNewest => Rooms.Exists(r => r.SideTints != null || r.Width < 1.5f || r.Depth < 1.5f || Paints.IsOwn(r.WallTint) || Paints.IsOwn(r.GroundTint) || Paints.IsOwn(r.CeilingTint))
            || Rooms.Exists(r => r.PartOf != 0) && Shape.IsNarrow(this) || WallParts.Exists(p => p.CurtainOut != 0f || p.Width is > 0f and < 0.895f && Layout.CanWiden(p.Kind) || p.InWall != null || p.InWallTint != null || p.InGround != null || p.InGroundTint != null || Paints.IsOwn(p.Tint))
            || Items.Exists(i => i.Pickup != null || i.NoCollide || Paints.IsOwn(i.Tint));
        private bool HasSizes => ShellSize != 0f || Rooms.Exists(r => r.WallSize != 0f || r.GroundSize != 0f || r.CeilingSize != 0f || r.SideSizes != null) || WallParts.Exists(p => p.InWallSize != 0f || p.InGroundSize != 0f);
        public string Name { get; set; } = "New map";
        public int NextId { get; set; } = 1;
        /// <summary>Who made it, only when they filled in a name; for on the card when it is shared.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Maker { get; set; }
        /// <summary>What is around the house, such as a street or a forest; empty: bare ground, as before format 3.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Surroundings { get; set; }
        /// <summary>The look of the outer walls; empty: as inside.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Shell { get; set; }
        /// <summary>How big the pattern of those is, see <see cref="TextureSize"/>.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float ShellSize { get; set; }
        /// <summary>The kind of roof; empty: none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Roof { get; set; }
        /// <summary>How much light there is without lamps: 1 is as until 0.7.0-test6. Null: the usual amount.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float? Night { get; set; }
        /// <summary>How bright the whole map is, see <see cref="RoomLight.Whole"/>. Null: the usual amount.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float? Bright { get; set; }
        /// <summary>Own places for cursed items, see <see cref="Cursed"/>; the others are placed by themselves.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public List<PlaceData> Places { get; set; }
        /// <summary>The way the surroundings are made: 0 as until 0.8.0-test24, so that a map from then looks the same; see <see cref="Surroundings.Newest"/>.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Outlook { get; set; }
        /// <summary>Trees and other things around the house that come by themselves and that the player doesn't want there. See <see cref="Surroundings.KeyOf"/>.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public List<string> Without { get; set; }
        /// <summary>How many plants there are around the house: 1 is as the surroundings have it. Null: that many.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float? Plants { get; set; }
        /// <summary>Where the truck stands, see <see cref="TruckPlace"/>. Null: at its usual place.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public MovedData Truck { get; set; }
        /// <summary>How far the road, the trees, the neighbours and all else around the house were moved. Null: not.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public MovedData Around { get; set; }
        public List<RoomData> Rooms { get; set; } = new();
        public List<WallPart> WallParts { get; set; } = new();
        public List<ItemData> Items { get; set; } = new();

        public int TakeId() => NextId++;

        /// <summary>The same map with other items, for looking only.</summary>
        internal MapData Showing(List<ItemData> items)
        {
            if (items == Items) return this;
            var other = (MapData)MemberwiseClone();
            other.Items = items;
            return other;
        }

        /// <summary>A second one with the same numbers, so that what is selected stays selected.</summary>
        public MapData Clone()
        {
            var copy = (MapData)MemberwiseClone();
            copy.Rooms = Rooms.ConvertAll(r => r.Clone());
            copy.WallParts = WallParts.ConvertAll(p => p.Clone());
            copy.Items = Items.ConvertAll(i => i.Clone());
            copy.Places = Places?.ConvertAll(p => p.Clone());
            (copy.Truck, copy.Around) = (Truck?.Clone(), Around?.Clone());
            copy.Without = Without == null ? null : new List<string>(Without);
            return copy;
        }
    }

    public sealed class RoomData
    {
        public int Id { get; set; }
        public string Name { get; set; } = "Room";
        /// <summary>0 is the ground floor, -1 the basement, 1 and 2 are above it. See <see cref="Floors"/>.</summary>
        public int Floor { get; set; }
        /// <summary>The south-west corner; the room lies between the middles of its walls.</summary>
        public float X { get; set; }
        public float Z { get; set; }
        public float Width { get; set; } = 4f;
        public float Depth { get; set; } = 4f;
        public string Wall { get; set; } = "offwhite";
        public string Ground { get; set; } = "wood";
        /// <summary>Empty: the usual one.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Ceiling { get; set; }
        /// <summary>Walls with a look of their own: north, east, south, west; empty ones are as Wall. Never changed in place, always replaced.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string[] Sides { get; set; }
        /// <summary>It gets no ceiling lamps and switch by itself: the player places them.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool OwnLight { get; set; }
        /// <summary>The switch it gets by itself isn't there, as long as another one hangs in it for the same lamps: it was moved or removed.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool NoSwitch { get; set; }
        /// <summary>How many ceiling lamps; null: as many as its size needs. With 0 the switch stays, for lamps the player places.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int? Lamps { get; set; }
        /// <summary>Which ceiling lamp of the catalogue; empty: the usual one.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string LampStyle { get; set; }
        /// <summary>1 is as in the game's houses; 0: not chosen, so 1.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float LampBright { get; set; }
        /// <summary>One of <see cref="RoomLight.Tints"/>; empty: warm.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string LampColour { get; set; }

        /// <summary>The number of the room this is a part of, for rooms that aren't a simple rectangle; 0: it is a room itself. See <see cref="Shape"/>.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int PartOf { get; set; }

        /// <summary>Own colours over the look of the walls, floor and ceiling: one of <see cref="Paints"/>; empty: as it is.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string WallTint { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string GroundTint { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string CeilingTint { get; set; }
        /// <summary>Walls with a colour of their own, in the order of <see cref="Sides"/>. Empty: as WallTint; <see cref="Paints.None"/>: no colour. Never changed in place, always replaced.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string[] SideTints { get; set; }
        /// <summary>How big the pattern is on the walls, floor and ceiling, see <see cref="TextureSize"/>.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float WallSize { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float GroundSize { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float CeilingSize { get; set; }
        /// <summary>Walls with a size of their own, in the order of <see cref="Sides"/>; 0: as WallSize. Never changed in place, always replaced.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float[] SideSizes { get; set; }

        [JsonIgnore] public Glow Glow => new(LampBright, LampColour);
        [JsonIgnore] public float East => X + Width;
        [JsonIgnore] public float North => Z + Depth;
        [JsonIgnore] public float MiddleX => X + Width / 2f;
        [JsonIgnore] public float MiddleZ => Z + Depth / 2f;
        /// <param name="side">0 north, 1 east, 2 south, 3 west.</param>
        public string WallOn(int side) => Sides?[side] ?? Wall;
        /// <summary>The colour over that wall, or null.</summary>
        public string WallTintOn(int side) => SideTints?[side] is { } own ? own == Paints.None ? null : own : WallTint;
        /// <summary>How big the pattern on that wall is; 1 is as in the game.</summary>
        public float WallSizeOn(int side) => TextureSize.Of(SideSizes?[side] is > 0f and var own ? own : WallSize);
        /// <summary>Seen from above: this doesn't look at the floor.</summary>
        public bool Contains(float x, float z) => x > X && x < East && z > Z && z < North;
        public bool Contains(ItemData item) => item.Floor == Floor && Contains(item.X, item.Z);
        public RoomData Clone() => (RoomData)MemberwiseClone();
    }

    public sealed class WallPart
    {
        public int Id { get; set; }
        /// <summary>As <see cref="RoomData.Floor"/>.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Floor { get; set; }
        public WallKind Kind { get; set; }
        /// <summary>True for a wall that runs north-south (along Z).</summary>
        public bool AlongZ { get; set; }
        /// <summary>The middle, on the wall's line.</summary>
        public float X { get; set; }
        public float Z { get; set; }
        /// <summary>Doors: turned around. Breaker and switch: hang on the wall's other side.</summary>
        public bool Flip { get; set; }
        /// <summary>Passages, open walls and windows: how wide, in metres; 0 is the usual width.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Width { get; set; }
        /// <summary>Passages and windows: how high; 0 is as high as a door, or as the window usually is.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Height { get; set; }
        /// <summary>Windows: how high its underside is above the floor; 0 is as in the game. Switches: how high they hang; 0 is <see cref="Layout.UsualSwitch"/>.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Sill { get; set; }
        /// <summary>Windows: how many quarter turns it hangs from upright, clockwise from inside the house.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Roll { get; set; }
        /// <summary>Windows: its inside looks outside.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Back { get; set; }
        /// <summary>Doors: the hinge is on the other side of the doorway. It still opens to the same room. Windows: left and right changed places.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Mirror { get; set; }
        /// <summary>Which door, window, switch or breaker; empty: the usual one.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Style { get; set; }
        /// <summary>Windows: which curtain hangs at it; empty: none.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Curtain { get; set; }
        /// <summary>Doors: an own colour, one of <see cref="Paints"/>; empty: as it is.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Tint { get; set; }
        /// <summary>Closets: the look and colour of the walls and floor in it. Without a look: as its room.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string InWall { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string InWallTint { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string InGround { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string InGroundTint { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float InWallSize { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float InGroundSize { get; set; }
        /// <summary>Windows: how much further into the room its curtain hangs than usual, in metres; below 0 it is closer to the window.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float CurtainOut { get; set; }

        [JsonIgnore] public float Line { get => AlongZ ? X : Z; set { if (AlongZ) X = value; else Z = value; } }
        [JsonIgnore] public float At { get => AlongZ ? Z : X; set { if (AlongZ) Z = value; else X = value; } }
        public WallPart Clone() => (WallPart)MemberwiseClone();
    }

    public sealed class ItemData
    {
        public int Id { get; set; }
        /// <summary>As <see cref="RoomData.Floor"/>. Stairs are on the lower one of their two floors.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Floor { get; set; }
        public string Asset { get; set; } = "";
        public float X { get; set; }
        public float Z { get; set; }
        /// <summary>Height of its underside above its own floor.</summary>
        public float Y { get; set; }
        /// <summary>Degrees, clockwise from above.</summary>
        public float Angle { get; set; }
        /// <summary>1 is as big as in the game.</summary>
        public float Size { get; set; } = 1f;
        /// <summary>Own name for in the list; empty: the name of the asset.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Name { get; set; }
        /// <summary>The game's map it comes from; empty: Test_Level.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Pack { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public LampControl Control { get; set; }
        /// <summary>The wall parts that switch it. Two or more: each of them turns it on and off. Never changed in place, always replaced.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int[] Switches { get; set; }
        /// <summary>Lamps: 1 is as in the game; 0: not chosen, so 1.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Bright { get; set; }
        /// <summary>Lamps: one of <see cref="RoomLight.Tints"/>; empty: its own.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Colour { get; set; }
        /// <summary>Left and right are swapped, as in a mirror.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Mirror { get; set; }
        /// <summary>An own colour over its look: one of <see cref="Paints"/>; empty: as it is.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Tint { get; set; }
        /// <summary>A click in the 3D picture goes past it, and it can't be moved or removed.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Locked { get; set; }
        /// <summary>Only of a <see cref="Barrier"/>: its width, height and depth, and whom it stops. Never changed in place, always replaced.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float[] Box { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string Stops { get; set; }
        /// <summary>The number of the box of the own hiding place it is a part of, or 0; and when it is there. See <see cref="Hideout"/>.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Hide { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public HideState Only { get; set; }
        /// <summary>A part that is always there: how many degrees it is turned when the game blocked the place; 0: it stays as it is.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public float Turned { get; set; }
        /// <summary>Whether players can pick it up. Null: as in the game.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool? Pickup { get; set; }
        /// <summary>Players, things and the ghost go through it.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool NoCollide { get; set; }
        [JsonIgnore] public Glow Glow => new(Bright, Colour);
        /// <summary>Quarter turns of format 1; only read, and turned into an angle.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Turn { get; set; }

        public ItemData Clone() => (ItemData)MemberwiseClone();
    }

    public sealed class MapFileException : Exception
    {
        public MapFileException(string message) : base(message) { }
    }

    /// <summary>
    /// Reads and writes maps. A map may come from somebody else, so everything that is read is checked: size, amounts,
    /// numbers and text. Assets are only names from the catalogue, never file paths.
    /// </summary>
    public static class MapFile
    {
        public const int MaxBytes = 1024 * 1024, MaxRooms = 60, MaxWallParts = 300, MaxItems = 600, MaxName = 40, MaxSwitches = 8, MaxLamps = 8, MaxWithout = 400;
        public const float SmallestItem = 0.25f, BiggestItem = 4f, LeastCurtainOut = -0.1f, MostCurtainOut = 0.5f;
        private static readonly JsonSerializerOptions Options = new()
        {
            WriteIndented = true, MaxDepth = 8, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false) }
        };

        public static string Write(MapData map)
        {
            map.Format = map.NeededFormat;
            return JsonSerializer.Serialize(map, Options);
        }

        public static MapData Copy(MapData map) => Read(Write(map));

        public static MapData Read(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new MapFileException("The file is empty");
            if (Encoding.UTF8.GetByteCount(json) > MaxBytes) throw new MapFileException("The file is too big for a map");
            MapData map;
            try { map = JsonSerializer.Deserialize<MapData>(json, Options); }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException) { throw new MapFileException("This isn't a map file, or it is damaged"); }
            if (map == null) throw new MapFileException("The file is empty");
            if (map.Format > MapData.NewestFormat) throw new MapFileException("This map was made with a newer Map Maker");
            if (map.Format < 1) throw new MapFileException("This isn't a map file");
            if (map.Rooms == null || map.WallParts == null || map.Items == null
                || map.Rooms.Contains(null) || map.WallParts.Contains(null) || map.Items.Contains(null)) throw new MapFileException("The map is damaged");
            if (map.Rooms.Count > MaxRooms) throw new MapFileException($"The map has more than {MaxRooms} rooms");
            if (map.WallParts.Count > MaxWallParts) throw new MapFileException($"The map has more than {MaxWallParts} doors and other wall parts");
            if (map.Items.Count > MaxItems) throw new MapFileException($"The map has more than {MaxItems} items");

            map.Name = CleanName(map.Name, "Map");
            map.Maker = Word(map.Maker);
            (map.Surroundings, map.Shell, map.Roof) = (Word(map.Surroundings), Word(map.Shell), Word(map.Roof));
            map.ShellSize = map.Shell == null ? 0f : TextureSize.Whole(map.ShellSize);
            if (map.Night is { } night) map.Night = float.IsFinite(night) ? Math.Clamp(night, 0f, RoomLight.MostNight) : null;
            if (map.Bright is { } whole) map.Bright = float.IsFinite(whole) ? Math.Clamp(whole, RoomLight.LeastWhole, RoomLight.MostWhole) : null;
            if (map.Plants is { } plants) map.Plants = float.IsFinite(plants) ? Math.Clamp(plants, 0f, Surroundings.MostPlants) : null;
            map.Outlook = map.Surroundings == null ? 0 : Math.Clamp(map.Outlook, 0, Data.Surroundings.Newest);
            map.Truck = Data.Surroundings.CleanTruck(map.Truck);
            map.Around = Data.Surroundings.CleanAround(map.Around);
            if (map.Places != null) map.Places = map.Places.Where(p => p != null && Cursed.Get(p.Kind) != null && Floors.Exists(p.Floor) && Near(p.X) && Near(p.Z) && p.Y >= 0f && p.Y <= Layout.Height).GroupBy(p => p.Kind).Select(g => g.First()).ToList() is { Count: > 0 } places ? places : null;
            map.Places?.ForEach(p => p.Angle = float.IsFinite(p.Angle) ? Layout.Degrees(p.Angle) : 0f);
            if (map.Without != null) map.Without = map.Without.Where(w => w is { Length: > 0 and < 60 }).Distinct().Take(MaxWithout).ToList() is { Count: > 0 } without ? without : null;
            foreach (RoomData room in map.Rooms)
            {
                room.Name = CleanName(room.Name, "Room");
                if (room.Lamps is { } lamps) room.Lamps = Math.Clamp(lamps, 0, MaxLamps);
                room.LampStyle = Wiring.IsCeilingLamp(room.LampStyle) ? room.LampStyle : null;
                (room.LampBright, room.LampColour) = (Brightness(room.LampBright), RoomLight.Tint(room.LampColour)?.Id);
                if (!Near(room.X) || !Near(room.Z) || !(room.Width >= Layout.MinRoom - 0.002f && room.Width <= Layout.MaxRoom + 0.002f)
                    || !(room.Depth >= Layout.MinRoom - 0.002f && room.Depth <= Layout.MaxRoom + 0.002f)) throw new MapFileException($"Room \"{room.Name}\" has an impossible place or size");
                if (!Floors.Exists(room.Floor)) throw new MapFileException($"Room \"{room.Name}\" is on a floor that can't be");
                room.Wall = Looks.Wall(room.Wall).Id;
                room.Ground = Looks.Ground(room.Ground).Id;
                if (room.Ceiling != null) room.Ceiling = Looks.Ceiling(room.Ceiling).Id;
                (room.WallTint, room.GroundTint, room.CeilingTint) = (Paints.Clean(room.WallTint), Paints.Clean(room.GroundTint), Paints.Clean(room.CeilingTint));
                if (room.Sides != null) room.Sides = room.Sides.Length == 4 ? Array.ConvertAll(room.Sides, s => s == null ? null : Looks.Wall(s).Id) : null;
                room.SideTints = room.SideTints is { Length: 4 } && Array.ConvertAll(room.SideTints, t => t == Paints.None ? t : Paints.Clean(t)) is var tints && Array.Exists(tints, t => t != null) ? tints : null;
                (room.WallSize, room.GroundSize, room.CeilingSize) = (TextureSize.Whole(room.WallSize), TextureSize.Whole(room.GroundSize), TextureSize.Whole(room.CeilingSize));
                room.SideSizes = room.SideSizes is { Length: 4 } && Array.ConvertAll(room.SideSizes, TextureSize.Clean) is var sizes && Array.Exists(sizes, s => s != 0f) ? sizes : null;
            }
            foreach (WallPart part in map.WallParts)
            {
                if (!Near(part.X) || !Near(part.Z) || !Enum.IsDefined(part.Kind) || !Floors.Exists(part.Floor) || !(part.Width >= 0f && part.Width <= Layout.MaxRoom)) throw new MapFileException("A door or other wall part is damaged");
                part.Style = Word(part.Style);
                (part.Roll, part.Back) = part.Kind == WallKind.Window ? (part.Roll & 3, part.Back) : (0, false);
                if (part.Kind == WallKind.Window) Windows.Resize(part, Windows.SizeOf(part));
                else
                {
                    part.Sill = part.Kind == WallKind.Switch && part.Sill > 0f && float.IsFinite(part.Sill) ? Math.Clamp(part.Sill, Layout.LeastSwitch, Layout.MostSwitch) : 0f;
                    part.Height = part.Kind == WallKind.Passage && part.Height > 0f && float.IsFinite(part.Height) ? Math.Clamp(part.Height, Layout.LeastHigh, Layout.MostHigh) : 0f;
                }
                part.Tint = part.Kind is WallKind.Door or WallKind.Closet ? Paints.Clean(part.Tint) : null;
                part.Curtain = part.Kind == WallKind.Window ? Word(part.Curtain) : null;
                bool closet = part.Kind == WallKind.Closet;
                (part.InWall, part.InWallTint) = (closet && part.InWall != null ? Looks.Wall(part.InWall).Id : null, closet ? Paints.Clean(part.InWallTint) : null);
                (part.InGround, part.InGroundTint) = (closet && part.InGround != null ? Looks.Ground(part.InGround).Id : null, closet ? Paints.Clean(part.InGroundTint) : null);
                (part.InWallSize, part.InGroundSize) = closet ? (TextureSize.Clean(part.InWallSize), TextureSize.Clean(part.InGroundSize)) : (0f, 0f);
                part.CurtainOut = part.Curtain != null && float.IsFinite(part.CurtainOut) ? MathF.Round(Math.Clamp(part.CurtainOut, LeastCurtainOut, MostCurtainOut) * 100f) / 100f : 0f;
                part.Mirror &= part.Kind is WallKind.Door or WallKind.Window;
            }
            foreach (ItemData item in map.Items)
            {
                if (!Near(item.X) || !Near(item.Z) || !(item.Y >= 0f && item.Y <= Layout.Height)) throw new MapFileException("An item has an impossible place");
                if (!Floors.Exists(item.Floor)) throw new MapFileException("An item is on a floor that can't be");
                item.Asset = CleanName(item.Asset, "?");
                if (map.Format == 1) item.Angle = (item.Turn ?? 0) % 4 * 90f;
                item.Turn = null;
                if (!float.IsFinite(item.Angle)) throw new MapFileException("An item has an impossible angle");
                item.Angle = Layout.Degrees(item.Angle);
                if (!(item.Size >= SmallestItem && item.Size <= BiggestItem)) throw new MapFileException("An item has an impossible size");
                item.Name = CleanName(item.Name, "") is { Length: > 0 } own ? own : null;
                item.Pack = Word(item.Pack);
                item.Tint = Paints.Clean(item.Tint);
                if (Stairs.Is(item)) Stairs.Straighten(item);
                (item.Bright, item.Colour) = (Brightness(item.Bright), RoomLight.Tint(item.Colour)?.Id);
                if (!Enum.IsDefined(item.Control) || item.Switches is { Length: > MaxSwitches }) throw new MapFileException("A lamp is damaged");
                if (!Enum.IsDefined(item.Only)) throw new MapFileException("A hiding spot is damaged");
                if (!float.IsFinite(item.Turned)) throw new MapFileException("A hiding spot is damaged");
                item.Turned = Hideout.Turn(item.Turned);
                if (Hideout.Is(item))
                {
                    if (item.Box is { Length: not 3 }) throw new MapFileException("A hiding spot is damaged");
                    float[] box = Barrier.BoxOf(item);
                    (item.Box, item.Stops, item.Size, item.Mirror) = (Hideout.Sized(box[0], box[1], box[2]), null, 1f, false);
                }
                else if (!Barrier.Is(item)) (item.Box, item.Stops) = (null, null);
                else
                {
                    if (item.Box is { Length: not 3 }) throw new MapFileException("An invisible wall is damaged");
                    if (item.Box is { } box) item.Box = Barrier.Sized(box[0], box[1], box[2]);
                    if (item.Stops is not (Barrier.Players or Barrier.Ghost)) item.Stops = null;
                    (item.Size, item.Mirror) = (1f, false);
                }
            }
            map.Format = map.NeededFormat;
            // Numbers are only used inside the map; new ones are safer than checking them.
            map.NextId = 1;
            var switches = new Dictionary<int, int>();
            // What a room is a part of has to be a room itself.
            var mains = new Dictionary<int, RoomData>();
            foreach (RoomData room in map.Rooms) if (room.PartOf == 0) mains.TryAdd(room.Id, room);
            var partOf = map.Rooms.ConvertAll(r => r.PartOf != 0 && mains.TryGetValue(r.PartOf, out RoomData main) && main.Floor == r.Floor ? main : null);
            foreach (RoomData room in map.Rooms) room.Id = map.TakeId();
            for (int n = 0; n < partOf.Count; n++) map.Rooms[n].PartOf = partOf[n]?.Id ?? 0;
            foreach (WallPart part in map.WallParts)
            {
                int old = part.Id;
                part.Id = map.TakeId();
                if (part.Kind == WallKind.Switch) switches.TryAdd(old, part.Id);
            }
            foreach (ItemData item in map.Items)
                item.Switches = item.Switches?.Where(switches.ContainsKey).Select(s => switches[s]).Distinct().ToArray() is { Length: > 0 } known ? known : null;
            var boxes = new Dictionary<int, int>();
            foreach (ItemData item in map.Items)
            {
                int old = item.Id;
                item.Id = map.TakeId();
                if (old != 0 && Hideout.Is(item)) boxes.TryAdd(old, item.Id);
            }
            Hideout.Renumber(map.Items, boxes);
            Hideout.Tidy(map);
            map.Items.ForEach(Handling.Clean); // now that it is known what belongs to a hiding place
            map.Format = map.NeededFormat;
            return map;
        }

        private static float Brightness(float value) => value > 0f && float.IsFinite(value) ? Math.Clamp(value, Glow.Least, Glow.Most) : 0f;

        private static string Word(string text) => CleanName(text, "") is { Length: > 0 } word ? word : null;

        private static bool Near(float value) => value >= -200f && value <= 200f; // also false for "not a number"

        /// <summary>Text that is safe to show: no control characters, and no &lt; &gt; that Unity would read as markup.</summary>
        public static string CleanName(string name, string fallback, int most = MaxName)
        {
            string clean = new string((name ?? "").Where(c => !char.IsControl(c) && !char.IsSurrogate(c) && c != '<' && c != '>').ToArray()).Trim();
            if (clean.Length > most) clean = clean[..most].Trim();
            return clean == "" ? fallback : clean;
        }
    }
}
