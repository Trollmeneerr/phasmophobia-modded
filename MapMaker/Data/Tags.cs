using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>What a tag says something about, in the order of the columns of tags.tsv.</summary>
    public enum TagKind { Type, Category, Colour, Room, Material, Style, Condition, Place, Use }

    /// <summary>
    /// At most 10 words for every asset: what it is, its colours, the rooms it belongs in and so on. From tags.tsv, which
    /// Tools/catalog/tags.py makes; which tags there are and what they mean: Tools/HOW-TAGS.md. A word belongs to one kind only.
    /// </summary>
    public static class Tags
    {
        public const int Most = 10;
        public static readonly int Kinds = Enum.GetValues<TagKind>().Length;
        /// <summary>Tags that other code asks for: small things that belong on a table or shelf, and furniture that things are kept in.</summary>
        public const string OnTop = "on top", Storage = "storage", Clean = "clean";

        private static readonly string[] None = Array.Empty<string>();
        private static readonly Dictionary<string, string[]> ById = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, TagKind> KindOfTag = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, List<string>> ByTag = new(StringComparer.Ordinal);
        private static readonly string[][] ByKind;

        static Tags()
        {
            using Stream stream = typeof(Tags).Assembly.GetManifestResourceStream("MapMaker.tags.tsv") ?? throw new InvalidOperationException("tags.tsv isn't in the mod");
            using var reader = new StreamReader(stream);
            var all = new List<string>();
            var same = new Dictionary<string, string>(StringComparer.Ordinal); // one string per tag
            reader.ReadLine();
            while (reader.ReadLine() is { } line)
            {
                string[] cells = line.Split('\t');
                if (cells.Length <= Kinds) continue;
                all.Clear();
                for (int kind = 0; kind < Kinds; kind++)
                    foreach (string cell in cells[kind + 1].Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (!same.TryGetValue(cell, out string tag)) { same[cell] = tag = cell; KindOfTag[tag] = (TagKind)kind; ByTag[tag] = new List<string>(); }
                        all.Add(tag);
                        ByTag[tag].Add(cells[0]);
                    }
                ById[cells[0]] = all.ToArray();
            }
            ByKind = Enum.GetValues<TagKind>().Select(k => KindOfTag.Where(t => t.Value == k).Select(t => t.Key).OrderBy(t => t, StringComparer.Ordinal).ToArray()).ToArray();
        }

        /// <summary>All tags of an asset, in the order of the kinds; empty when it has none.</summary>
        public static IReadOnlyList<string> Of(string id) => id != null && ById.TryGetValue(id, out string[] tags) ? tags : None;

        /// <summary>Its tags of one kind, the most important first: the room it is made for, the colour of most of it.</summary>
        public static IEnumerable<string> Of(string id, TagKind kind) => Of(id).Where(t => KindOfTag[t] == kind);

        /// <summary>Quick enough for loops over all assets: Has("mug-2", "kitchen").</summary>
        public static bool Has(string id, string tag) => id != null && ById.TryGetValue(id, out string[] tags) && Array.IndexOf(tags, tag) >= 0;

        /// <summary>The ids of the assets with this tag, in the order of the catalogue; also things from outside.tsv.</summary>
        public static IReadOnlyList<string> With(string tag) => tag != null && ByTag.TryGetValue(tag, out List<string> ids) ? ids : None;

        /// <summary>The assets with all of these tags: With("book", "kids room").</summary>
        public static IEnumerable<string> With(string first, params string[] more) => With(first).Where(id => more.All(t => Has(id, t)));

        /// <summary>Every tag there is of a kind, by name.</summary>
        public static IReadOnlyList<string> Values(TagKind kind) => ByKind[(int)kind];

        public static bool IsTag(string tag) => tag != null && KindOfTag.ContainsKey(tag);
        public static TagKind KindOf(string tag) => KindOfTag[tag];
    }
}
