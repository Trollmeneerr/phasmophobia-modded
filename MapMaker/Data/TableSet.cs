using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>"Lay the table": a plate, a glass and cutlery before every chair at a table, turned to who sits there.</summary>
    public static class TableSet
    {
        /// <summary>What belongs together, all from one of the game's maps so that only one has to be loaded.</summary>
        /// <param name="Left">To the left of the plate, and which end points away from the chair: 1 east, -1 west, 0 north; null: nothing.</param>
        private sealed record Kind(string Plate, string Glass, (string id, int head)? Left, (string id, int head)? Right);

        private static readonly Kind[] Kinds =
        {
            new("plate", "whiskey-glass", ("fork", -1), ("knife", 1)),
            new("plate-2", "glass-2", ("fork-2", 1), ("spoon", 1)),
            new("plate-big", "cup-9", ("big-fork", -1), ("knife-4", -1)),
            new("plate-7", "wine-glass-one", ("napkin", 0), null),
            new("painted-plate-12", "wine-glass-two", null, ("table-spoon", -1)),
            new("plate-4", "cup-5", ("fork-2", 1), ("spoon", 1)),
            new("painted-plate", "wine-glass-two", null, ("table-spoon", -1)),
        };

        internal static IEnumerable<string> Used => Kinds.SelectMany(k => new[] { k.Plate, k.Glass, k.Left?.id, k.Right?.id }).Where(id => id != null).Distinct();

        private const float FromEdge = 0.03f, Between = 0.015f, Rad = MathF.PI / 180f;

        /// <param name="Added">The numbers of what was added.</param>
        /// <param name="Chairs">How many chairs there are at the table.</param>
        /// <param name="Laid">For how many of them there was place.</param>
        /// <param name="Full">The map can't have more things.</param>
        public sealed record Result(List<int> Added, int Chairs, int Laid, bool Full);

        /// <summary>A table to eat at; a desk or a workbench isn't one.</summary>
        public static bool Can(ItemData item) => item != null && Catalog.Get(item.Asset) is { } asset && Placing.IsTable(asset) && !Tags.Has(asset.Id, "desk") && !Tags.Has(asset.Id, "workbench");

        /// <summary>The chairs at a table that look at it.</summary>
        public static List<ItemData> ChairsOf(MapData map, ItemData table) => map.Items.Where(c => Placing.TableOf(map.Items, c) == table && Apart(Placing.LooksTo(c), Inward(table, c)) < 60f).ToList();

        /// <param name="turn">Another number gives another set; the first ones are from maps that the house loads already.</param>
        public static Result Lay(MapData map, ItemData table, int turn)
        {
            List<ItemData> chairs = ChairsOf(map, table);
            var result = new Result(new List<int>(), chairs.Count, 0, false);
            if (chairs.Count == 0) return result;
            HashSet<string> packs = map.Items.Select(i => Catalog.Get(i.Asset)?.Pack).ToHashSet();
            Kind[] order = Kinds.OrderBy(k => packs.Contains(Catalog.Get(k.Plate).Pack) ? 0 : 1).ToArray();
            Kind kind = order[(turn % order.Length + order.Length) % order.Length];
            // What can be in the way; the chairs themselves are partly under the table.
            List<ItemData> near = map.Items.Where(i => i != table && i.Floor == table.Floor && !chairs.Contains(i) && Layout.Away(table, i.X, i.Z) < 1.5f).ToList();
            int left = Furnish.ViewsLeft(map), laid = 0;
            foreach (ItemData chair in chairs)
            {
                List<ItemData> place = Place(table, chair, kind, near);
                if (place.Count == 0) continue;
                int cost = place.Sum(i => Furnish.CostOf(Catalog.Get(i.Asset)));
                if (cost > left || map.Items.Count + place.Count > MapFile.MaxItems) { result = result with { Full = true }; break; }
                left -= cost;
                laid++;
                foreach (ItemData item in place)
                {
                    item.Id = map.TakeId();
                    map.Items.Add(item);
                    near.Add(item);
                    result.Added.Add(item.Id);
                }
            }
            return result with { Laid = laid };
        }

        /// <summary>For one chair; empty when there is no place for the plate. What else doesn't fit is left out.</summary>
        private static List<ItemData> Place(ItemData table, ItemData chair, Kind kind, List<ItemData> near)
        {
            var place = new List<ItemData>();
            Asset plate = Catalog.Get(kind.Plate);
            float look = Inward(table, chair), radius = MathF.Max(plate.Width, plate.Depth) / 2f;
            var (sin, cos) = MathF.SinCos(look * Rad);
            var (x, z) = Edge(table, chair, radius);
            (x, z) = (x + sin * (radius + FromEdge), z + cos * (radius + FromEdge));
            if (!Put(plate.Id, 0f, 0f, look)) return place;
            if (kind.Left is { } l) Beside(l, -1f);
            if (kind.Right is { } r) Beside(r, 1f);
            Asset glass = Catalog.Get(kind.Glass);
            float half = MathF.Max(glass.Width, glass.Depth) / 2f;
            Put(glass.Id, radius + half, 0.11f + half + Between, look);
            return place;

            void Beside((string id, int head) what, float side)
            {
                Asset asset = Catalog.Get(what.id);
                float wide = what.head == 0 ? asset.Width : asset.Depth;
                Put(what.id, side * (radius + Between + wide / 2f), 0f, look - 90f * what.head);
            }

            bool Put(string id, float right, float ahead, float angle)
            {
                var item = new ItemData { Asset = id, Floor = table.Floor, X = x + cos * right + sin * ahead, Z = z - sin * right + cos * ahead, Y = table.Y + Catalog.Get(table.Asset).Top * table.Size, Angle = Layout.Degrees(angle), Control = Wiring.Usual(id) };
                if (!OnTop(table, item) || near.Exists(o => InIt(item, o)) || place.Exists(o => InIt(item, o))) return false;
                place.Add(item);
                return true;
            }
        }

        /// <summary>As <see cref="Placing.Overlap"/>, that goes past what is as thin as a plate.</summary>
        private static bool InIt(ItemData a, ItemData b)
        {
            var (aw, ah, ad) = Layout.SizeOf(a);
            var (bw, bh, bd) = Layout.SizeOf(b);
            if (a.Y > b.Y + bh || b.Y > a.Y + ah) return false;
            const float touch = 0.004f;
            return !Apart(a, b, aw, ad, bw, bd) && !Apart(b, a, bw, bd, aw, ad);

            // Along the two sides of the first there is place between them.
            static bool Apart(ItemData a, ItemData b, float aw, float ad, float bw, float bd)
            {
                var (sin, cos) = MathF.SinCos((b.Angle - a.Angle) * Rad);
                (sin, cos) = (MathF.Abs(sin), MathF.Abs(cos));
                var (right, forward) = Layout.Own(a, b.X, b.Z);
                return MathF.Abs(right) > (aw + bw * cos + bd * sin) / 2f - touch || MathF.Abs(forward) > (ad + bw * sin + bd * cos) / 2f - touch;
            }
        }

        private static bool IsRound(ItemData table) => Catalog.Get(table.Asset).Name.Contains("round", StringComparison.OrdinalIgnoreCase) && Layout.SizeOf(table) is var (w, _, d) && MathF.Abs(w - d) < 0.1f * w;

        /// <summary>All of it is on the table: also at the corners, and on a round one within its edge.</summary>
        private static bool OnTop(ItemData table, ItemData item)
        {
            var (tw, _, td) = Layout.SizeOf(table);
            var (w, _, d) = Layout.SizeOf(item);
            var (sin, cos) = MathF.SinCos(item.Angle * Rad);
            foreach (var (r, f) in new[] { (w / 2f, d / 2f), (w / 2f, -d / 2f), (-w / 2f, d / 2f), (-w / 2f, -d / 2f) })
            {
                var (right, forward) = Layout.Own(table, item.X + r * cos + f * sin, item.Z + f * cos - r * sin);
                // The corners of the space around a plate or glass are empty, so a little over the edge is none.
                if (IsRound(table) ? MathF.Sqrt(right * right + forward * forward) > tw / 2f + 0.02f : MathF.Abs(right) > tw / 2f || MathF.Abs(forward) > td / 2f) return false;
            }
            return Placing.StandsOn(item, table);
        }

        /// <summary>The way somebody looks over the table from the side where the chair is.</summary>
        private static float Inward(ItemData table, ItemData chair)
        {
            if (IsRound(table)) return MathF.Atan2(table.X - chair.X, table.Z - chair.Z) / Rad;
            var (right, forward, _) = Placing.SideOf(table, chair.X, chair.Z);
            return table.Angle + MathF.Atan2(table.Mirror ? right : -right, -forward) / Rad;
        }

        /// <summary>The place at the edge of the table before a chair, not so near to a corner that the plate sticks out.</summary>
        private static (float x, float z) Edge(ItemData table, ItemData chair, float radius)
        {
            var (w, _, d) = Layout.SizeOf(table);
            var (r, f) = Layout.Own(table, chair.X, chair.Z);
            if (IsRound(table)) return MathF.Max(0.01f, MathF.Sqrt(r * r + f * f)) is var away ? Placing.InWorld(table, r / away * w / 2f, f / away * w / 2f) : default;
            var (right, forward, _) = Placing.SideOf(table, chair.X, chair.Z);
            float Keep(float along, float half) => half < radius ? 0f : Math.Clamp(along, radius - half, half - radius);
            return right != 0f ? Placing.InWorld(table, right * w / 2f, Keep(f, d / 2f)) : Placing.InWorld(table, Keep(r, w / 2f), forward * d / 2f);
        }

        private static float Apart(float a, float b) => MathF.Abs(MathF.IEEERemainder(a - b, 360f));
    }
}
