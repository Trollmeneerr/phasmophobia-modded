using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// More places where somebody may put something down by hand than the shelves of the catalogue: the top of a stack of books,
    /// the pillow end of a bed, the lid of a piano. Furnishing by itself, and the ready-made rooms, only use the shelves.
    /// </summary>
    public static class Tops
    {
        /// <summary>What has a flat top, by its type. Not what is round or soft: vases, plants, toys, cushions, lamps.</summary>
        private static readonly HashSet<string> Flat = new(StringComparer.Ordinal)
        {
            "books", "book", "box", "board game", "puzzle", "magazine", "newspaper", "folder", "tray", "chopping board", "computer", "game console", "film", "food box", "toy block", "towel",
            "wardrobe", "locker", "bookcase", "radiator", "decking"
        };
        /// <summary>Of those types, but these have no flat top.</summary>
        private static readonly string[] Not = { "heap", "pile", "fallen", "hide-storage-boxes", "hide-moving-boxes", "paper-bag", "open", "keyboard", "flying" };
        /// <summary>From the edge, as edges are round; the narrowest top; how close two heights are the same top.</summary>
        private const float Rim = 0.02f, Narrow = 0.14f, Near = 0.06f;

        /// <summary>The shelves of the catalogue first, with the same numbers, and then the others.</summary>
        internal static Shelf[] Make(Asset asset)
        {
            if (asset.Stands is not (Stands.Floor or Stands.Top) || asset.Look != null || asset.Group == Catalog.OutsideGroup || Stairs.Is(asset.Id) || Catalog.IsBackground(asset)) return asset.Shelves;
            var more = new List<Shelf>();
            if (asset.Shelves.Length == 0)
            {
                if (!Tags.Of(asset.Id, TagKind.Type).Any(Flat.Contains) || Not.Any(asset.Id.Contains)) return asset.Shelves;
                float rim = MathF.Min(Rim, MathF.Min(asset.Width, asset.Depth) * 0.1f), x = asset.Width / 2f - rim, z = asset.Depth / 2f - rim;
                more.Add(new Shelf(asset.Height, -x, -z, x, z));
            }
            else if (asset.Boxes is { } boxes && asset.Group is "Beds" or "Seats" or "Tables" or "Storage" || Tags.Has(asset.Id, "piano"))
                foreach (SolidBox b in asset.Boxes ?? Array.Empty<SolidBox>())
                {
                    if (b.Y1 < 0.3f || b.Y1 > asset.Height + 0.01f || b.X1 - b.X0 < Narrow || b.Z1 - b.Z0 < Narrow) continue;
                    // Only when much of it isn't known as a shelf. The heights of boxes are rounded: that of the shelf is better.
                    var same = asset.Shelves.Where(s => MathF.Abs(s.Y - b.Y1) < Near).ToList();
                    float area = (b.X1 - b.X0) * (b.Z1 - b.Z0), known = same.Sum(s => MathF.Max(0f, MathF.Min(s.X1, b.X1) - MathF.Max(s.X0, b.X0)) * MathF.Max(0f, MathF.Min(s.Z1, b.Z1) - MathF.Max(s.Z0, b.Z0)));
                    if (known > area * 0.85f || boxesOver(b)) continue;
                    more.Add(new Shelf(same.Count > 0 ? same.MaxBy(s => s.Area).Y : b.Y1, b.X0 + Rim, b.Z0 + Rim, b.X1 - Rim, b.Z1 - Rim));
                }
            return more.Count == 0 ? asset.Shelves : asset.Shelves.Concat(more).ToArray();

            // The rest of the thing goes on above it.
            bool boxesOver(SolidBox b) => asset.Boxes.Any(o => o != b && o.Y0 < b.Y1 + Near && o.Y1 > b.Y1 + Near && MathF.Min(o.X1, b.X1) - MathF.Max(o.X0, b.X0) > (b.X1 - b.X0) * 0.6f && MathF.Min(o.Z1, b.Z1) - MathF.Max(o.Z0, b.Z0) > (b.Z1 - b.Z0) * 0.6f);
        }
    }
}
