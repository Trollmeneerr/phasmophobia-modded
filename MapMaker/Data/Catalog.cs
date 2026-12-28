using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

namespace MapMaker.Data
{
    /// <summary>Where a thing belongs. Top: small, on furniture (or on the floor when there is none under it).</summary>
    public enum Stands { Floor, Top, Wall, Ceiling }

    /// <summary>A flat place on which things can stand: its height above the item's underside, and its corners seen from the middle, at angle 0 and size 1.</summary>
    public readonly record struct Shelf(float Y, float X0, float Z0, float X1, float Z1)
    {
        /// <summary>Closer to each other in height is the same level.</summary>
        public const float Level = 0.04f;
        public float Area => (X1 - X0) * (Z1 - Z0);

        /// <summary>Models are often made of boards or cushions: pieces that lie side by side become one place.</summary>
        public static Shelf[] Joined(IEnumerable<Shelf> pieces)
        {
            var list = pieces.ToList();
            for (bool again = true; again;)
            {
                again = false;
                for (int i = 0; i < list.Count && !again; i++)
                    for (int j = i + 1; j < list.Count && !again; j++)
                    {
                        Shelf a = list[i], b = list[j];
                        var both = new Shelf(a.Area >= b.Area ? a.Y : b.Y, MathF.Min(a.X0, b.X0), MathF.Min(a.Z0, b.Z0), MathF.Max(a.X1, b.X1), MathF.Max(a.Z1, b.Z1));
                        if (MathF.Abs(a.Y - b.Y) >= Level || both.Area > (a.Area + b.Area) * 1.2f) continue;
                        list[i] = both;
                        list.RemoveAt(j);
                        again = true;
                    }
            }
            return list.OrderByDescending(s => s.Area).ToArray();
        }
    }

    /// <summary>
    /// An object of the game that can be placed. Everything was measured in the game's files (see Tools/catalog), so the
    /// editor can work without loading its map. MidX, Bottom and MidZ go from the object's own zero point to the middle of
    /// its underside, when it stands at angle 0.
    /// </summary>
    public sealed record Asset(string Id, string Name, string Group, string Path, float Width, float Height, float Depth,
        float MidX, float Bottom, float MidZ, float Hangs, int Views)
    {
        /// <summary>The scene it is in; empty: Test_Level, and then Path starts in ZONE_Interior.</summary>
        public string Pack { get; init; } = "";
        /// <summary>Where the original stands in its scene, to find it by name and place. Null: by its path.</summary>
        public Vector3? Place { get; init; }
        /// <summary>How the original is turned at angle 0. Null: as it is in Test_Level.</summary>
        public Quaternion? Upright { get; init; }
        /// <summary>The way its front looks at angle 0, in degrees: 0 north, 90 east, 180 south.</summary>
        public float Front { get; init; } = 180f;
        public Stands Stands { get; init; }
        /// <summary>The original has colliders of its own.</summary>
        public bool Solid { get; init; }
        /// <summary>It can be picked up and thrown in the game.</summary>
        public bool Loose { get; init; }
        public Shelf[] Shelves { get; init; } = Array.Empty<Shelf>();
        /// <summary>What players bump into. Null: nobody worked it out, so it keeps its own colliders; empty: nothing.</summary>
        public SolidBox[] Boxes { get; init; }
        /// <summary>Not a thing but the look of a wall, floor or ceiling, that comes from another map in the same way.</summary>
        public LookData Look { get; init; }
        /// <summary>Players can hide in it or behind it: a whole hiding place of the game, that keeps its own scripts, doors and colliders.</summary>
        public bool Hides { get; init; }
        /// <summary>The hiding place is the empty space between it and the wall behind it.</summary>
        public bool Niche { get; init; }
        /// <summary>The parts of a hiding place that go and come when a difficulty blocks it; empty when the game's own script in it knows.</summary>
        public string Open { get; init; } = "";
        public string Shut { get; init; } = "";
        /// <summary>As big as it looks, when <see cref="Width"/> is only its trunk or its foot; zero: as big as the rest says.</summary>
        public Vector3 Whole { get; init; }
        /// <summary>From the middle of its foot to its real middle: only for mountains, whose foot is much closer to the house.</summary>
        public Vector2 Aside { get; init; }
        /// <summary>Things can stand on it.</summary>
        public bool Table => Shelves.Length > 0;

        private Shelf[] _tops;
        /// <summary>The shelves, and after those the other places where things can be put by hand: see <see cref="Data.Tops"/>.</summary>
        public Shelf[] Tops => _tops ??= Data.Tops.Make(this);

        private float? _top;
        /// <summary>The height of its real top: a table's top, a seat, a mattress; not the narrow edge of an arm or a back.</summary>
        public float Top => _top ??= FindTop();

        private float FindTop()
        {
            float Level(Shelf at) => Shelves.Where(s => MathF.Abs(s.Y - at.Y) < Shelf.Level).Sum(s => s.Area);
            float most = Shelves.Select(Level).DefaultIfEmpty(0f).Max();
            return Shelves.Where(s => Level(s) >= most * 0.6f).Select(s => s.Y).DefaultIfEmpty(0f).Max();
        }
    }

    /// <summary>All assets, from catalog.tsv and hiding.tsv, which are inside the mod.</summary>
    public static class Catalog
    {
        public static readonly Asset[] All = Load();
        public static readonly string[] Groups = All.Select(a => a.Group).Distinct().ToArray();
        /// <summary>The scenes that assets come from; empty is Test_Level.</summary>
        public static readonly string[] Packs = All.Select(a => a.Pack).Distinct().ToArray();
        private static readonly string[] Soft = { "bush", "shrub", "fern", "grass", "leaves", "corn", "willow" }, Trunks = { "tree", "pine", "oak", "palm" }, Posts = { "lamp", "pole" };
        /// <summary>What stands around the houses of the game: trees, fences, cars. Not in <see cref="All"/>, as ready-made rooms and lists are about furniture.</summary>
        public static readonly Asset[] Outside = Outdoors();
        public const string OutsideGroup = "Environment";
        /// <summary>The invisible wall, see <see cref="Data.Barrier"/>. Not in <see cref="All"/>, as the game doesn't have it.</summary>
        public const string Barrier = "barrier";
        /// <summary>The box of a hiding place that was made in the editor, see <see cref="Data.Hideout"/>.</summary>
        public const string Hideout = "hideout";
        private static readonly Dictionary<string, Asset> ById = All.Concat(Outside).Append(Data.Barrier.Asset).Append(Data.Hideout.Asset).ToDictionary(a => a.Id, StringComparer.Ordinal);

        /// <summary>What is made to be seen from far away: flat pictures of trees, simple models, mountains and the houses of the neighbours. It throws no shadow.</summary>
        public static bool IsBackground(Asset a) => a.Group == OutsideGroup && (a.Id.EndsWith("-far", StringComparison.Ordinal) || a.Id.EndsWith("-mid", StringComparison.Ordinal) || a.Id.Contains("-house-") || a.Id.Contains("-mountain-"));
        /// <summary>A picture of many trees, or a mountain: nothing bumps into it and nothing can be in its way.</summary>
        public static bool IsBackdrop(Asset a) => a.Aside != default || a.Id is "street-far" or "woods-far" or "hills-far" or "farm-far" or "camp-far" or "suburb-far" or "suburb-bushes-far" or "coast-cliff-far" or "coast-rocks-far" or "lake-far" || IsWater(a);
        /// <summary>A lake or the sea: it belongs to the shape of the land, so nobody can take it or put it somewhere.</summary>
        public static bool IsWater(Asset a) => a.Id is "coast-sea" or "lake-water";
        /// <summary>How big it looks.</summary>
        public static Vector3 LooksLike(Asset a) => a.Whole != default ? a.Whole : new Vector3(a.Width, a.Height, a.Depth);

        private static Asset[] Outdoors() => Array.ConvertAll(Parse(Read("outside.tsv")), a =>
        {
            string kind = a.Id[(a.Id.IndexOf('-') + 1)..]; // there is a "tree" in every "street"
            bool Is(string[] words) => words.Any(kind.Contains);
            var whole = new Vector3(a.Width, a.Height, a.Depth);
            SolidBox Post(float half, float x = 0f) => new(x - half, 0f, -half, x + half, 4f, half);
            // Half way between the house and its real middle: that is about where it comes out of the ground.
            if (kind.Contains("mountain")) return a with { Whole = whole, Aside = new Vector2(a.MidX, a.MidZ) / 2f, MidX = a.MidX / 2f, MidZ = a.MidZ / 2f, Width = 8f, Depth = 8f, Boxes = Array.Empty<SolidBox>() };
            if (IsBackdrop(a)) return a with { Depth = MathF.Max(a.Depth, 0.2f), Boxes = Array.Empty<SolidBox>() };
            if (Is(Soft)) return a with { Boxes = Array.Empty<SolidBox>() };
            // Of a tree only the trunk counts: its crown may hang over the house.
            if (Is(Trunks)) return a with { Whole = whole, Width = 0.7f, Depth = 0.7f, Boxes = new[] { Post(0.3f) } };
            if (Is(Posts)) return a with { Whole = whole, Width = 0.4f, Depth = 0.4f, Boxes = new[] { Post(0.12f) } };
            if (a.Id is "camp-gate" or "lake-gate") return a with { Boxes = new[] { Post(0.2f, 0.25f - a.Width / 2f), Post(0.2f, a.Width / 2f - 0.25f) } };
            return a with { Boxes = new[] { Solid.Whole(a.Width, MathF.Min(a.Height, 4f), a.Depth) } };
        });

        private static string Read(string file)
        {
            using Stream stream = typeof(Catalog).Assembly.GetManifestResourceStream("MapMaker." + file) ?? throw new InvalidOperationException(file + " isn't in the mod");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        public static Asset Get(string id) => id != null && ById.TryGetValue(id, out Asset asset) ? asset : null;

        private static Asset[] Load()
        {
            var boxes = Solid.Load();
            return new[] { "catalog.tsv", "hiding.tsv" }.SelectMany(file => Parse(Read(file), boxes)).Concat(Stairs.Assets()).ToArray();
        }

        /// <param name="flags">The letters of each row, for what isn't in <see cref="Asset"/>.</param>
        public static Asset[] Parse(string text, out string[] flags)
        {
            string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            int at = Array.IndexOf(lines[0].TrimEnd('\r').Split('\t'), "flags");
            flags = lines.Skip(1).Select(line => line.TrimEnd('\r').Split('\t')[at]).ToArray();
            return Parse(text);
        }

        public static Asset[] Parse(string text, IReadOnlyDictionary<string, SolidBox[]> boxes = null)
        {
            string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var at = lines[0].TrimEnd('\r').Split('\t').Select((name, n) => (name, n)).ToDictionary(c => c.name, c => c.n);
            return lines.Skip(1).Select(line =>
            {
                string[] cells = line.TrimEnd('\r').Split('\t');
                string S(string name) => cells[at[name]];
                string Maybe(string name) => at.ContainsKey(name) ? S(name) : "";
                float F(string name) => Number(S(name));
                return new Asset(S("id"), S("name"), S("group"), S("path"), F("w"), F("h"), F("d"), F("midx"), F("bottom"), F("midz"), F("hangs"), (int)F("views"))
                {
                    Pack = S("pack"),
                    Place = S("px") == "" ? null : new Vector3(F("px"), F("py"), F("pz")),
                    Upright = S("rw") == "" ? null : new Quaternion(F("rx"), F("ry"), F("rz"), F("rw")),
                    Front = F("front"),
                    Stands = Enum.Parse<Stands>(S("stands")),
                    Solid = S("flags").Contains('c'),
                    Loose = S("flags").Contains('p'),
                    Hides = S("flags").Contains('h'),
                    Niche = S("flags").Contains('n'),
                    Open = Maybe("open"),
                    Shut = Maybe("shut"),
                    Boxes = boxes != null && boxes.TryGetValue(S("id"), out SolidBox[] own) ? own : null,
                    Shelves = Shelf.Joined(S("shelves").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split(':').Select(Number).ToArray()).Select(v => new Shelf(v[0], v[1], v[2], v[3], v[4])))
                };
            }).ToArray();
        }

        private static float Number(string text) => text == "" ? 0f : float.Parse(text, CultureInfo.InvariantCulture);
    }
}
