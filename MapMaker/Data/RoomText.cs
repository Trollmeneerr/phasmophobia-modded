using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>Something about a room or house file. Broken: the line can't be used. Otherwise it's a mistake in the room itself.</summary>
    public sealed record TextNote(string File, int Line, bool Broken, string Text)
    {
        public override string ToString() => $"{File}:{Line}: {(Broken ? "ERROR " : "")}{Text}";
    }

    /// <summary>What was read from a file. Lines: from the number of a room, item or wall part to the line that made it.</summary>
    public sealed class TextMap
    {
        public MapData Map { get; } = new();
        public string Group = "", About = "";
        public readonly List<TextNote> Notes = new();
        public readonly Dictionary<int, int> Lines = new();
        /// <summary>What a house got by itself because the file doesn't say it.</summary>
        public List<string> Added = new();
        public bool House;
        /// <summary>There is something to use, also when some lines couldn't be read.</summary>
        public bool Usable;
    }

    /// <summary>
    /// Rooms and houses as short texts, one file each: Data/rooms/*.txt and Data/houses/*.txt. Heights, angles and distances
    /// to walls come from <see cref="Placing"/>, so an author only says where a thing belongs. Try them without the game:
    /// dotnet run --project MapMaker/Tools/roomcheck
    ///
    /// General: one thing per line, words with spaces between them, # starts a comment. Metres with a point (1.5). Places in
    /// a room are measured from its south-west corner, x to the east and z to the north; wall middles are the edges, so
    /// the floor starts at 0.1. N is north. An asset is its id in catalog.tsv.
    ///
    /// ROOM FILE
    ///   room Living room | group Living | 6 x 5 | wall cream | floor carpet      sizes in steps of 0.5, from 1.5 to 16
    ///   sofa wall N 2.0             back against the north wall, its middle 2.0 from the west end (W and E walls: from the
    ///                               south end). Without a number: in the middle. Wall things hang at their usual height
    ///   lamp corner NE              back to the first wall (N), pushed against the second (E). EN: back to the east wall
    ///   cab4 beside sink right      touching it, same wall and front in line. left or right as you see it, standing before it;
    ///                               a number after it leaves that much space
    ///   picture above sofa 0.2      on the wall behind it, over its middle or 0.2 to your right; higher than usual when it has to be
    ///   chair before desk           at its front, turned to it; at a table a bit under it. Or at another side: front, back, left,
    ///                               right (seen from its front) or N E S W; then a number to shift it from the middle of that side
    ///   chair at 2.0 1.5 face N     free in the room; face: N NE E SE S SW W NW, degrees, or a thing (face tv). Without
    ///                               face a chair turns to the table it's at, and other things look south
    ///   cup on table 0.2 -0.1       on the last placed table: 0.2 to the right and 0.1 to you, as you stand before it (second
    ///                               number: away from you). Without numbers: in the middle. It never sticks out over the edge
    ///   book on bookcase shelf 2    the second shelf from below; without it the highest
    ///   chandelier ceiling 3 2.5    against the ceiling; without numbers in the middle of the room
    ///   Options at the end of any item line, in any order:
    ///     turn 15      degrees clockwise on top of the angle it gets by itself
    ///     size 1.2     0.25 to 4 times as big as in the game
    ///     height 1.4   its underside above the floor, instead of what it gets by itself
    ///     gap 0.5      with before: space between them
    ///     as big       a name for on, beside, before and face. Without it use the asset's id, or a part of it: the last one counts
    ///
    ///   Looks are the ids in looks.tsv. On the first line also: ceiling office, and wall N brick for one wall only.
    ///
    /// HOUSE FILE
    ///   house Small house | For one or two players
    ///   put Living room at 8 9      a room from the library, its south-west corner there. Steps of 0.5; the plot is x 7 to 37, z -9 to 33
    ///   put Kitchen at 10.5 13.5 turn 90 name Kitchen 2 wall brick floor wood      options: turned clockwise, own name and looks
    ///   room Study | 3 x 4 | at 14 9 | wall red | floor wood      an own room
    ///   desk wall N                 items after a put or room line go in that room, as it stands in the house
    ///   door 8 11.5                 on the nearest wall; also: passage X Z (wide opening between rooms), closet X Z (hiding place,
    ///                               needs an empty metre behind the wall), breaker X Z (one, on the side of the wall where X Z is).
    ///                               At least 0.6 from a corner. They may stand anywhere in the file
    ///   floor basement              what follows is on that floor: basement, ground, 1 or 2. Ground without this line
    ///   stairs straight 12 8 N      from this floor to the next one: straight (1.6 x 4), turn (3.6 x 3.4, to the right) or half
    ///                               (3.2 x 3.4, back on the right), its middle, and the way you go up at the first step; then: mirror.
    ///                               Needs 0.8 free before and after, and a room above it. Makes its own hole
    ///   outside street              what is around it: an id in Surroundings.cs; shell siding-white: the outer walls, an id in
    ///                               looks.tsv; roof gable slates: hip or gable with a roof of looks.tsv, or roof flat
    ///   Doors to rooms that can't be reached, a front door, a breaker and a closet are added when they are missing.
    /// </summary>
    public static class RoomText
    {
        private static readonly string[] Sides = { "N", "E", "S", "W" }, Compass = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" }, Keywords = { "room", "house", "put", "door", "passage", "closet", "breaker", "outside", "shell", "roof", "floor", "stairs" };

        /// <summary>A line that can't be used; the text is for the author.</summary>
        private sealed class LineException : Exception { public LineException(string text) : base(text) { } }

        /// <param name="library">Gives a room for "put", or null. Null when it's a room file.</param>
        public static TextMap Read(string file, string text, Func<string, MapData> library = null)
        {
            var read = new TextMap { House = library != null };
            var parts = new List<(int line, int floor, WallKind kind, float x, float z)>();
            var stairs = new List<(int line, int floor, string[] words)>();
            int level = 0;
            RoomData room = null;
            var here = new List<(ItemData item, string name)>(); // what can be named in this room
            bool headed = false;
            int number = 0;
            foreach (string raw in text.Split('\n'))
            {
                number++;
                string line = raw.Split('#')[0].Trim();
                if (line == "") continue;
                try
                {
                    string[] words = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    string first = words[0].ToLowerInvariant(), rest = line[words[0].Length..].Trim();
                    if (!headed && first != (library == null ? "room" : "house")) throw new LineException(library == null ? "The first line has to be: room NAME | group GROUP | 6 x 5 | wall cream | floor carpet" : "The first line has to be: house NAME | what it's like");
                    if (library == null && Keywords.Contains(first) && (first != "room" || headed)) throw new LineException($"\"{first}\" can't be in a room file");
                    switch (first)
                    {
                        case "house":
                            if (headed) throw new LineException("A second house line");
                            string[] about = rest.Split('|', 2);
                            (read.Map.Name, read.About) = (Name(about[0]), about.Length > 1 ? about[1].Trim() : "");
                            break;
                        case "room":
                            room = Header(read, rest, library != null, level);
                            if (library == null) read.Map.Name = room.Name;
                            read.Lines[room.Id] = number;
                            here.Clear();
                            break;
                        case "put":
                            here.Clear();
                            room = null; // when it fails the items after it have nowhere to go
                            room = Put(read, words.Skip(1).ToArray(), library, number, level);
                            here.AddRange(read.Map.Items.Where(i => room.Contains(i)).Select(i => (i, (string)null)));
                            break;
                        case "outside":
                            if (Surroundings.Get(rest).Id != rest) throw new LineException($"There are no surroundings \"{rest}\"");
                            Surroundings.Choose(read.Map, rest);
                            break;
                        case "shell":
                            if (Looks.Wall(rest).Id != rest) throw new LineException($"There is no wall \"{rest}\"");
                            read.Map.Shell = rest;
                            break;
                        case "roof":
                            var (kind, look) = Roof.Parts(rest);
                            if (rest != kind && rest != $"{kind} {look}" || kind == "") throw new LineException($"Write: roof flat, or roof hip or gable with tiles: {string.Join(", ", Looks.RoofTiles.Select(l => l.Id))}");
                            read.Map.Roof = rest;
                            break;
                        case "floor":
                            level = rest switch { "basement" => -1, "ground" => 0, "1" => 1, "2" => 2, _ => throw new LineException("Write: floor basement, floor ground, floor 1 or floor 2") };
                            room = null;
                            break;
                        case "stairs":
                            stairs.Add((number, level, words));
                            break;
                        case "door": case "passage": case "closet": case "breaker":
                            if (words.Length != 3) throw new LineException($"Write: {first} X Z");
                            parts.Add((number, level, Enum.Parse<WallKind>(first, true), Num(words[1]), Num(words[2])));
                            break;
                        default:
                            if (room == null) throw new LineException("There is no room yet for this item");
                            if (read.Map.Items.Count >= MapFile.MaxItems) throw new LineException("Too many items");
                            var (item, name, remark) = Item(read.Map, room, here, words);
                            item.Id = read.Map.TakeId();
                            read.Map.Items.Add(item);
                            read.Lines[item.Id] = number;
                            here.Add((item, name));
                            if (remark != null) read.Notes.Add(new TextNote(file, number, false, remark));
                            break;
                    }
                    headed = true;
                }
                catch (LineException ex) { read.Notes.Add(new TextNote(file, number, true, ex.Message)); if (!headed) return read; }
            }
            if (!headed) { read.Notes.Add(new TextNote(file, 1, true, "The file is empty")); return read; }
            foreach (var (line, floor, wanted) in stairs) if (Climb(read, floor, wanted, line) is { } wrong) read.Notes.Add(new TextNote(file, line, false, wrong));
            foreach (var (line, floor, kind, x, z) in parts) if (Hang(read, floor, kind, x, z, line) is { } problem) read.Notes.Add(new TextNote(file, line, false, problem));
            if (library != null)
            {
                if (read.Map.Rooms.Count == 0) read.Notes.Add(new TextNote(file, 1, true, "There are no rooms in it"));
                read.Added = Helper.Finish(read.Map);
            }
            try { MapFile.Copy(read.Map); read.Usable = read.Map.Rooms.Count > 0; } catch (MapFileException ex) { read.Notes.Add(new TextNote(file, 1, true, ex.Message)); }
            return read;
        }

        /// <summary>All mistakes of a file that can be read: things in each other, outside or in the air, no way through, blocked doors.</summary>
        public static List<TextNote> Check(string file, TextMap read)
        {
            var notes = new List<TextNote>(read.Notes);
            MapData map = read.Map;
            if (map.Rooms.Count == 0) return notes;
            foreach (Finding f in MapCheck.Run(map))
            {
                // A room by itself has no doors or breaker; what counts there is whether they can come.
                if (!read.House && !map.Items.Any(i => i.Id == f.Id)) continue;
                notes.Add(new TextNote(file, read.Lines.GetValueOrDefault(f.Id, 1), false, f.Text));
            }
            if (read.House) return notes;
            RoomData room = map.Rooms[0];
            if (MapCheck.WaysIn(map, room).Problem is { } problem) notes.Add(new TextNote(file, 1, false, problem));
            if (DoorSides(map, room) == "") notes.Add(new TextNote(file, 1, false, "there is no wall with a free place for a door"));
            return notes;
        }

        /// <summary>The walls that still have a place for a door, like "N W".</summary>
        public static string DoorSides(MapData map, RoomData room) => string.Join(" ", Placing.WallsOf(room).Where(wall =>
        {
            float free = Layout.WidthOf(WallKind.Door) / 2f + Layout.Half;
            for (float at = wall.From - Layout.Half + free; at <= wall.To + Layout.Half - free + 0.001f; at += 0.05f)
            {
                var (x, z) = wall.At(at, -Layout.Half);
                var door = new WallPart { Kind = WallKind.Door, AlongZ = wall.AlongZ, X = x, Z = z };
                if (!map.Items.Any(i => MapCheck.InTheWay(door, i) && Layout.SizeOf(i).height > 0.4f)) return true;
            }
            return false;
        }).Select(w => Sides[w.Side]));

        // ── Rooms ───────────────────────────────────────────────────────────────

        private static RoomData Header(TextMap read, string text, bool inHouse, int floor)
        {
            string[] cells = text.Split('|').Select(c => c.Trim()).ToArray();
            var room = new RoomData { Name = Name(cells[0]), Width = 0f, Floor = floor };
            bool placed = false;
            foreach (string cell in cells.Skip(1))
            {
                string[] w = cell.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (w.Length == 0) continue;
                if (w[0] == "group" && w.Length > 1) read.Group = string.Join(' ', w.Skip(1));
                else if (w[0] == "wall" && w.Length == 2) room.Wall = Look(Looks.Walls, w[1]);
                else if (w[0] == "wall" && w.Length == 3 && Array.IndexOf(Sides, w[1]) is >= 0 and var side)
                {
                    string[] own = room.Sides ?? new string[4];
                    own[side] = Look(Looks.Walls, w[2]);
                    room.Sides = own;
                }
                else if (w[0] == "ceiling" && w.Length == 2) room.Ceiling = Look(Looks.Ceilings, w[1]);
                else if (w[0] == "floor" && w.Length == 2) room.Ground = Look(Looks.Grounds, w[1]);
                else if (w[0] == "at" && w.Length == 3 && inHouse) (room.X, room.Z, placed) = (Half(w[1]), Half(w[2]), true);
                else if (w.Length == 3 && w[1] == "x") (room.Width, room.Depth) = (Half(w[0]), Half(w[2]));
                else throw new LineException($"I don't understand \"{cell}\"");
            }
            if (!(room.Width >= Layout.MinRoom && room.Width <= Layout.MaxRoom && room.Depth >= Layout.MinRoom && room.Depth <= Layout.MaxRoom)) throw new LineException($"Give a size from 1 to {Layout.MaxRoom} metres, like 6 x 5");
            if (inHouse && !placed) throw new LineException("Say where the room is, like: at 14 9");
            room.Id = read.Map.TakeId();
            read.Map.Rooms.Add(room);
            return room;
        }

        private static RoomData Put(TextMap read, string[] words, Func<string, MapData> library, int line, int floor)
        {
            string[] keys = { "at", "turn", "name", "wall", "floor", "ceiling" };
            var values = new Dictionary<string, List<string>> { ["put"] = new() };
            string key = "put";
            foreach (string word in words)
            {
                if (keys.Contains(word) && !values.ContainsKey(word)) values[key = word] = new List<string>();
                else values[key].Add(word);
            }
            string Text(string k) => string.Join(' ', values[k]);
            string wanted = Text("put");
            if (!values.TryGetValue("at", out var at) || at.Count != 2) throw new LineException("Write: put ROOM at X Z");
            MapData preset = library(wanted) ?? throw new LineException($"There is no room \"{wanted}\" in the library, or its file is broken");
            int turns = 0;
            if (values.ContainsKey("turn")) turns = Text("turn") switch { "0" => 0, "90" => 1, "180" => 2, "270" => 3, _ => throw new LineException("A room turns 90, 180 or 270") };
            var (x, z) = (Half(at[0]), Half(at[1]));
            // Turned by itself first: in the house it could cover another room for a moment.
            var alone = new MapData();
            RoomData turned = Presets.Place(alone, preset, 0f, 0f);
            for (int n = 0; n < turns; n++) Layout.TurnRoom(alone, turned);
            Layout.MoveRoom(alone, turned, -turned.X, -turned.Z);
            int items = read.Map.Items.Count;
            RoomData room = Presets.Place(read.Map, alone, x, z, floor);
            if (values.ContainsKey("name")) room.Name = Name(Text("name"));
            if (values.ContainsKey("wall")) (room.Wall, room.Sides) = (Look(Looks.Walls, Text("wall")), null);
            if (values.ContainsKey("floor")) room.Ground = Look(Looks.Grounds, Text("floor"));
            if (values.ContainsKey("ceiling")) room.Ceiling = Look(Looks.Ceilings, Text("ceiling"));
            read.Lines[room.Id] = line;
            foreach (ItemData item in read.Map.Items.Skip(items)) read.Lines[item.Id] = line;
            return room;
        }

        /// <summary>stairs straight|turn|half X Z N|E|S|W [mirror]: the middle of the whole staircase, and the way you go up at the first step.</summary>
        private static string Climb(TextMap read, int floor, string[] words, int line)
        {
            string id = words.Length > 1 ? "stairs-" + words[1] : "";
            if (words.Length is < 5 or > 6 || !Stairs.Is(id) || Array.IndexOf(Sides, words[4]) is var way && way < 0 || words.Length == 6 && words[5] != "mirror") return "Write: stairs straight, turn or half X Z and N, E, S or W: the way you go up at the first step; then mirror, if you want";
            if (!float.TryParse(words[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) || !float.TryParse(words[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float z) || !Layout.OnPlot(x, z)) return "These stairs have no good place";
            var item = new ItemData { Id = read.Map.TakeId(), Floor = floor, Asset = id, X = x, Z = z, Angle = way * 90f, Mirror = words.Length == 6 };
            read.Map.Items.Add(item);
            read.Lines[item.Id] = line;
            return null; // whether they fit is told by MapCheck
        }

        private static string Hang(TextMap read, int floor, WallKind kind, float x, float z, int line)
        {
            MapData map = read.Map;
            string name = MapCheck.NameOf(kind);
            if (Layout.Nearest(map, floor, kind, x, z, 1f) is not { } part) return $"{name}: there is no wall near {x.ToString(CultureInfo.InvariantCulture)} {z.ToString(CultureInfo.InvariantCulture)}";
            if (kind == WallKind.Breaker && Layout.RoomOf(map, part) == null) part.Flip = !part.Flip;
            if (Layout.Problem(map, part) is { } problem) return $"{name} {problem}";
            part.Id = map.TakeId();
            map.WallParts.Add(part);
            read.Lines[part.Id] = line;
            return null;
        }

        // ── Items ───────────────────────────────────────────────────────────────

        private static (ItemData item, string name, string remark) Item(MapData map, RoomData room, List<(ItemData item, string name)> here, string[] words)
        {
            Asset asset = Catalog.Get(words[0]) ?? throw new LineException($"There is no asset \"{words[0]}\"{Alike(words[0])}");
            int next = 1;
            string Word() => next < words.Length ? words[next++] : throw new LineException("The line stops too early");
            float? Number() => next < words.Length && float.TryParse(words[next], NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && float.IsFinite(v) ? (next++, v).v : null;
            float Must() => Number() ?? throw new LineException(next < words.Length ? $"\"{words[next]}\" should be a number" : "A number is missing at the end");

            if (words.Length == 1) throw new LineException("Say where it goes: wall, corner, beside, above, before, at, on or ceiling");
            string place = Word(), target = "", side = "";
            float? a = null, b = null;
            switch (place)
            {
                case "wall": side = Word().ToUpperInvariant(); a = Number(); break;
                case "corner": side = Word().ToUpperInvariant(); break;
                case "beside": target = Word(); side = Word(); a = Number(); break;
                case "above": target = Word(); a = Number(); break;
                case "before":
                    target = Word();
                    if (next < words.Length && (Sides.Contains(words[next]) || words[next] is "front" or "back" or "left" or "right")) side = Word();
                    a = Number();
                    break;
                case "at": a = Must(); b = Must(); break;
                case "on": target = Word(); a = Number(); if (a != null) b = Must(); break;
                case "ceiling": a = Number(); if (a != null) b = Must(); break;
                default: throw new LineException($"\"{place}\" isn't a place: use wall, corner, beside, above, before, at, on or ceiling");
            }

            float turn = 0f;
            float? height = null, gap = null;
            int? level = null;
            string face = null, name = null;
            var item = new ItemData { Asset = asset.Id, Floor = room.Floor };
            while (next < words.Length)
                switch (Word())
                {
                    case "turn": turn = Must(); break;
                    case "size": item.Size = Must(); break;
                    case "height": height = Must(); break;
                    case "gap": gap = Must(); break;
                    case "shelf": level = (int)Must(); break;
                    case "face": face = Word(); break;
                    case "as": name = Word(); break;
                    default: throw new LineException($"I don't understand \"{words[next - 1]}\"");
                }
            if (!(item.Size >= MapFile.SmallestItem && item.Size <= MapFile.BiggestItem)) throw new LineException($"The size goes from {MapFile.SmallestItem} to {MapFile.BiggestItem}");
            if (height is < 0f or > Layout.Height) throw new LineException($"The height goes from 0 to {Layout.Height}");

            string remark = null;
            void Remark(string text) => remark ??= $"{asset.Name}: {text}";
            void Turned() { if (face != null) item.Angle = Placing.Facing(asset, Direction(face)); item.Angle = Layout.Degrees(item.Angle + turn); }
            string M(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
            if (place is not "wall" and not "corner" and not "beside" and not "above" && asset.Stands == Stands.Wall) Remark("hangs on a wall: use wall");
            if (place != "ceiling" && asset.Stands == Stands.Ceiling) Remark("hangs from the ceiling: use ceiling");
            if (place == "ceiling" && asset.Stands != Stands.Ceiling) Remark("doesn't hang from the ceiling");

            float? y = null;
            switch (place)
            {
                case "wall":
                case "corner":
                {
                    if (side.Length != (place == "wall" ? 1 : 2) || side.Any(c => !Sides.Contains(c.ToString()))) throw new LineException(place == "wall" ? "A wall is N, E, S or W" : "A corner is NE, NW, SE or SW; the first letter is the wall behind it");
                    var wall = new WallSide(room, Array.IndexOf(Sides, side[..1]));
                    float along = (wall.From + wall.To) / 2f, from = wall.AlongZ ? room.Z : room.X;
                    if (place == "corner")
                    {
                        int other = Array.IndexOf(Sides, side[1..]);
                        if (other % 2 == wall.Side % 2) throw new LineException("A corner is NE, NW, SE or SW; the first letter is the wall behind it");
                        along = other < 2 ? wall.To : wall.From;
                    }
                    else if (a != null) along = from + a.Value;
                    Placing.Against(item, wall, along);
                    Turned();
                    Placing.Flush(item, wall, along);
                    float got = wall.Along(item.X, item.Z);
                    if (a != null && MathF.Abs(got - along) > 0.03f) Remark($"{M(a.Value)} is too close to the corner, it goes to {M(got - from)}");
                    break;
                }
                case "beside":
                {
                    ItemData by = Find(target);
                    if (side is not "left" and not "right") throw new LineException("Write: beside THING left, or right");
                    float looks = Placing.LooksTo(by);
                    item.Angle = Placing.Facing(asset, looks);
                    // Its own frame, but looking to the front: "wide" along the wall and "deep" away from it.
                    var (bw, bd) = Along(by, looks);
                    var (w, d) = Along(item, looks);
                    float way = (bw + w) / 2f + (a ?? 0f);
                    bool hung = asset.Stands == Stands.Wall;
                    // Backs in line with things on the wall, and otherwise too: that is where a wall would be.
                    float back = (bd - d) / 2f + (hung == (Catalog.Get(by.Asset).Stands == Stands.Wall) ? 0f : hung ? Placing.Gap : -Placing.Gap);
                    (item.X, item.Z) = Seen(by, side == "right" ? way : -way, back);
                    Turned();
                    if (a is null or 0f && Kitchen.IsUnit(item)) Kitchen.Join(null, null, new[] { by }, item, null, 0.02f, false, new List<Guide>());
                    break;
                }
                case "above":
                {
                    ItemData by = Find(target);
                    if (asset.Stands != Stands.Wall) throw new LineException($"{asset.Name} doesn't hang on a wall");
                    var wall = new WallSide(room, (int)MathF.Round(Layout.Degrees(Placing.LooksTo(by) + 180f) / 90f) % 4);
                    var (x, z) = Seen(by, a ?? 0f, 0f);
                    Placing.Against(item, wall, wall.Along(x, z));
                    Turned();
                    Placing.Flush(item, wall, wall.Along(x, z));
                    y = MathF.Max(Placing.RestHeight(map.Items, item), by.Y + Layout.SizeOf(by).height + 0.1f);
                    if (height == null && y + Layout.SizeOf(item).height > Layout.Height) Remark($"there is no place above {Catalog.Get(by.Asset).Name}");
                    break;
                }
                case "before":
                {
                    ItemData by = Find(target);
                    float looks = Placing.LooksTo(by), wanted = side switch { "" or "front" => looks, "back" => looks + 180f, "right" => looks - 90f, "left" => looks + 90f, _ => Array.IndexOf(Sides, side) * 90f };
                    var (sin, cos) = MathF.SinCos((wanted - by.Angle) * MathF.PI / 180f);
                    int right = (int)MathF.Round(sin), forward = right != 0 ? 0 : (int)MathF.Round(cos);
                    // The number runs to your right or away from you, or to the east or north.
                    float positive = Sides.Contains(side) ? (Array.IndexOf(Sides, side) % 2 == 0 ? 90f : 0f) : side is "left" or "right" ? looks + 180f : looks - 90f;
                    var (ps, pc) = MathF.SinCos((positive - by.Angle) * MathF.PI / 180f);
                    Placing.Before(item, by, right, forward, (a ?? 0f) * MathF.Sign(MathF.Round(right != 0 ? pc : ps)), gap);
                    Turned();
                    break;
                }
                case "on":
                {
                    ItemData on = Find(target);
                    Asset under = Catalog.Get(on.Asset);
                    item.Angle = Placing.Facing(asset, Placing.LooksTo(on));
                    Turned();
                    (item.X, item.Z) = Seen(on, a ?? 0f, b ?? 0f);
                    List<float> levels = Placing.Levels(under);
                    if (levels.Count == 0) { y = on.Y + under.Height * on.Size; Remark($"nothing can stand on {under.Name}"); break; }
                    if (level is { } l && (l < 1 || l > levels.Count)) throw new LineException($"{under.Name} has {levels.Count} shelves, 1 is the lowest");
                    var (r, f) = Layout.Own(on, item.X, item.Z);
                    float Beside(Shelf s) => MathF.Max(0f, MathF.Max(s.X0 * on.Size - r, r - s.X1 * on.Size)) + MathF.Max(0f, MathF.Max(s.Z0 * on.Size - f, f - s.Z1 * on.Size));
                    // Without a number the highest shelf at that place, or else the nearest one.
                    int shelf = Enumerable.Range(0, under.Shelves.Length).Where(n => level == null || MathF.Abs(under.Shelves[n].Y - levels[level.Value - 1]) < 0.031f)
                        .OrderBy(n => Beside(under.Shelves[n]) > 0.001f ? 1f + Beside(under.Shelves[n]) : 0f).ThenByDescending(n => under.Shelves[n].Y).First();
                    Shelf s = under.Shelves[shelf];
                    if (a != null && Beside(s) > 0.02f) Remark($"{M(a.Value)} {M(b.Value)} isn't on {under.Name}, which is {M((s.X1 - s.X0) * on.Size)} x {M((s.Z1 - s.Z0) * on.Size)} m there");
                    Placing.KeepOn(item, on, shelf);
                    y = on.Y + s.Y * on.Size;
                    float above = under.Shelves.Where(o => o.Y > s.Y + 0.03f && r >= o.X0 * on.Size && r <= o.X1 * on.Size && f >= o.Z0 * on.Size && f <= o.Z1 * on.Size).Select(o => on.Y + o.Y * on.Size).DefaultIfEmpty(Layout.Height).Min();
                    if (y + Layout.SizeOf(item).height > above + Placing.Tolerance) Remark($"is {M(Layout.SizeOf(item).height)} m high and only {M(above - y.Value)} fits there");
                    break;
                }
                default: // at, ceiling
                    (item.X, item.Z) = a == null ? (room.MiddleX, room.MiddleZ) : (room.X + a.Value, room.Z + b.Value);
                    if (!room.Contains(item)) throw new LineException($"{M(a ?? 0f)} {M(b ?? 0f)} is outside the room of {M(room.Width)} x {M(room.Depth)}");
                    item.Angle = face == null && place == "at" && Placing.TableLook(map.Items, item) is { } to ? Placing.Facing(asset, to) : Placing.Facing(asset, 180f);
                    Turned();
                    if (place == "at" && height == null && Placing.Under(map.Items, item) is { on: { } found } on2 && !Placing.IsFlat(found)) Placing.KeepOn(item, found, on2.shelf);
                    break;
            }
            item.Y = height ?? y ?? Placing.RestHeight(map.Items, item);
            (item.X, item.Z, item.Y, item.Angle) = (Round(item.X), Round(item.Z), Math.Clamp(Round(item.Y), 0f, Layout.Height), Layout.Degrees(MathF.Round(item.Angle * 10f) / 10f));
            return (item, name, remark);

            ItemData Find(string what) => (here.LastOrDefault(h => h.name == what).item ?? here.LastOrDefault(h => h.item.Asset == what).item
                ?? here.LastOrDefault(h => h.item.Asset.Contains(what, StringComparison.OrdinalIgnoreCase)).item) ?? throw new LineException($"There is no \"{what}\" before this line");

            float Direction(string to)
            {
                int n = Array.IndexOf(Compass, to.ToUpperInvariant());
                if (n >= 0) return n * 45f;
                if (float.TryParse(to, NumberStyles.Float, CultureInfo.InvariantCulture, out float degrees) && float.IsFinite(degrees)) return degrees;
                ItemData at = Find(to);
                return MathF.Atan2(at.X - item.X, at.Z - item.Z) * 180f / MathF.PI;
            }
        }

        private static float Round(float value) => MathF.Round(value * 1000f) / 1000f;

        /// <summary>A place seen by somebody who stands before an item: to their right, and away from them.</summary>
        private static (float x, float z) Seen(ItemData item, float right, float away)
        {
            var (sin, cos) = MathF.SinCos((Placing.LooksTo(item) + 180f) * MathF.PI / 180f);
            return (item.X + right * cos + away * sin, item.Z - right * sin + away * cos);
        }

        /// <summary>How wide and deep an item is for somebody who looks at the front of its neighbour.</summary>
        private static (float wide, float deep) Along(ItemData item, float looks)
        {
            var (w, _, d) = Layout.SizeOf(item);
            var (sin, cos) = MathF.SinCos((item.Angle - looks) * MathF.PI / 180f);
            (sin, cos) = (MathF.Abs(sin), MathF.Abs(cos));
            return (w * cos + d * sin, w * sin + d * cos);
        }

        // ── Words ───────────────────────────────────────────────────────────────

        private static string Name(string text) => MapFile.CleanName(text, "") is { Length: > 0 } name && name == text.Trim() ? name : throw new LineException($"A name has 1 to {MapFile.MaxName} characters, without < or >");

        private static float Num(string text) => float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) && float.IsFinite(v) ? v : throw new LineException($"\"{text}\" should be a number");

        private static float Half(string text) => Num(text) is var v && MathF.Abs(v - Layout.Snapped(v)) < 0.001f ? v : throw new LineException($"{text}: rooms go in steps of 0.5");

        private static string Look(LookData[] looks, string id) => looks.Any(l => l.Id == id) ? id : throw new LineException($"There is no look \"{id}\"; there are: {string.Join(", ", looks.Select(l => l.Id))}");

        private static string Alike(string id)
        {
            var parts = id.ToLowerInvariant().Split('.', '-', '_').Where(p => p.Length > 2).ToArray();
            var alike = Catalog.All.Select(a => (a.Id, hits: parts.Count(p => a.Id.Contains(p) || a.Name.Contains(p, StringComparison.OrdinalIgnoreCase)))).Where(p => p.hits > 0).OrderByDescending(p => p.hits).ThenBy(p => p.Id.Length).Take(4).ToList();
            return alike.Count == 0 ? "" : "; maybe: " + string.Join(", ", alike.Select(p => p.Id));
        }
    }
}
