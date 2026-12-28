using System;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>The two small toggles right under Move, Turn, Copy and Remove: "Can pick up" and "Can collide". See <see cref="Handling"/>.</summary>
    public sealed partial class EditorSession
    {
        private static readonly Func<ItemData, string> PickUpLock = Handling.PickUpLock, CollideLock = Handling.CollideLock;
        private static readonly Func<ItemData, bool> PicksUp = Handling.CanPickUp, Collides = Handling.Collides;
        private static readonly Action<ItemData, bool> SetPickUp = Handling.SetPickUp, SetCollide = Handling.SetCollide;

        private void HandlingPart(DrawList d, Ui ui, EditorInput i, float x, ref float y, float w, ItemData item)
        {
            float half = (w - 6f) / 2f;
            HandlingToggle(d, ui, i, x, y, half, item, "Can pick up", PickUpLock, PicksUp, SetPickUp, "Players can take it and throw it in a match");
            HandlingToggle(d, ui, i, x + half + 6f, y, half, item, "Can collide", CollideLock, Collides, SetCollide, "Off: players, things and the ghost go through it");
            y += 31f;
        }

        private void HandlingToggle(DrawList d, Ui ui, EditorInput i, float x, float y, float w, ItemData item, string text, Func<ItemData, string> locked, Func<ItemData, bool> isOn, Action<ItemData, bool> set, string tip)
        {
            // Of several things the first one that can change says how it is now.
            ItemData first = locked(item) == null ? item : null;
            if (first == null && _also.Count > 0) foreach (ItemData o in Map.Items) if (_also.Contains(o.Id) && locked(o) == null) { first = o; break; }
            bool free = first != null, on = isOn(first ?? item), over = ui.Over(x, y, w, 24f);
            d.Box(x, y + 4f, 16f, 16f, !free ? Theme.Raised : on ? over ? Theme.BlueOver : Theme.Blue : over ? Theme.DeepOver : Theme.Deep, free && on ? Theme.Blue : Theme.Edge);
            if (on) d.Icon(x + 2f, y + 6f, 12f, "good", free ? Theme.OnBlue : Theme.Faint);
            d.Text(x + 23f, y, w - 23f, 24f, text, 13, !free ? Theme.Faint : over ? Theme.Text : Theme.Body);
            if (!over) return;
            (ui.Tip, ui.TipX, ui.TipY) = (free ? tip : locked(item), x + w / 2f, y + 24f);
            if (!free || !i.LeftDown || _act != Act.None) return;
            StopTyping();
            if (IsLocked()) return;
            foreach (ItemData o in Chosen()) if (locked(o) == null) set(o, !on);
            Done();
        }
    }
}
