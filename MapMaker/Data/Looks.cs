using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>Roof: tiles. Land: the ground outside, which mixes four textures by the colours of its mesh.</summary>
    public enum LookKind { Wall, Floor, Ceiling, Roof, Land }

    /// <summary>A wall, floor or ceiling of the game. The colour is for drawings, which can't show the game's own texture.</summary>
    public sealed record LookData(string Id, string Name, string Material, int Rgb)
    {
        public LookKind Kind { get; init; }
        public string Group { get; init; } = "";
        /// <summary>The scene the material is in; empty: Test_Level.</summary>
        public string Pack { get; init; } = "";
        /// <summary>How often the texture repeats in a metre.</summary>
        public float PerMetre { get; init; } = 0.5f;
        /// <summary>The game's name for the ground, which decides the sound of footsteps.</summary>
        public string Tag { get; init; } = "";
        private Asset _asset;
        /// <summary>To fetch it like furniture; null when it is in Test_Level.</summary>
        public Asset Asset => Pack == "" ? null : _asset ??= new Asset(Key, Name, Group, Material, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0) { Pack = Pack, Look = this };
        /// <summary>For favourites, its picture and the shelf with things of other maps.</summary>
        public string Key => $"look:{Kind.ToString().ToLowerInvariant()}.{Id}";

        // Its asset knows this look again. What C# makes for a record would go round in circles until the game closes.
        public bool Equals(LookData other) => ReferenceEquals(this, other);
        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
        public override string ToString() => Key;
    }

    /// <summary>All looks, from looks.tsv, which is inside the mod. How it is made: Tools/HOW-LOOKS.md</summary>
    public static class Looks
    {
        private static readonly string[] OuterFirst = { "Outside", "Brick and stone", "Plaster and concrete", "Wood" };
        public static readonly LookData[] All = Load();
        // The first one of each is the usual one.
        public static readonly LookData[] Walls = Of(LookKind.Wall), Grounds = Of(LookKind.Floor), Ceilings = Of(LookKind.Ceiling);
        /// <summary>For the outer side of the house; the first one is what the room has inside.</summary>
        public static readonly LookData[] Shells = Walls.OrderBy(l => Array.IndexOf(OuterFirst, l.Group) is var n && n < 0 ? 99 : n).Prepend(new LookData("", "As inside", "", 0x6A7080)).ToArray();
        public static readonly LookData[] RoofKinds = { new("", "None", "", 0x232A3C), new(Data.Roof.Flat, "Flat, with a raised edge", "", 0x8C8C88), new(Data.Roof.Hip, "Sloping on all sides", "", 0x6F7F8C), new(Data.Roof.Gable, "Pointed, with two slopes", "", 0xA56A49) };
        public static readonly LookData[] RoofTiles = Of(LookKind.Roof);
        private static readonly LookData[] Lands = Of(LookKind.Land);

        public static LookData Wall(string id) => Walls.FirstOrDefault(l => l.Id == id) ?? Walls[0];
        public static LookData Ground(string id) => Grounds.FirstOrDefault(l => l.Id == id) ?? Grounds[0];
        public static LookData Ceiling(string id) => Ceilings.FirstOrDefault(l => l.Id == id) ?? Ceilings[0];
        public static LookData Roof(string id) => RoofTiles.FirstOrDefault(l => l.Id == id) ?? RoofTiles[0];
        public static LookData Land(string id) => Lands.First(l => l.Id == id);
        public static LookData Of(BlockKind kind, string id) => kind switch { BlockKind.Wall => Wall(id), BlockKind.Floor => Ground(id), _ => Ceiling(id) };

        /// <summary>Those that have to come from other maps.</summary>
        public static IEnumerable<LookData> FromElsewhere(MapData map) =>
            Layout.Blocks(map).Concat(Shell.Blocks(map)).Select(b => (b.Kind, b.Look)).Distinct().Select(b => Of(b.Kind, b.Look))
                .Concat(Surroundings.LooksOf(map)).Concat(Data.Roof.Parts(map.Roof).kind is not (Data.Roof.Hip or Data.Roof.Gable) ? Array.Empty<LookData>() : new[] { Roof(Data.Roof.Parts(map.Roof).look) }).Where(l => l.Pack != "").Distinct();

        private static LookData[] Of(LookKind kind) => All.Where(l => l.Kind == kind).ToArray();

        private static LookData[] Load()
        {
            using Stream stream = typeof(Looks).Assembly.GetManifestResourceStream("MapMaker.looks.tsv") ?? throw new InvalidOperationException("looks.tsv isn't in the mod");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(line =>
            {
                string[] c = line.TrimEnd('\r').Split('\t'); // kind id name group pack material scale tag rgb
                return new LookData(c[1], c[2], c[5], int.Parse(c[8], NumberStyles.HexNumber))
                {
                    Kind = Enum.Parse<LookKind>(c[0], true), Group = c[3], Pack = c[4], PerMetre = float.Parse(c[6], CultureInfo.InvariantCulture), Tag = c[7]
                };
            }).ToArray();
        }
    }
}
