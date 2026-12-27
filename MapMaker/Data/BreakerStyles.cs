using System;
using System.IO;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>The look of a fuse box of another map.</summary>
    /// <param name="Asset">Its model. At angle 0 it looks south, with its back flat against the wall.</param>
    /// <param name="Bottom">How high its underside is above the floor.</param>
    /// <param name="Handle">Where in the model the part is that goes up and down; empty: nothing moves.</param>
    /// <param name="On">How far that is tilted with the power on, in degrees around its own x; and with the power off.</param>
    public sealed record BreakerStyle(string Id, string Name, Asset Asset, float Bottom, string Handle = null, float On = 0f, float Off = 0f);

    /// <summary>
    /// The fuse boxes to choose from, as <see cref="WallPart.Style"/>. The working one is always that of Test_Level; one of these
    /// takes the place of what is seen of it (Build/BreakerLooks.cs). How the list is made: Tools/catalog/breakers.py
    /// </summary>
    public static class BreakerStyles
    {
        /// <summary>Test_Level's own is only there for its picture.</summary>
        public const string Usual = "breaker-usual";
        private static readonly Asset[] Models = Load();
        private static readonly BreakerStyle[] Others =
        {
            // The angles are those of the script in Sunny Meadows. The pipe of the board goes up to the ceiling.
            new("asylum", "Asylum", Model("breaker-asylum"), 0.75f, "Handle", -89f, 90f),
            new("board", "School and prison", Model("breaker-board"), 0.06f),
            new("box", "Grey, with pipe", Catalog.Get("electrical-box"), 0.55f),
            new("cabinet", "Lighthouse", Catalog.Get("large-electricity-box"), 1.2f)
        };
        public static readonly Asset[] Assets = Others.Select(s => s.Asset).ToArray();
        /// <summary>For the editor; the first is the usual one, which is empty in the map.</summary>
        public static readonly (string Id, string Name)[] All = Others.Select(s => (s.Id, s.Name)).Prepend((null, "Usual")).ToArray();

        /// <returns>Null for the usual one.</returns>
        public static BreakerStyle Get(string id) => string.IsNullOrEmpty(id) ? null : Array.Find(Others, s => s.Id == id);
        public static BreakerStyle Of(WallPart part) => part.Kind == WallKind.Breaker ? Get(part.Style) : null;

        /// <summary>In pictures.bin.</summary>
        public static string PictureOf(string id) => Get(id)?.Asset.Id ?? Usual;

        private static Asset Model(string id) => Models.First(a => a.Id == id);

        private static Asset[] Load()
        {
            using Stream stream = typeof(BreakerStyles).Assembly.GetManifestResourceStream("MapMaker.breakers.tsv") ?? throw new InvalidOperationException("breakers.tsv isn't in the mod");
            using var reader = new StreamReader(stream);
            return Catalog.Parse(reader.ReadToEnd());
        }
    }
}
