using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// A place for one thing on a shelf. Right and Forward are in metres from the middle of the furniture along its own axes, Y above
    /// the furniture's underside. Level counts shelves from below; Column from the left and Row from the front, as somebody
    /// sees them who stands before it.
    /// </summary>
    /// <param name="Wide">Along the front, and "Deep" away from it.</param>
    /// <param name="Free">The height up to the next shelf or the ceiling.</param>
    public readonly record struct Slot(int Shelf, int Level, int Column, int Row, float Right, float Y, float Forward, float Wide, float Deep, float Free);

    /// <summary>Divides the shelves of furniture into places, so that it can be filled without aiming.</summary>
    public static class Slots
    {
        public static readonly (string name, float wide)[] Sizes = { ("Small", 0.18f), ("Medium", 0.3f), ("Large", 0.5f) };
        public const int Most = 72;
        private const float OnIt = 0.006f, LeastWide = 0.1f, LeastHigh = 0.07f, Rad = MathF.PI / 180f;

        /// <summary>Parts of a slot, the nearest to its middle first; within it, or it would count for the slot beside it.</summary>
        private static readonly (float right, float forward)[] Shifts = Enumerable.Range(0, 81).Select(n => ((n % 9 - 4) * 0.11f, (n / 9 - 4) * 0.11f)).Where(s => s != (0f, 0f)).OrderBy(s => s.Item1 * s.Item1 + s.Item2 * s.Item2).ToArray();

        public static List<Slot> Of(ItemData item, float width)
        {
            var slots = new List<Slot>();
            if (Catalog.Get(item.Asset) is not { Table: true } asset || asset.Stands == Stands.Ceiling || asset.Group == "Seats") return slots;
            // Which way the front looks along its own axes; a quarter turn swaps wide and deep.
            float look = (MathF.Round(asset.Front / 90f) * 90f + 180f) * Rad, sin = MathF.Round(MathF.Sin(look)), cos = MathF.Round(MathF.Cos(look)), size = item.Size;
            List<float> levels = Placing.Levels(asset);
            foreach (var (shelf, n) in asset.Shelves.Select((s, n) => (s, n)).OrderBy(s => s.s.Y).ThenBy(s => s.s.X0))
            {
                float long1 = shelf.X1 - shelf.X0, long2 = shelf.Z1 - shelf.Z0, wide = (sin == 0f ? long1 : long2) * size, deep = (sin == 0f ? long2 : long1) * size;
                if (wide < LeastWide || deep < LeastWide) continue;
                int columns = Math.Max(1, (int)MathF.Round(wide / width)), rows = deep < MathF.Max(0.45f, width * 1.6f) ? 1 : Math.Clamp((int)(deep / MathF.Max(width, 0.25f)), 1, 4);
                int level = levels.FindLastIndex(y => y <= shelf.Y + 0.001f);
                float middleX = (shelf.X0 + shelf.X1) / 2f * size, middleZ = (shelf.Z0 + shelf.Z1) / 2f * size;
                for (int row = 0; row < rows; row++)
                    for (int column = 0; column < columns; column++)
                    {
                        float along = ((column + 0.5f) / columns - 0.5f) * wide * (item.Mirror ? -1f : 1f), away = ((row + 0.5f) / rows - 0.5f) * deep;
                        float right = middleX + along * cos + away * sin, forward = middleZ - along * sin + away * cos;
                        float free = Placing.FreeAbove(item, asset, shelf, right, forward);
                        if (free >= LeastHigh) slots.Add(new Slot(n, level, column, row, right, MathF.Max(shelf.Y * size, OnIt), forward, wide / columns, deep / rows, free));
                    }
            }
            return slots.Count <= Most ? slots : slots.Take(Most).ToList();
        }

        /// <summary>Where the middle of a slot is in the world; the height is above its floor.</summary>
        public static (float x, float y, float z) At(ItemData item, Slot slot) => Placing.InWorld(item, slot.Right, slot.Forward) is var (x, z) ? (x, item.Y + slot.Y, z) : default;

        /// <summary>What is on it: a thing whose middle is in this place, or else one that covers the middle of it.</summary>
        public static ItemData In(IReadOnlyList<ItemData> items, ItemData item, Slot slot)
        {
            var (x, y, z) = At(item, slot);
            float look = MathF.Round((Catalog.Get(item.Asset)?.Front ?? 180f) / 90f) * 90f;
            bool turned = MathF.Abs(MathF.Sin(look * Rad)) > 0.5f;
            float r = (turned ? slot.Deep : slot.Wide) / 2f, f = (turned ? slot.Wide : slot.Deep) / 2f;
            ItemData over = null;
            foreach (ItemData o in items)
            {
                if (o.Id == item.Id || o.Floor != item.Floor || MathF.Abs(o.Y - y) > 0.04f || MathF.Abs(o.X - x) + MathF.Abs(o.Z - z) > 3f) continue;
                var (right, forward) = Layout.Own(item, o.X, o.Z);
                if (MathF.Abs(right - slot.Right) <= r && MathF.Abs(forward - slot.Forward) <= f) return o;
                if (Layout.Covers(o, x, z)) over ??= o;
            }
            return over;
        }

        /// <summary>Makes a thing stand in a slot, with its front to the front of the furniture; it may stick out into the places beside it when those are free.</summary>
        /// <param name="shift">Also tries beside the middle of the slot, when something is in the way there.</param>
        /// <param name="problem">Why it can't, in a few words.</param>
        /// <returns>Null when it doesn't fit. It has no number and isn't in the map yet.</returns>
        public static ItemData Put(IReadOnlyList<ItemData> items, ItemData item, Slot slot, Asset asset, out string problem, float extraTurn = 0f, bool shift = false)
        {
            problem = "can't stand on a shelf";
            if (asset == null || asset.Stands is Stands.Wall or Stands.Ceiling || asset.Id is Catalog.Barrier or Catalog.Hideout || Stairs.Is(asset.Id)) return null;
            problem = $"is too high: {asset.Height:0.00} m, and there is {slot.Free:0.00} m";
            if (asset.Height > slot.Free + Placing.Tolerance) return null;
            Shelf shelf = Catalog.Get(item.Asset).Shelves[slot.Shelf];
            var (x, y, z) = At(item, slot);
            foreach (float turn in new[] { 0f, 90f })
            {
                var made = new ItemData { Asset = asset.Id, Floor = item.Floor, X = x, Y = y, Z = z, Angle = Placing.Facing(asset, Placing.LooksTo(item) + turn + extraTurn), Control = Wiring.Usual(asset.Id) };
                problem = "is too big for this shelf";
                if (!Placing.Fits(made, item, shelf)) continue;
                Placing.KeepOn(made, item, slot.Shelf);
                problem = "doesn't fit beside what is there";
                if (!items.Any(o => o.Id != item.Id && o.Floor == item.Floor && Placing.Overlap(made, o) && o.Asset != Catalog.Barrier)) { problem = null; return made; }
                if (!shift) continue;
                bool turned = MathF.Abs(MathF.Sin(MathF.Round(Catalog.Get(item.Asset).Front / 90f) * 90f * Rad)) > 0.5f;
                foreach (var (right, forward) in Shifts)
                {
                    (made.X, made.Z) = Placing.InWorld(item, slot.Right + right * (turned ? slot.Deep : slot.Wide), slot.Forward + forward * (turned ? slot.Wide : slot.Deep));
                    Placing.KeepOn(made, item, slot.Shelf);
                    if (items.Any(o => o.Id != item.Id && o.Floor == item.Floor && Placing.Overlap(made, o) && o.Asset != Catalog.Barrier)) continue;
                    if (Placing.Under(items, made, new Aim(made.X, made.Z, null, item.Id, slot.Shelf)).on?.Id != item.Id) continue;
                    problem = null;
                    return made;
                }
            }
            return null;
        }
    }
}
