using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// The part of the inspector for furniture with shelves: each shelf as a row of places. Click a free one, choose things in the
    /// browser, and they go into it one after the other; or let it fill itself.
    /// </summary>
    public sealed partial class EditorSession
    {
        private const string SlotsPart = "Shelves and slots";
        private int _slotWide = 1, _slotItem, _slotAt = -1, _fills;
        // Worked out again only when the map, the furniture or the size of the places changes.
        private (int item, int wide, int version) _slotsFor = (0, 0, -1);
        private bool _slotDoors;
        private List<Slot> _slots = new();
        private ItemData[] _slotThings = Array.Empty<ItemData>();
        private readonly List<(string title, int columns, List<List<int>> rows)> _slotRows = new();

        /// <summary>The place that the next thing from the browser goes to; -1 when there is none.</summary>
        private int ActiveSlot => _slotAt >= 0 && _slotItem == _selected && SelectedItem != null && _slotAt < _slots.Count ? _slotAt : -1;

        private bool HasSlots(ItemData item)
        {
            if (Catalog.Get(item.Asset) is not { Table: true }) return false;
            // While it moves, what is in it moves along: then it's the same until it's put down.
            if (_slotsFor.item == item.Id && _slotsFor.wide == _slotWide && (_slotsFor.version == Version || _act != Act.None)) return _slots.Count > 0;
            if (_slotsFor.item != item.Id || _slotsFor.wide != _slotWide) _slotAt = -1;
            _slotsFor = (item.Id, _slotWide, Version);
            _slots = Slots.Of(item, Slots.Sizes[_slotWide].wide);
            _slotThings = _slots.ConvertAll(s => Slots.In(Map.Items, item, s)).ToArray();
            _slotDoors = Leaves.Shut(item.Asset).Any();
            _slotRows.Clear();
            // From left to right as somebody sees them who stands before it.
            float look = (Placing.LooksTo(item) + 180f) * MathF.PI / 180f, rx = MathF.Cos(look), rz = -MathF.Sin(look);
            float Seen(int n) { var (x, _, z) = Slots.At(item, _slots[n]); return x * rx + z * rz; }
            int levels = _slots.Count == 0 ? 0 : _slots.Max(s => s.Level) + 1;
            for (int level = levels - 1; level >= 0; level--)
            {
                List<int> here = Enumerable.Range(0, _slots.Count).Where(n => _slots[n].Level == level).ToList();
                if (here.Count == 0) continue;
                List<List<int>> rows = here.GroupBy(n => _slots[n].Row).OrderByDescending(g => g.Key).Select(g => g.OrderBy(Seen).ToList()).ToList();
                _slotRows.Add(($"{_slots[here[0]].Y:0.00} m up, {MathF.Min(here.Max(n => _slots[n].Free), 9f):0.00} m high", rows.Max(r => r.Count), rows));
            }
            return _slots.Count > 0;
        }

        private void SlotsOf(DrawList d, Ui ui, EditorInput i, float x, ref float y, float w, ItemData item)
        {
            bool Third(int n, int of, float at, string text, bool on, bool enabled = true) => ui.Button(x + n * (w + 6f) / of, at, (w - (of - 1) * 6f) / of, 28f, text, on, enabled, Align.Middle, 0, 13) && _act == Act.None;
            for (int n = 0; n < Slots.Sizes.Length; n++) if (Third(n, Slots.Sizes.Length, y, Slots.Sizes[n].name, _slotWide == n)) { StopTyping(); (_slotWide, _slotAt) = (n, -1); }
            y += 33f;
            if (_slotDoors)
            {
                bool inside = _open.Contains(item.Id);
                if (ui.Button(x, y, w, 28f, inside ? "Show its doors again" : "Look inside: hide its doors", inside, true, Align.Middle, 0, 13) && _act == Act.None)
                {
                    StopTyping();
                    if (!_open.Remove(item.Id)) _open.Add(item.Id);
                    Changed();
                }
                y += 33f;
            }

            int active = ActiveSlot, over = -1;
            foreach (var (title, columns, rows) in _slotRows)
            {
                d.Text(x, y, w, 18f, title, 12, Dim);
                y += 18f;
                float side = MathF.Min(42f, (w + 3f) / columns - 3f);
                foreach (List<int> row in rows)
                {
                    for (int c = 0; c < row.Count; c++)
                    {
                        int n = row[c];
                        float bx = x + c * (side + 3f);
                        ItemData thing = _slotThings[n];
                        d.Fill(bx, y, side, side, thing != null ? CardBack : Theme.Deep);
                        if (thing == null) { d.Fill(bx + side / 2f - 4f, y + side / 2f - 1f, 8f, 2f, Dim); d.Fill(bx + side / 2f - 1f, y + side / 2f - 4f, 2f, 8f, Dim); }
                        else if (HasPicture == null || HasPicture(thing.Asset)) d.Picture(bx, y, side, thing.Asset);
                        bool at = ui.Over(bx, y, side, side);
                        if (at || n == active) d.Outline(bx, y, side, side, n == active ? 3f : 2f, n == active ? Accent : 0xFFFFFFFFu);
                        if (!at) continue;
                        over = n;
                        if (!i.LeftDown || _act != Act.None) continue;
                        StopTyping();
                        (_slotItem, _slotAt) = (item.Id, n == active ? -1 : n);
                    }
                    y += side + 3f;
                }
                y += 3f;
            }

            active = ActiveSlot;
            ItemData chosen = active >= 0 ? _slotThings[active] : null, named = over >= 0 ? _slotThings[over] : chosen;
            d.Text(x, y, w, 21f, Ui.Cut(named != null ? NameOf(named) : active >= 0 ? "Now choose things in the browser below." : "Click a place, then choose things below.", w, 13, false), 13, active >= 0 ? Accent : Dim);
            y += 24f;
            if (chosen != null)
            {
                if (Third(0, 2, y, "Take it out", false)) { StopTyping(); TakeOut(chosen); Done(); }
                else if (Third(1, 2, y, "Select it", false)) { StopTyping(); _slotAt = -1; SelectThing(chosen.Id); return; }
                y += 33f;
            }
            d.Text(x, y, w, 21f, "Fill the free places with", 13, Ink);
            y += 23f;
            for (int n = 0; n < Stock.Kinds.Length; n++)
                if (Third(n % 3, 3, y + n / 3 * 32f, Stock.Kinds[n].Name, false)) { StopTyping(); FillWith(item, Stock.Kinds[n]); return; }
            y += (Stock.Kinds.Length + 2) / 3 * 32f + 2f;
            bool any = Array.Exists(_slotThings, static t => t != null);
            if (Third(0, 1, y, "Empty it", false, any)) { StopTyping(); EmptyIt(item); return; }
            y += 34f;
        }

        /// <summary>As a click on it in the list.</summary>
        public void SelectThing(int id)
        {
            _also.Clear();
            _selected = id;
            OpenRowOf(id);
        }

        /// <summary>With what stands on it.</summary>
        private void TakeOut(ItemData thing)
        {
            foreach (ItemData rider in Placing.Riders(Map.Items, thing)) Map.Items.Remove(rider);
            Map.Items.Remove(thing);
        }

        private void EmptyIt(ItemData item)
        {
            List<ItemData> inside = Placing.Riders(Map.Items, item).Where(o => !o.Locked).ToList();
            foreach (ItemData o in inside) Map.Items.Remove(o);
            _slotAt = -1;
            Done();
            Say(inside.Count == 0 ? "What is in it is locked" : $"{inside.Count} thing(s) taken out; Ctrl+Z puts them back");
        }

        private void FillWith(ItemData item, Stock.Kind kind)
        {
            int added = Stock.Fill(Map, item, _slots, kind, item.Id * 7919 + ++_fills);
            if (added == 0) { Say($"{kind.Name}: nothing fits in the free places", true); return; }
            _slotAt = -1;
            Done();
            Say($"{added} thing(s) put in; Ctrl+Z takes them out again");
        }

        /// <summary>From the browser: into the chosen place, and on to the next free one.</summary>
        /// <returns>False when no place is chosen: then it hangs on the mouse as always.</returns>
        private bool PutInSlot(Asset asset)
        {
            int at = ActiveSlot;
            if (at < 0 || _act != Act.None || !HasSlots(SelectedItem) || at >= _slots.Count) return false;
            ItemData item = SelectedItem, old = _slotThings[at];
            if (Map.Items.Count >= MapFile.MaxItems) { Say("This map is full", true); return true; }
            // What was there makes room, but only when the new one fits.
            List<ItemData> others = Map.Items;
            if (old != null)
            {
                var gone = Placing.Riders(Map.Items, old).Append(old).ToHashSet();
                others = Map.Items.Where(o => !gone.Contains(o)).ToList();
            }
            if (Slots.Put(others, item, _slots[at], asset, out string problem, shift: true) is not { } made) { Say($"{asset.Name} {problem}", true); return true; }
            if (old != null) TakeOut(old);
            made.Id = Map.TakeId();
            if (item.Hide != 0) (made.Hide, made.Only) = (item.Hide, Hideout.MayDiffer(made) ? item.Only : HideState.Always);
            Map.Items.Add(made);
            Done();
            HasSlots(item);
            _slotAt = old != null ? at : NextFree(at);
            if (_slotAt < 0) Say("Every place is taken now");
            return true;
        }

        private int NextFree(int from)
        {
            for (int n = 1; n < _slots.Count; n++) if (_slotThings[(from + n) % _slots.Count] == null) return (from + n) % _slots.Count;
            return -1;
        }

        /// <summary>The places in the 3D picture, while one of them is chosen.</summary>
        private void SlotLines(DrawList d)
        {
            int active = ActiveSlot;
            if (active < 0 || _act != Act.None || Marks.IsOff(SlotsPart)) return;
            ItemData item = SelectedItem;
            float look = Placing.LooksTo(item) * MathF.PI / 180f;
            Vector3 side = new(MathF.Cos(look), 0f, -MathF.Sin(look)), deep = new(MathF.Sin(look), 0f, MathF.Cos(look));
            for (int n = 0; n < _slots.Count; n++)
            {
                if (n != active && _slotThings[n] != null) continue;
                Slot s = _slots[n];
                var (x, y, z) = Slots.At(item, s);
                Vector3 middle = new(x, y + 0.01f, z), a = side * (s.Wide / 2f - 0.015f), b = deep * (s.Deep / 2f - 0.015f);
                uint color = n == active ? Accent : 0xFFFFFF60;
                int thick = n == active ? 3 : 1;
                Eye.Line(d, middle - a - b, middle + a - b, thick, color);
                Eye.Line(d, middle + a - b, middle + a + b, thick, color);
                Eye.Line(d, middle + a + b, middle - a + b, thick, color);
                Eye.Line(d, middle - a + b, middle - a - b, thick, color);
            }
        }
    }
}
