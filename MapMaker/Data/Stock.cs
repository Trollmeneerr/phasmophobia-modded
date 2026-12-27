using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MapMaker.Data
{
    /// <summary>Fills furniture with small things of one kind: books in a bookcase, food in a fridge.</summary>
    public static class Stock
    {
        public sealed record Kind(string Name, string[] Groups, Regex Only = null);

        private static Regex Words(string any) => new(any, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static readonly Kind[] Kinds =
        {
            new("Books", new[] { "Books" }), new("Food", new[] { "Food" }), new("Dishes", new[] { "Kitchen" }, Words("plate|bowl|mug|glass|cup|jug|pot|pan|dish|jar|tray|kettle")),
            new("Bathroom", new[] { "Bathroom" }), new("Toys", new[] { "Kids" }), new("Tools", new[] { "Garage" }),
            new("Boxes", new[] { "Storage" }, Words("box")), new("Decoration", new[] { "Decoration" }), new("A mix", new[] { "Books", "Decoration", "Small things" })
        };

        // Halves of something, waste, and what looks wrong in a row on a shelf.
        internal static readonly Regex Odd = Words(@"\blid\b|, left|, right|left\b|right\b|broken|splattered|mouldy|crushed|shard|hanging|\bopen\b.*door|blood|napkin|nail\b|cable|piece of|slice|lying, |cart\b|laundry|rug\b|cushion|curtain");
        private const float MostWide = 0.5f, LeastBig = 0.05f, Full = 0.85f;
        private const int Different = 7, Spare = 60;
        private static readonly Dictionary<Kind, Asset[]> Of = Kinds.ToDictionary(k => k, k => Catalog.All.Where(a => Fits(k, a)).ToArray());

        public static Asset[] AssetsOf(Kind kind) => Of[kind];

        private static bool Fits(Kind kind, Asset a) => a.Stands == Stands.Top && kind.Groups.Contains(a.Group) && !a.Hides && a.Width <= MostWide && a.Depth <= MostWide && MathF.Max(a.Width, MathF.Max(a.Height, a.Depth)) >= LeastBig
            && !Odd.IsMatch(a.Name) && (kind.Only == null || kind.Only.IsMatch(a.Name)) && !Wiring.IsLamp(a.Id);

        /// <summary>
        /// Fills the empty places of a piece of furniture; what is there stays. Things of maps that are in use already come first, as each
        /// other map has to be loaded, and things without a network ID when those run out.
        /// </summary>
        /// <param name="seed">The same number gives the same things.</param>
        /// <returns>How many were added; the map has them, numbered.</returns>
        public static int Fill(MapData map, ItemData item, IReadOnlyList<Slot> slots, Kind kind, int seed)
        {
            var random = new Random(seed);
            HashSet<string> packs = map.Items.Select(i => Catalog.Get(i.Asset)?.Pack).Where(p => p != null).Append("").ToHashSet();
            int left = MapCheck.MaxViews - Spare - MapCheck.Views(map), added = 0;
            var near = map.Items.Where(o => o.Id != item.Id && o.Floor == item.Floor && Layout.Covers(item, o.X, o.Z, 1f)).ToList();
            float free = slots.Count == 0 ? 0f : slots.Max(s => s.Free);
            List<Asset> able = Of[kind].Where(a => a.Height <= free).OrderBy(_ => random.Next()).ToList();
            // At most one new map, and not only the few things of the first when that has hardly any.
            var choice = able.Where(a => packs.Contains(a.Pack)).Take(Different).ToList();
            if (choice.Count < Different && able.Where(a => !packs.Contains(a.Pack)).GroupBy(a => a.Pack).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).FirstOrDefault() is { } other) choice.AddRange(other.Take(Different - choice.Count));
            if (choice.Count == 0) return 0;
            foreach (Slot slot in slots)
            {
                if (map.Items.Count >= MapFile.MaxItems) break;
                if (random.NextDouble() > Full || Slots.In(near, item, slot) != null) continue;
                int from = random.Next(choice.Count);
                for (int n = 0; n < choice.Count; n++)
                {
                    Asset asset = choice[(from + n) % choice.Count];
                    int cost = Works.Get(asset.Id)?.Views ?? asset.Views;
                    if (cost > left) continue;
                    if (Slots.Put(near, item, slot, asset, out _, random.Next(-2, 3) * 4f) is not { } made) continue;
                    made.Id = map.TakeId();
                    map.Items.Add(made);
                    near.Add(made);
                    left -= cost;
                    added++;
                    break;
                }
            }
            return added;
        }
    }
}
