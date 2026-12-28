using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>Other things of the same type, and putting one of them in the place of another.</summary>
    public static class Alike
    {
        // By id too: the inspector asks in every frame.
        private static readonly Dictionary<string, Asset[]> ById = new(StringComparer.Ordinal);
        private static readonly Dictionary<(string type, Stands stands), Asset[]> Known = new();
        private static readonly Asset[] Hiding = Sorted(Catalog.All.Where(a => a.Hides));
        private static readonly Asset[] None = Array.Empty<Asset>();

        /// <summary>All that are the same type and belong in the same place, the thing itself too, from small to big. Always in the same order, so that one can go through them.</summary>
        public static IReadOnlyList<Asset> To(string id)
        {
            if (id == null) return None;
            if (!ById.TryGetValue(id, out Asset[] all)) ById[id] = all = Find(id);
            return all;
        }

        private static Asset[] Find(string id)
        {
            if (Catalog.Get(id) is not { } asset || id is Catalog.Barrier or Catalog.Hideout || Stairs.Is(id)) return None;
            if (asset.Hides) return Hiding;
            if (Tags.Of(id, TagKind.Type).FirstOrDefault() is not { } type) return None;
            if (!Known.TryGetValue((type, asset.Stands), out Asset[] all))
                Known[(type, asset.Stands)] = all = Sorted(Tags.With(type).Select(Catalog.Get).Where(a => a != null && a.Stands == asset.Stands && !a.Hides && !Stairs.Is(a.Id) && !Catalog.IsBackground(a)));
            return all;
        }

        private static Asset[] Sorted(IEnumerable<Asset> all) => all.OrderBy(a => a.Width * a.Depth * MathF.Max(a.Height, 0.05f)).ThenBy(a => a.Id, StringComparer.Ordinal).ToArray();

        /// <summary>
        /// Makes a thing another one. Its place, the way it looks, its size and its light stay; it is flush with the same wall, and
        /// what stood on it stands on the new one.
        /// </summary>
        /// <returns>How many things didn't fit on it and are gone.</returns>
        public static int Replace(MapData map, ItemData item, Asset asset)
        {
            List<ItemData> riders = Placing.Riders(map.Items, item).OrderBy(r => r.Y).ToList();
            List<ItemData> others = map.Items.Where(o => o != item && !riders.Contains(o)).ToList();
            Hold at = Placing.HeldAs(map, others, item).At;
            Asset was = Catalog.Get(item.Asset);
            float look = Placing.LooksTo(item), middle = item.Y + Layout.SizeOf(item).height / 2f, top = (was?.Top ?? 0f) * item.Size;
            bool rests = MathF.Abs(item.Y - Placing.RestHeight(others, item)) < 0.03f, lamp = Wiring.IsLamp(item.Asset) && Wiring.IsLamp(asset.Id);

            (item.Asset, item.Name) = (asset.Id, null);
            item.Angle = Placing.Facing(item, look);
            if (!lamp) (item.Control, item.Switches, item.Bright, item.Colour) = (Wiring.Usual(asset.Id), null, 0f, null);
            if (Placing.WallOf(map, at, item) is { } wall) Placing.Flush(item, wall, wall.Along(item.X, item.Z));
            float high = Layout.SizeOf(item).height;
            item.Y = asset.Stands == Stands.Ceiling ? Layout.Height - high : asset.Stands == Stands.Wall ? middle - high / 2f : rests ? Placing.RestHeight(others, item) : item.Y;
            item.Y = Math.Clamp(item.Y, 0f, MathF.Max(0f, Layout.Height - high));

            Handling.Clean(item);

            // As much higher or lower as its top is; then down on what is there.
            float grown = top > 0f ? asset.Top * item.Size / top : 1f;
            int gone = 0;
            others.Add(item);
            foreach (ItemData rider in riders)
            {
                rider.Y = item.Y + (rider.Y - item.Y) * grown + 0.02f;
                Placing.PutDown(others, rider);
                if (others.Exists(o => !Placing.IsFlat(o) && Placing.StandsOn(rider, o)) && Placing.Problem(map, others, rider) == null) { others.Add(rider); continue; }
                map.Items.Remove(rider);
                gone++;
            }
            return gone;
        }
    }
}
