using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>Puts several things in one line, at one height, or with as much space between them. The first one stays where it is.</summary>
    public static class LineUp
    {
        /// <summary>Whether the row runs from west to east.</summary>
        private static bool AlongX(IReadOnlyList<ItemData> all) => all.Max(i => i.X) - all.Min(i => i.X) >= all.Max(i => i.Z) - all.Min(i => i.Z);

        /// <summary>Their backs in line when they all look the same way out of the row; otherwise their middles.</summary>
        public static void Row(IReadOnlyList<ItemData> all)
        {
            bool x = AlongX(all);
            ItemData first = all[0];
            float look = Placing.LooksTo(first);
            bool backs = all.All(i => MathF.Abs(MathF.IEEERemainder(Placing.LooksTo(i) - look, 360f)) < 1f) && MathF.Abs(x ? MathF.Cos(look * MathF.PI / 180f) : MathF.Sin(look * MathF.PI / 180f)) > 0.99f;
            float way = (x ? MathF.Cos(look * MathF.PI / 180f) : MathF.Sin(look * MathF.PI / 180f)) > 0f ? 1f : -1f;
            float Deep(ItemData i) => backs ? way * (x ? Layout.Footprint(i).depth : Layout.Footprint(i).width) / 2f : 0f;
            float line = (x ? first.Z : first.X) - Deep(first);
            foreach (ItemData i in all) if (x) i.Z = line + Deep(i); else i.X = line + Deep(i);
        }

        /// <summary>The outer two stay; the others get as much space on both sides.</summary>
        public static void Spread(IReadOnlyList<ItemData> all)
        {
            bool x = AlongX(all);
            float Wide(ItemData i) => x ? Layout.Footprint(i).width : Layout.Footprint(i).depth;
            float At(ItemData i) => x ? i.X : i.Z;
            List<ItemData> row = all.OrderBy(At).ToList();
            float from = At(row[0]) + Wide(row[0]) / 2f, to = At(row[^1]) - Wide(row[^1]) / 2f;
            float space = (to - from - row.Skip(1).Take(row.Count - 2).Sum(Wide)) / (row.Count - 1);
            foreach (ItemData i in row.Skip(1).Take(row.Count - 2))
            {
                float at = from + space + Wide(i) / 2f;
                if (x) i.X = at; else i.Z = at;
                from = at + Wide(i) / 2f;
            }
        }

        /// <summary>What hangs on a wall has its middle at one height, all else its underside.</summary>
        public static void Height(IReadOnlyList<ItemData> all)
        {
            static bool Hangs(ItemData i) => Catalog.Get(i.Asset)?.Stands == Stands.Wall;
            ItemData first = all[0];
            float middle = first.Y + Layout.SizeOf(first).height / 2f;
            foreach (ItemData i in all.Skip(1))
            {
                float high = Layout.SizeOf(i).height;
                i.Y = Math.Clamp(Hangs(first) && Hangs(i) ? middle - high / 2f : first.Y, 0f, MathF.Max(0f, Layout.Height - high));
            }
        }

        /// <summary>All look the way the first one does.</summary>
        public static void Look(IReadOnlyList<ItemData> all)
        {
            float look = Placing.LooksTo(all[0]);
            foreach (ItemData i in all.Skip(1)) i.Angle = Placing.Facing(i, look);
        }
    }
}
