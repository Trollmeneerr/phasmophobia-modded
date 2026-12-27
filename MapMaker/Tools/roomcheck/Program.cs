using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MapMaker.Data;

// Checks room and house files (the format is in Data/RoomText.cs) and writes them as maps, for the renderer.
// roomcheck [-o FOLDER] [-r ROOMS] [files or folders]
//   -o  where the maps are written: FOLDER/rooms/<file>.json and FOLDER/houses/<file>.json
//   -r  the library with rooms for the houses; without it Data/rooms
// Without files: everything in Data/rooms and Data/houses. Gives 1 when there is something to fix.
string data = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Data"));
string output = null, library = Path.Combine(data, "rooms");
var given = new List<string>();
for (int n = 0; n < args.Length; n++)
    if (args[n] == "-o" && n + 1 < args.Length) output = args[++n];
    else if (args[n] == "-r" && n + 1 < args.Length) library = args[++n];
    else given.Add(args[n]);
if (given.Count == 0) given.AddRange(new[] { library, Path.Combine(data, "houses") });

string[] TextsIn(string path) => Directory.Exists(path) ? Directory.GetFiles(path, "*.txt").OrderBy(f => f, StringComparer.Ordinal).ToArray() : File.Exists(path) ? new[] { path } : Array.Empty<string>();
var rooms = new Dictionary<string, (string file, TextMap read)>();
int bad = 0, count = 0;
foreach (string file in TextsIn(library))
{
    TextMap read = RoomText.Read(Path.GetFileName(file), File.ReadAllText(file));
    if (!read.Usable) continue;
    if (rooms.TryGetValue(read.Map.Name, out var other)) { Console.WriteLine($"{file}: \"{read.Map.Name}\" is also the name of {other.file}"); bad++; }
    rooms[read.Map.Name] = (Path.GetFileName(file), read);
}
foreach (string file in given.SelectMany(path => { string[] texts = TextsIn(path); if (texts.Length == 0) Console.WriteLine($"Nothing in {path}"); return texts; }))
{
    string text = File.ReadAllText(file), name = Path.GetFileName(file);
    bool house = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l != "" && l[0] != '#')?.StartsWith("house", StringComparison.OrdinalIgnoreCase) == true;
    TextMap read = RoomText.Read(name, text, house ? wanted => rooms.TryGetValue(wanted, out var r) ? r.read.Map : null : null);
    List<TextNote> notes = RoomText.Check(name, read);
    MapData map = read.Map;
    count++;
    bad += notes.Count;
    Console.WriteLine(!read.Usable ? $"{name}: can't be used"
        : house ? $"{name}: {map.Name}, {map.Rooms.Count} rooms, {map.Items.Count} items, {MapCheck.Views(map)} of {MapCheck.MaxViews} network IDs{(read.Added.Count > 0 ? "; added: " + string.Join(", ", read.Added) : "")}"
        : $"{name}: {map.Name} ({read.Group}), {map.Items.Count} items, {MapCheck.WaysIn(map, map.Rooms[0]).Free * 100f:0}% of the floor free, doors can come on: {RoomText.DoorSides(map, map.Rooms[0])}");
    foreach (TextNote note in notes) Console.WriteLine("  " + note);
    if (output == null || !read.Usable) continue;
    string folder = Directory.CreateDirectory(Path.Combine(output, house ? "houses" : "rooms")).FullName;
    File.WriteAllText(Path.Combine(folder, Path.GetFileNameWithoutExtension(file) + ".json"), MapFile.Write(map));
}
Console.WriteLine($"{count} files, {bad} things to fix");
return bad == 0 ? 0 : 1;
