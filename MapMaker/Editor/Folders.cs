using System;
using System.Collections.Generic;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// Which thing stands on which, for the folders in the hierarchy. Worked out from their places, and never saved. Things are first
    /// sorted from west to east, so that only the few that are near each other are really looked at.
    /// </summary>
    public sealed class Folders
    {
        private readonly List<ItemData> _loose = new();
        private readonly List<float> _at = new();
        private readonly Dictionary<ItemData, ItemData> _on = new();
        private readonly Dictionary<ItemData, List<ItemData>> _in = new();
        private readonly Stack<List<ItemData>> _spare = new();
        private static readonly Comparison<ItemData> WestFirst = (a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Id.CompareTo(b.Id);

        public ItemData On(ItemData item) => _on.GetValueOrDefault(item);
        /// <summary>What stands on it, in the order of the map; null when nothing does.</summary>
        public List<ItemData> In(ItemData item) => _in.GetValueOrDefault(item);

        /// <summary>With what stands on those things too.</summary>
        public int Count(ItemData item)
        {
            if (In(item) is not { } inside) return 0;
            int count = inside.Count;
            foreach (ItemData one in inside) count += Count(one);
            return count;
        }

        public void Find(List<ItemData> items)
        {
            foreach (List<ItemData> list in _in.Values) { list.Clear(); _spare.Push(list); }
            _on.Clear();
            _in.Clear();
            _loose.Clear();
            _at.Clear();
            foreach (ItemData item in items) if (item.Y >= 0.005f && !Hideout.Is(item) && Catalog.Get(item.Asset)?.Stands is not (Stands.Wall or Stands.Ceiling)) _loose.Add(item);
            PartsIn(items);
            _loose.Sort(WestFirst);
            foreach (ItemData item in _loose) _at.Add(item.X);
            if (_loose.Count > 0) foreach (ItemData on in items)
            {
                if (Placing.IsFlat(on) || Barrier.IsBox(on)) continue; // a rug takes nothing along either
                var (w, h, d) = Layout.SizeOf(on);
                float reach = (w + d) / 2f + 0.1f, top = on.Y + h + 0.05f;
                int n = _at.BinarySearch(on.X - reach);
                for (n = n < 0 ? ~n : n; n < _loose.Count && _at[n] <= on.X + reach; n++)
                {
                    ItemData item = _loose[n];
                    // The lower one carries the other, so that no two things can stand on each other.
                    if (item.Floor != on.Floor || MathF.Abs(item.Z - on.Z) > reach || item.Y > top || item.Y < on.Y || item.Y == on.Y && item.Id <= on.Id) continue;
                    if (Placing.StandsOn(item, on) && (!_on.TryGetValue(item, out ItemData other) || Closer(item, on, other))) _on[item] = on;
                }
            }
            foreach (ItemData item in items)
            {
                if (!_on.TryGetValue(item, out ItemData on)) continue;
                if (!_in.TryGetValue(on, out List<ItemData> list)) _in[on] = list = _spare.Count > 0 ? _spare.Pop() : new List<ItemData>();
                list.Add(item);
            }
        }

        /// <summary>The parts of a hiding place are in its box, unless they stand on another part.</summary>
        private void PartsIn(List<ItemData> items)
        {
            foreach (ItemData box in items)
                if (Hideout.Is(box)) foreach (ItemData o in items) if (o.Hide == box.Id) _on[o] = box;
        }

        /// <summary>Of two things under it the higher one, like a tray on a table; or else the smaller one.</summary>
        private static bool Closer(ItemData item, ItemData a, ItemData b)
        {
            if (Hideout.Is(b)) return true;
            if (MathF.Abs(a.Y - b.Y) > 0.01f) return a.Y > b.Y;
            var (aw, _, ad) = Layout.SizeOf(a);
            var (bw, _, bd) = Layout.SizeOf(b);
            return aw * ad < bw * bd;
        }
    }
}
