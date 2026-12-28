using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>Several pieces of furniture chosen at once, and pieces that are locked.</summary>
    public sealed partial class EditorSession
    {
        private int _selectedId;
        private readonly List<int> _also = new();

        /// <summary>The thing that was chosen first. Choosing another one lets go of the rest.</summary>
        private int _selected
        {
            get => _selectedId;
            set
            {
                if (value == _selectedId) return;
                (_selectedId, _ownLamp) = (value, 0);
                if (value != 0) LetGo();
                _also.Clear();
            }
        }

        private IEnumerable<ItemData> Chosen() => Map.Items.Where(o => o.Id == _selectedId || _also.Contains(o.Id));

        /// <summary>Adds a piece to what is chosen, or takes it away.</summary>
        private void AddOrDrop(int id)
        {
            if (Map.Items.FirstOrDefault(o => o.Id == id) is not { } item) return;
            if (id == _selectedId)
            {
                if (_also.Count == 0) { _selected = 0; return; }
                // The next one becomes the first.
                var rest = _also.ToList();
                _selected = rest[0];
                _also.AddRange(rest.Skip(1));
            }
            else if (!_also.Remove(id))
            {
                if (item.Locked || SelectedItem?.Locked == true) Say("A locked thing can only be chosen by itself", true);
                else _also.Add(id);
            }
        }

        private bool _framing;

        /// <summary>Shift + drag over the floor: everything whose middle is in the frame is chosen too, but nothing that is locked.</summary>
        private void ChooseFramed(EditorInput i)
        {
            (_act, _framing) = (Act.None, false);
            float x0 = MathF.Min(_pressX, i.X), x1 = MathF.Max(_pressX, i.X), y0 = MathF.Min(_pressY, i.Y), y1 = MathF.Max(_pressY, i.Y);
            var ids = new List<int>();
            foreach (ItemData o in Here.Items)
            {
                if (o.Locked || _unseen.Contains(o.Id) || Hideout.Is(o) && o.Id == HideId) continue;
                if (!Eye.OnScreen(new System.Numerics.Vector3(o.X, o.Y + Layout.SizeOf(o).height / 2f, o.Z), out float x, out float y) || x < x0 || x > x1 || y < y0 || y > y1) continue;
                int id = WholeOf(o.Id);
                if (!ids.Contains(id)) ids.Add(id);
            }
            int more = ChooseAlso(ids);
            Say(more == 0 ? "There is nothing more in it" : $"{more} thing(s) chosen");
        }

        /// <summary>Chooses these besides what is chosen already.</summary>
        /// <returns>How many are new.</returns>
        private int ChooseAlso(List<int> ids)
        {
            var now = SelectedItem is { Locked: false } first ? _also.Prepend(first.Id).ToList() : new List<int>();
            int had = now.Count;
            foreach (int id in ids) if (!now.Contains(id)) now.Add(id);
            if (now.Count == had) return 0;
            _selected = now[0];
            _also.Clear();
            _also.AddRange(now.Skip(1));
            OpenRowOf(_selected);
            return now.Count - had;
        }

        private void Frame(DrawList d, in EditorInput i)
        {
            if (_act != Act.Frame) return;
            float x = MathF.Min(_pressX, i.X), y = MathF.Min(_pressY, i.Y), w = MathF.Abs(i.X - _pressX), h = MathF.Abs(i.Y - _pressY);
            d.Fill(x, y, w, h, Theme.Fade(Theme.Ice, 0x28));
            d.Outline(x, y, w, h, 1f, Theme.Ice);
        }

        /// <summary>What goes along with an item: what stands on it, or the parts of a hiding place, and when it is the chosen one also the rest of the group.</summary>
        private List<ItemData> With(List<ItemData> items, ItemData item)
        {
            List<ItemData> along = AlongWith(items, item);
            if (item.Id != _selectedId || _also.Count == 0) return along;
            var all = new HashSet<ItemData>(along);
            foreach (ItemData other in items.Where(o => _also.Contains(o.Id)))
            {
                all.Add(other);
                all.UnionWith(AlongWith(items, other));
            }
            all.Remove(item);
            return all.ToList();
        }

        /// <summary>Tells it, too.</summary>
        private bool IsLocked()
        {
            if (SelectedItem is not { Locked: true }) return false;
            Say("This is locked. \"Locked\" on the right sets it free.", true);
            return true;
        }

        private void SetLock(bool on)
        {
            StopTyping();
            foreach (ItemData item in Chosen().SelectMany(o => Hideout.Is(o) ? Hideout.PartsOf(Map.Items, o.Id).Append(o) : new[] { o }.AsEnumerable()).ToList()) item.Locked = on;
            Done();
            if (on) Say("Locked: clicks in the picture go past it. In the list on the left it can still be chosen.");
        }
    }
}
