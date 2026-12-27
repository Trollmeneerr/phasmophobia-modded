using System;
using System.IO;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>The look of a light switch of another map.</summary>
    /// <param name="Asset">Its model, from switches.tsv. At angle 0 it looks south, with its back flat against the wall.</param>
    /// <param name="Lever">Where in the model the part is that goes up and down.</param>
    /// <param name="Off">How far that is tilted when the switch is off, in degrees around its own x; and when it is on.</param>
    public sealed record SwitchStyle(string Id, string Name, Asset Asset, string Lever, float Off, float On);

    /// <summary>
    /// The light switches to choose from, as <see cref="WallPart.Style"/>. The working switch is always the one of
    /// Build/WallSwitch.cs; one of these takes the place of what is seen of it. How the list is made: Tools/catalog/switches.py
    /// </summary>
    public static class SwitchStyles
    {
        /// <summary>Test_Level's own is only there for its picture.</summary>
        public const string Usual = "switch-usual";
        private static readonly Asset[] Models = Load();
        private static readonly SwitchStyle[] Others =
        {
            // The angles are those of the scripts in the switches' own maps.
            Of("house", "House", "Switch/Switch_lever", -15f), Of("dirty", "Dirty", "Switch/Switch_lever", -15f),
            Of("single", "Brass", "Switch", 30f), Of("single-dirty", "Brass, worn", "Switch", 30f),
            Of("lighthouse", "Toggle", "Switch/Switch_lever", 25f)
        };
        public static readonly Asset[] Assets = Others.Select(s => s.Asset).ToArray();
        /// <summary>For the editor; the first is the usual one, which is empty in the map.</summary>
        public static readonly (string Id, string Name)[] All = Others.Select(s => (s.Id, s.Name)).Prepend((null, "Usual")).ToArray();

        /// <returns>Null for the usual one.</returns>
        public static SwitchStyle Get(string id) => string.IsNullOrEmpty(id) ? null : Array.Find(Others, s => s.Id == id);

        /// <summary>In pictures.bin.</summary>
        public static string PictureOf(string id) => Get(id)?.Asset.Id ?? Usual;

        private static SwitchStyle Of(string id, string name, string lever, float off) => new(id, name, Models.First(a => a.Id == "switch-" + id), lever, off, -off);

        private static Asset[] Load()
        {
            using Stream stream = typeof(SwitchStyles).Assembly.GetManifestResourceStream("MapMaker.switches.tsv") ?? throw new InvalidOperationException("switches.tsv isn't in the mod");
            using var reader = new StreamReader(stream);
            return Catalog.Parse(reader.ReadToEnd());
        }
    }
}
