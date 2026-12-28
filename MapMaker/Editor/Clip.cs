using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>Copy and paste, also from one map to another, and the copy that is kept in case the game stops.</summary>
    public sealed partial class EditorSession
    {
        private ItemData _clipItem;
        private List<ItemData> _clipRiders;
        private MapData _clipRoom;
        private WallPart _clipPart;

        /// <summary>All furniture in the chosen room, or in the room of the chosen thing.</summary>
        private void ChooseAll()
        {
            RoomData room = SelectedRoom ?? (SelectedItem is { } at ? Layout.RoomAt(Map, at) : null);
            if (room == null && SelectedItem == null) { Say("Choose a room or a thing first: Ctrl+A takes everything in that room", true); return; }
            RoomData main = Shape.Main(Map, room);
            List<int> all = Map.Items.Where(o => !o.Locked && o.Hide == 0 && Shape.Main(Map, Layout.RoomAt(Map, o)) == main).Select(o => o.Id).ToList();
            if (all.Count == 0) { Say("There is nothing in this room", true); return; }
            _tool = Tool.Select;
            int first = SelectedItem is { Locked: false } now ? now.Id : all[0];
            _selected = 0;
            _selected = first;
            _also.AddRange(all.Where(id => id != first));
            Say(all.Count == 1 ? "1 thing chosen" : $"{all.Count} things chosen");
        }

        private void CopyThings(bool cut)
        {
            if (_selected == 0 || cut && IsLocked()) return;
            (_clipItem, _clipRiders, _clipRoom, _clipPart) = (null, null, null, null);
            if (SelectedItem is { } item) (_clipItem, _clipRiders) = (item.Clone(), With(Map.Items, item).ConvertAll(r => r.Clone()));
            else if (SelectedRoom is { } room) _clipRoom = Presets.FromRoom(Map, room);
            else if (SelectedPart is { } part) _clipPart = part.Clone();
            else { Say("This can't be copied", true); return; }
            if (cut) Delete();
            Say(cut ? "Cut: Ctrl+V puts it back, also in another map" : "Copied: Ctrl+V hangs it on the mouse, also in another map");
        }

        private void PasteThings()
        {
            StopTyping();
            if (_clipItem != null) HangItem(_clipItem, _clipRiders);
            else if (_clipRoom != null) HangRoom(_clipRoom);
            else if (_clipPart != null) HangLike(_clipPart);
            else Say("Nothing is copied yet: choose something and press Ctrl+C", true);
        }

        /// <summary>In another map the copied lamps have other switches.</summary>
        private void ClipToOtherMap()
        {
            if (_clipItem == null) return;
            if (!Hideout.Is(_clipItem)) foreach (ItemData item in _clipRiders.Append(_clipItem)) if (!_clipRiders.Exists(o => o.Id == item.Hide)) (item.Hide, item.Only, item.Turned) = (0, HideState.Always, 0f);
            foreach (ItemData item in _clipRiders.Append(_clipItem))
                if (item.Switches != null) (item.Switches, item.Control) = (null, Wiring.Usual(item.Asset));
        }

        // ── Kept in case the game stops ─────────────────────────────────────────

        private const float KeepEvery = 45f;
        private MapStore _unsaved;
        private string _keptText, _keptName, _lostName;
        private float _keepAt = KeepEvery;
        private bool _lookedForLost;

        private MapStore Lost => _unsaved ??= new MapStore(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_maps.Folder)), "unsaved"));

        /// <summary>Now and then, and only what has changed.</summary>
        private void KeepSafe()
        {
            if (_time < _keepAt || _act != Act.None) return;
            _keepAt = _time + KeepEvery;
            if (!Unsaved || _undo.Count == 0 || Map.Rooms.Count == 0 || _keptText == _lastText) return;
            try
            {
                if (_keptName != null && _keptName != Map.Name) Lost.Delete(_keptName);
                Lost.Save(Map);
                (_keptText, _keptName) = (_lastText, Map.Name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // the next time, or else it isn't kept
        }

        /// <summary>It was saved, or doesn't have to be.</summary>
        private void ForgetKept()
        {
            if (_keptName == null) return;
            try { Lost.Delete(_keptName); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            (_keptText, _keptName) = (null, null);
        }

        /// <summary>On the start screen: what wasn't saved when the game stopped.</summary>
        /// <returns>True when it is there and takes a line of the screen.</returns>
        private bool LostMap(DrawList d, Ui ui, float x, float y, float w)
        {
            if (!_lookedForLost)
            {
                _lookedForLost = true;
                try { _lostName = Lost.Names().FirstOrDefault(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (_lostName == null) return false;
            d.Box(x, y, w, 44f, Theme.Deep, Theme.DeepEdge, 8);
            d.Icon(x + 14f, y + 13f, 18f, "undo", Theme.BlueText);
            d.Text(x + 42f, y, w - 330f, 44f, Ui.Cut($"The game stopped before \"{_lostName}\" was saved.", w - 330f, 14, false), 14, Theme.Text);
            if (ui.Button(x + w - 272f, y + 7f, 150f, 30f, "Open it again", false, true, Align.Middle, Theme.Blue, 13))
            {
                StopTyping();
                try
                {
                    MapData map = Lost.Load(_lostName);
                    Use(map, _maps.Exists(map.Name) ? map.Name : null);
                    _savedText = ""; // it differs from what is saved
                    (_keptName, _lostName, _dialog) = (map.Name, null, Dialog.None);
                    Say("This is how it was. Save it to keep it.");
                }
                catch (Exception ex) { Say($"{_lostName}: {ex.Message}", true); _lostName = null; }
            }
            if (ui.Button(x + w - 114f, y + 7f, 100f, 30f, "Forget it", false, true, Align.Middle, 0, 13))
            {
                try { Lost.Remove(_lostName); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                _lostName = null;
            }
            return true;
        }

        // ── Invisible walls ─────────────────────────────────────────────────────

        private void HangBarrier()
        {
            StopTyping();
            HangItem(new ItemData { Asset = Catalog.Barrier });
        }

        /// <summary>Of all invisible walls that are chosen, or of a hiding place.</summary>
        private void SizeBarrier(float width, float height, float depth)
        {
            if (IsLocked()) return;
            bool hide = SelectedItem is { } first && Hideout.Is(first);
            foreach (ItemData box in Chosen().Where(hide ? Hideout.Is : Barrier.Is)) box.Box = hide ? Hideout.Sized(width, height, depth) : Barrier.Sized(width, height, depth);
            Done();
        }

        // ── All keys ────────────────────────────────────────────────────────────

        private static readonly (string head, (string key, string does)[] keys)[] HelpKeys =
        {
            ("Looking around", new[] { ("1  2  3", "Build, free and walking camera"), ("Right button", "Hold: look around (free), turn (build)"), ("W A S D", "Move or fly; with Shift faster"), ("Q  E", "Turn (build), down and up (free)"), ("Middle button", "Drag: around it (free), move (build)"), ("Wheel", "Closer; while looking: how fast"), ("F", "Close to what is chosen"), ("Home / End", "One floor up or down"), ("Walking", "Click a door to open it") }),
            ("Building", new[] { ("G or drag", "Move"), ("R", "Turn; 90 and Enter: that many degrees"), ("Shift", "Placing: in steps, against walls, in line"), ("Alt", "Placing: slow and exact, no snapping"), ("X  Y  Z", "Moving: only east-west, north-south, up-down"), ("M", "Mirror, or the hinge on the other side"), ("Wheel", "Placing: how high; turning: steps"), ("Page up / down", "Higher or lower"), ("Arrows", "A centimetre further; with Shift ten"), ("Esc, right click", "Stop, or let go") }),
            ("Choosing and copying", new[] { ("Shift + click", "Choose more, or join rooms; painting: one wall"), ("Shift + drag", "Over the floor: all in the frame"), ("Ctrl + click", "Placing: several, also rooms"), ("Ctrl + A", "Everything in the room"), ("Ctrl + C  X  V", "Copy, cut and paste, also to another map"), ("Ctrl + D", "Another one on the mouse"), ("I", "The same as under the mouse, once more"), (",  .", "Another thing of the same type"), ("Ctrl + Z  Y", "Undo and redo") }),
            ("Other", new[] { ("T or Delete", "Take away"), ("Ctrl + S", "Save"), ("Ctrl + F", "Search everything"), ("/", "Search the assets"), ("N", "Names of the rooms on or off"), ("Pull a number", "Drag its name left or right"), ("F1", "This list") })
        };

        private void HelpOver(DrawList d, Ui ui, EditorInput i, float width, bool open)
        {
            const float w = 1080f, h = 688f, row = 28f, wide = w / 2f - 42f;
            float x = (width - w) / 2f, y = (High - h) / 2f;
            d.Fill(0f, 0f, width, High, 0x000000A0);
            d.Box(x, y, w, h, Theme.Surface, Theme.Edge, 12);
            d.Icon(x + 28f, y + 24f, 24f, "help", Theme.BlueText);
            d.Text(x + 62f, y + 18f, 400f, 36f, "All keys", 22, Theme.Text, Align.Left, true);
            bool close = ui.Button(x + w - 118f, y + 20f, 90f, 32f, "Close", false, true, Align.Middle, 0, 14, "close");
            for (int n = 0; n < HelpKeys.Length; n++)
            {
                float cx = x + 28f + n % 2 * (wide + 28f), cy = y + (n < 2 ? 74f : 392f);
                d.Text(cx, cy, wide, 26f, HelpKeys[n].head, 14, Theme.BlueText, Align.Left, true);
                cy += 30f;
                foreach (var (key, does) in HelpKeys[n].keys)
                {
                    float kw = Ui.Wide(key, 12, true) + 18f;
                    d.Box(cx, cy + 2f, kw, row - 6f, Theme.Raised, Theme.Edge);
                    d.Text(cx, cy + 2f, kw, row - 6f, key, 12, Theme.Text, Align.Middle, true);
                    d.Text(cx + 148f, cy, wide - 148f, row - 2f, does, 14, Ink);
                    cy += row;
                }
            }
            if (open && (close || i.Escape || i.Help || i.LeftDown && !ui.Over(x, y, w, h))) _help = false;
        }
    }
}
