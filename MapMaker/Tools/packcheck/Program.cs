// Makes the small files for all furniture of all maps, as the mod does, and says how long it takes and what isn't found.
//   packcheck "<game>/Phasmophobia_Data" <folder for the files> [how many pieces per map]
using System.Diagnostics;
using MapMaker.Data;

string folder = args[0], to = args[1];
int most = args.Length > 2 ? int.Parse(args[2]) : int.MaxValue, bad = 0;
var watch = Stopwatch.StartNew();
var levels = GameFile.Levels(folder);
Console.WriteLine($"{levels.Count} levels in {watch.ElapsedMilliseconds} ms");
var all = Catalog.All.Concat(Surroundings.Assets).Concat(Doors.Assets).Concat(Windows.Assets).Concat(SwitchStyles.Assets).Concat(BreakerStyles.Assets).Concat(Looks.All.Where(l => l.Pack != "").Select(l => l.Asset)).Where(a => a.Pack != "").DistinctBy(a => a.Id).ToList();
var lines = new List<string>();
Parallel.ForEach(all.GroupBy(a => a.Pack), new ParallelOptions { MaxDegreeOfParallelism = 4 }, pack =>
{
    var time = Stopwatch.StartNew();
    using var writer = new PackWriter(folder, levels[pack.Key], pack.Where(a => a.Look == null).Select(a => PieceSearch.NameOf(a.Path)), pack.Where(a => a.Look != null).Select(a => a.Look.Material));
    long read = time.ElapsedMilliseconds;
    var wishes = pack.Take(most).Select(a => new PackWriter.Wish(a.Id, a.Look?.Material ?? a.Path, a.Place, a.Look != null)).ToList();
    string file = Path.Combine(to, pack.Key + ".pack");
    var got = writer.Write(file, "mm-" + pack.Key.ToLowerInvariant(), wishes);
    long wrote = time.ElapsedMilliseconds - read;
    var missing = wishes.Select(w => w.Id).Except(got.Select(g => g.Id)).ToList();
    var far = got.Where(g => g.Away > PieceSearch.Near && pack.First(a => a.Id == g.Id).Place != null).Select(g => $"{g.Id} {g.Away:0.0} m").ToList();
    lock (lines)
    {
        bad += missing.Count + far.Count;
        Console.WriteLine($"{pack.Key}: level{levels[pack.Key]}, {got.Count} of {wishes.Count}, read in {read} ms, written in {wrote} ms, {new FileInfo(file).Length >> 10} KB; missing {missing.Count}: {string.Join(", ", missing.Take(5))}; far {far.Count}: {string.Join(", ", far.Take(5))}");
        lines.AddRange(got.Select(g => $"{pack.Key}\t{g.Id}\t{g.Shapes}\t{g.Materials}\t{(pack.First(a => a.Id == g.Id) is { Place: { } p } a ? FormattableString.Invariant($"{PieceSearch.NameOf(a.Path)}\t{p.X}\t{p.Y}\t{p.Z}") : "")}"));
    }
});
File.WriteAllLines(Path.Combine(to, "pieces.tsv"), lines);
File.WriteAllLines(Path.Combine(to, "levels.txt"), levels.Select(l => $"{l.Value} {l.Key}"));
Console.WriteLine($"{bad} to look at");
return bad == 0 ? 0 : 1;
