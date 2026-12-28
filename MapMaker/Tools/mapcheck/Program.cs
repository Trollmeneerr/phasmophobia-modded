using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using MapMaker.Data;

// Looks at a finished map without the game. It only reads: a map is never changed or installed.
// mapcheck MAP [-p FOLDER]         MAP is the folder of a map, its map.json or another .json: everything that is wrong, numbers for each room, and with -p a picture from above of each floor
// mapcheck find WORD WORD ...      furniture that has all these words in its id, name, group or tags: "find sofa green retro"
// mapcheck list looks|doors|windows|curtains|lamps|hiding|outside
// Gives 1 when the map can't be played.
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length == 0) { Console.WriteLine("mapcheck MAP.json or its folder [-p FOLDER]  |  mapcheck find WORDS  |  mapcheck list looks|doors|windows|curtains|lamps|hiding|outside"); return 2; }

if (args[0] == "find")
{
    string[] words = args.Skip(1).Select(w => w.ToLowerInvariant()).ToArray();
    var hits = Catalog.All.Where(a => { string all = Text(a); return words.All(w => all.Contains(w)); }).ToList();
    foreach (Asset a in hits.Take(150)) Show(a);
    Console.WriteLine($"{hits.Count} found{(hits.Count > 150 ? ", the first 150 are shown: add a word" : "")}");
    return 0;
}
if (args[0] == "list")
{
    switch (args.Length > 1 ? args[1] : "")
    {
        case "looks":
            foreach (var (kind, looks) in new[] { ("wall", Looks.Walls), ("floor", Looks.Grounds), ("ceiling", Looks.Ceilings), ("roof", Looks.RoofTiles) })
                foreach (LookData l in looks) Console.WriteLine($"{kind,-8}{l.Id,-20}{l.Name}");
            break;
        case "doors": foreach (Asset d in Doors.Assets) Console.WriteLine($"{d.Id,-26}{d.Group,-20}{d.Name}"); break;
        case "windows": foreach (WindowData w in Windows.All) Console.WriteLine($"{w.Id,-26}{w.Group,-16}{w.Label}, sill {w.Sill:0.0#}"); break;
        case "curtains": foreach (CurtainStyle c in Curtains.All) Console.WriteLine($"{c.Asset.Id,-26}{c.Asset.Name,-34}{string.Join(", ", Tags.Of(c.Asset.Id, TagKind.Colour))}{(c.Closed ? "; closed" : "")}"); break;
        case "lamps": foreach (Asset a in Catalog.All.Where(a => Wiring.IsLamp(a.Id))) { Console.Write(Wiring.IsCeilingLamp(a.Id) ? "ceiling  " : "loose    "); Show(a); } break;
        case "hiding": foreach (Asset a in Catalog.All.Where(a => a.Hides)) { Console.Write(a.Niche ? "back to a wall  " : "with doors      "); Show(a); } break;
        case "outside": foreach (Theme t in Surroundings.All) Console.WriteLine($"{t.Id,-12}{t.Name}"); break;
        default: Console.WriteLine("list looks, doors, windows, curtains, lamps, hiding or outside"); return 2;
    }
    return 0;
}

string pictures = Array.IndexOf(args, "-p") is >= 0 and var p && p + 1 < args.Length ? args[p + 1] : null;
MapData map;
try
{
    string file = Directory.Exists(args[0]) ? Path.Combine(args[0], "map.json") : args[0];
    map = MapFile.Read(File.ReadAllText(file));
    // In a folder of its own the folder has the name, as in the game.
    if (Path.GetFileName(file).Equals("map.json", StringComparison.OrdinalIgnoreCase)) map.Name = MapFile.CleanName(Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(file))), "Map");
}
catch (Exception ex) when (ex is MapFileException or IOException or UnauthorizedAccessException) { Console.WriteLine("FAULT  " + ex.Message); return 1; }

int faults = 0;
foreach (Finding f in MapCheck.Run(map))
{
    if (f.Fault) faults++;
    string at = map.Items.Find(i => i.Id == f.Id) is { } item ? $"   [{item.Asset} at {item.X:0.00} {item.Z:0.00}, height {item.Y:0.00}, in {Layout.RoomAt(map, item)?.Name ?? "the garden"}]"
        : map.WallParts.Find(w => w.Id == f.Id) is { } part ? $"   [{part.X:0.00} {part.Z:0.00}, floor {part.Floor}]" : "";
    Console.WriteLine((f.Fault ? "FAULT   " : "advice  ") + f.Text + at);
}

List<RoomData> rooms = Shape.Mains(map).ToList();
List<WallPart> good = Layout.GoodParts(map);
// Between which rooms somebody can walk; stairs too.
var ways = good.Where(w => w.Kind is WallKind.Door or WallKind.Passage or WallKind.Open).Select(w => Layout.Sides(map, w)).Concat(Stairs.Good(map).Select(s => Stairs.Rooms(map, s)))
    .Where(s => s.Item1 != null && s.Item2 != null).Select(s => (a: Shape.KeyOf(s.Item1), b: Shape.KeyOf(s.Item2))).ToList();
Console.WriteLine();
Console.WriteLine($"{map.Name}: {rooms.Count} rooms, {map.Rooms.Sum(r => r.Width * r.Depth):0} m2, {map.Items.Count} of {MapFile.MaxItems} items, {MapCheck.Views(map)} of {MapCheck.MaxViews} network IDs, {Hiding.Count(map)} hiding places (at least {Hiding.Wanted(map)}), format {map.Format}");
Console.WriteLine($"{"room",-20}{"size",7}{"items",7}{"per m2",8}{"free",6}{"ways",6}{"loop",6}  colours of its furniture");
foreach (RoomData room in rooms)
{
    List<RoomData> tiles = Shape.Tiles(map, room);
    float size = tiles.Sum(t => t.Width * t.Depth);
    var inside = map.Items.Where(i => tiles.Exists(t => Layout.IsIn(map, t, i)) && !Barrier.IsBox(i)).ToList();
    int key = Shape.KeyOf(room), count = ways.Count(w => w.a == key || w.b == key), loop = Enumerable.Range(0, ways.Count).Count(n => (ways[n].a == key || ways[n].b == key) && Around(n));
    var colours = inside.SelectMany(i => (i.Tint is { } own ? new[] { own } : Tags.Of(i.Asset, TagKind.Colour).Take(1)).Select(c => (c, area: Math.Max(0.01f, Face(i))))).GroupBy(c => c.c).OrderByDescending(g => g.Sum(c => c.area)).Take(4);
    Console.WriteLine($"{room.Name,-20}{size,5:0.0} m{inside.Count,6}{inside.Count / size,8:0.0}{MapCheck.WaysIn(map, room, good).Free * 100f,5:0}%{count,6}{loop,6}  {string.Join(", ", colours.Select(c => c.Key))}  | walls {room.Wall}, floor {room.Ground}");
}
Console.WriteLine();
foreach (WallPart w in map.WallParts.Where(w => w.Kind == WallKind.Closet)) Console.WriteLine($"hiding: closet in {Layout.RoomOf(map, w)?.Name}");
foreach (ItemData i in map.Items.Where(i => Hideout.Is(i) || Catalog.Get(i.Asset)?.Hides == true)) Console.WriteLine($"hiding: {i.Asset} in {Layout.RoomAt(map, i)?.Name}");
foreach (CursedSpot c in Cursed.Spots(map)) Console.WriteLine($"cursed: {c.Kind.Id} at {c.X:0.0} {c.Z:0.0} in {Layout.RoomAt(map, c.X, c.Z, c.Floor)?.Name ?? "the garden"}{(c.Own ? "" : " (by itself)")}");
var often = map.Items.Where(i => Layout.RoomAt(map, i) != null && Catalog.Get(i.Asset) is { Stands: not Stands.Top }).GroupBy(i => i.Asset)
    .Where(g => g.Select(i => Shape.Main(map, Layout.RoomAt(map, i))).Distinct().Count() > 2).OrderByDescending(g => g.Count());
Console.WriteLine("the same thing in more than two rooms: " + (string.Join(", ", often.Select(g => $"{g.Key} x{g.Count()}")) is { Length: > 0 } text ? text : "nothing"));
Console.WriteLine("furniture from: " + string.Join(", ", map.Items.Select(i => Catalog.Get(i.Asset)).Where(a => a != null).GroupBy(a => a.Pack == "" ? "the mod's own map" : a.Pack).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}")));
if (pictures != null)
    foreach (int floor in MapPicture.Floors(map))
    {
        string file = Path.Combine(Directory.CreateDirectory(pictures).FullName, $"{MapStore.FileName(map.Name)} floor {floor}.png");
        File.WriteAllBytes(file, MapPicture.Draw(map, floor).Png());
        Console.WriteLine("picture: " + file);
    }
Console.WriteLine(faults == 0 ? "It can be played." : $"{faults} fault(s): it can't be played.");
return faults == 0 ? 0 : 1;

// Whether both sides of a way are still joined without it.
bool Around(int without)
{
    var seen = new HashSet<int> { ways[without].a };
    for (bool more = true; more;)
    {
        more = false;
        for (int n = 0; n < ways.Count; n++) if (n != without && seen.Contains(ways[n].a) != seen.Contains(ways[n].b)) more = seen.Add(ways[n].a) | seen.Add(ways[n].b);
    }
    return seen.Contains(ways[without].b);
}

// How much of it is seen, roughly.
static float Face(ItemData item) => Layout.SizeOf(item) is var (w, h, d) ? w * h + w * d : 0f;

static string Text(Asset a) => $"{a.Id} {a.Name} {a.Group} {a.Pack} {string.Join(' ', Tags.Of(a.Id))}".ToLowerInvariant();

static void Show(Asset a) => Console.WriteLine($"{a.Id,-32}{a.Width:0.00} x {a.Depth:0.00} x {a.Height:0.00} high  {a.Stands,-8}{a.Name}; {string.Join(", ", Tags.Of(a.Id).Skip(1))}{(a.Table ? "; shelves at " + string.Join(" ", Placing.Levels(a).Select(y => y.ToString("0.00"))) : "")}");
