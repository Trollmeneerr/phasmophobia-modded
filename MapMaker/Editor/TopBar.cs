using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>The bar with all tools, the line with hints, and the dialogs.</summary>
    public sealed partial class EditorSession
    {
        private bool _help;

        /// <summary>The map and its files on the left, Play in the middle, the cameras on the right; under it the tools, over the 3D picture.</summary>
        private void TopBar(DrawList d, Ui ui, float width)
        {
            const float y = 9f, h = 34f;
            d.Fill(0f, 0f, width, Top, Theme.Surface);
            d.Fill(0f, Top - 1f, width, 1f, Theme.Line);
            // On a narrow screen everything moves closer together.
            bool narrow = width < 1800f;
            float name = narrow ? 130f : 220f, x = 14f + name + 10f;
            TextField(d, ui, "map", 14f, y, name, h, Map.Name);
            bool Next(string text, float w, string icon, bool on = false, bool enabled = true) { if (narrow) w -= 12f; bool hit = ui.Button(x, y, w, h, text, on, enabled, Align.Middle, 0, narrow ? 13 : 14, icon); x += w + (narrow ? 3f : 6f); return hit; }
            if (Next("Maps", 80f, "maps")) { StopTyping(); Cancel(); ShowMaps(); }
            if (Next(Unsaved ? "Save *" : "Save", 84f, "save")) { StopTyping(); Cancel(); Save(); }
            if (Next("Undo", 80f, "undo", false, _undo.Count > 0)) { Cancel(); Step(_undo, _redo); }
            if (Next("Redo", 80f, "redo", false, _redo.Count > 0)) { Cancel(); Step(_redo, _undo); }

            bool ready = true;
            foreach (Finding f in _findings) ready &= !f.Fault;
            if (ui.Button(MathF.Max(x + 6f, width / 2f - 62f), y, 124f, h, "TEST", false, true, Align.Middle, ready ? Theme.Blue : 0, 15, "play")) PlayNow();

            PublishButton(ui, MathF.Max(x + 6f, width / 2f - 62f) + 130f, y, 128f, h);

            // Between "Publish" and the cameras; on a narrow screen there is only room for its icon.
            float px = MathF.Max(x + 6f, width / 2f - 62f) + 130f + 128f + (narrow ? 3f : 6f);
            bool named = px + 106f <= width - (narrow ? 340f : 394f) - 6f;
            if (ui.Button(px, y, named ? 106f : h, h, named ? "Pictures" : "", _dialog == Dialog.Pictures, true, Align.Middle, 0, narrow ? 13 : 14, "eye", "Your own pictures of this map")) OpenPictures();

            x = width - (narrow ? 340f : 394f);
            // One button for the two cameras that are built with: it says which one it is.
            bool free = Eye.Kind == CameraKind.Free;
            float cw = narrow ? 66f : 90f;
            if (ui.Button(x, y, cw, h, free ? "Free" : "Build", false, true, Align.Middle, 0, narrow ? 13 : 14, free ? "free" : "house", free ? "The free camera: click to build again (1)" : "The build camera: click to fly (2)")) Look(free ? CameraKind.Build : CameraKind.Free);
            x += cw + (narrow ? 3f : 6f);
            if (Next("Walk", narrow ? 78f : 84f, "walk")) { Look(CameraKind.Walk); return; }
            if (ui.Button(x, y, h, h, "", _searching, true, Align.Middle, 0, 14, "search", "Search everything (Ctrl+F)")) OpenSearch();
            x += h + (narrow ? 3f : 6f);
            if (ui.Button(x, y, h, h, "", false, true, Align.Middle, 0, 14, "help", "All keys (F1)")) { StopTyping(); Cancel(); _help = true; }
            x += h + (narrow ? 3f : 6f);
            if (ui.Button(x, y, h, h, "", _dialog == Dialog.Settings, true, Align.Middle, 0, 14, "system", "Settings")) OpenSettings();
            if (ui.Button(width - 88f, y, 76f, h, "Close", false, true, Align.Middle, 0, 14, "close")) CloseEditor();
            Tools(d, ui);
        }

        private void PlayNow()
        {
            StopTyping();
            Cancel();
            if (_findings.Find(f => f.Fault) is { } fault) Say($"Not yet: {fault.Text}. \"Finish for me\" can add what is missing.", true);
            else if (Save()) WantsPlay = true;
        }

        private void CloseEditor()
        {
            StopTyping();
            Cancel();
            if (Unsaved && Map.Rooms.Count > 0) _dialog = Dialog.Leave; else WantsClose = true;
        }

        /// <summary>The tools and "View". What can be hung in a wall and what the game uses are in two menus, or in the old bar each a button of its own.</summary>
        private void Tools(DrawList d, Ui ui)
        {
            float x = ViewX + 8f, right = ViewX + ViewWide - 8f, y = Top + 6f, h = Bar - 12f;
            d.Fill(ViewX, Top, ViewWide, Bar, Theme.Surface);
            d.Fill(ViewX, Top + Bar - 1f, ViewWide, 1f, Theme.Line);
            bool many = Prefs.ManyButtons;
            _toolsWide = many == _toolsMany && _toolsWide > 0f ? _toolsWide : WideOfTools(many);
            _toolsMany = many;
            // Icons and names when there is room for all; on a small screen only the menus keep theirs.
            bool full = x + _toolsWide <= right;
            float gap = full && !many ? 6f : 3f;
            bool Next(string text, string icon, string tip, bool on)
            {
                float bw = full ? WideTool(text, many) : 29f;
                bool hit = ui.Button(x, y, bw, h, full ? text : "", on, true, Align.Middle, 0, 13, icon, tip);
                x += bw + gap;
                return hit;
            }
            void Menu(Pop menu, string text, string icon, string tip, bool on)
            {
                float bw = WideTool(text) + 20f, at = x;
                if (MenuButton(d, ui, x, y, bw, h, text, icon, tip, on || _pop == menu)) OpenPop(menu, at);
                x += bw + gap;
            }
            if (Next("Select", "select", "Choose, move and turn things", _tool == Tool.Select && OnMouse == null)) SetTool(Tool.Select);
            if (Next("Room", "room", "Draw a room on the ground", _tool == Tool.Room)) SetTool(Tool.Room);
            WallKind? hung = _tool == Tool.Wall ? _newPart : null;
            Placeable? held = OnMouse;
            if (many)
            {
                foreach (var (kind, name, icon, does) in Openings) if (Next(name, icon, does, hung == kind)) { StopTyping(); HangPart(kind); }
                foreach (var (what, name, icon, does) in Places) if (Next(name, icon, does, held == what)) Take(what);
            }
            else
            {
                Menu(Pop.Openings, PassagesName, "door", "Door, passage, window or no wall", hung is WallKind.Door or WallKind.Passage or WallKind.Window or WallKind.Open);
                Menu(Pop.Place, LogicName, "system", "Closet, breaker, switch, hiding spot or barrier", held is not (null or Placeable.Stairs));
            }
            if (Next("Stairs", "stairs", StairsDo, held == Placeable.Stairs)) Take(Placeable.Stairs);
            if (Next("Paint", "paint", "Other walls, floors and ceilings", _tool == Tool.Paint)) SetPaint(_paint);
            if (Next("Pick", "copy", "Click a thing, wall or floor to use the same once more (I)", _tool == Tool.Pick)) SetTool(_tool == Tool.Pick ? Tool.Select : Tool.Pick);

            float vw = full ? WideTool("View") + 20f : 48f;
            if (MenuButton(d, ui, right - vw, y, vw, h, full ? "View" : "", "eye", "Walls, truck map, ghost, names and more", _pop == Pop.View)) OpenPop(Pop.View, right - ViewMenuW);
        }

        private const string PassagesName = "Passages", LogicName = "Game logic";
        private float _toolsWide;
        private bool _toolsMany;

        /// <param name="close">Closer together, for the bar with many buttons.</param>
        private static float WideTool(string text, bool close = false) => Ui.Wide(text, 13, false) + (close ? 34f : 36f);

        /// <summary>How wide the whole bar is with all its names.</summary>
        private static float WideOfTools(bool many)
        {
            float wide = WideTool("View") + 20f, gap = many ? 3f : 6f;
            foreach (string name in new[] { "Select", "Room", "Stairs", "Paint", "Pick" }) wide += WideTool(name, many) + gap;
            if (!many) return wide + WideTool(PassagesName) + WideTool(LogicName) + 52f;
            foreach (var (_, name, _, _) in Openings) wide += WideTool(name, true) + gap;
            foreach (var (_, name, _, _) in Places) wide += WideTool(name, true) + gap;
            return wide;
        }

        /// <summary>A button that opens a menu: its icon, its name if it has one, and an arrow, all of it one button.</summary>
        private static bool MenuButton(DrawList d, Ui ui, float x, float y, float w, float h, string text, string icon, string tip, bool on)
        {
            bool hit = ui.Button(x, y, w, h, "", on, true, Align.Middle, 0, 13, null, tip);
            uint ink = on ? Theme.OnBlue : Theme.Body;
            d.Icon(x + 9f, y + 7f, 16f, icon, ink);
            if (text != "") d.Text(x + 31f, y, w - 49f, h, text, 13, ink);
            d.Icon(x + w - 18f, y + 9f, 12f, "down", ink);
            return hit;
        }

        /// <summary>The head of a panel, like a tab.</summary>
        private static void Head(DrawList d, float x, float y, float w, string icon, string text)
        {
            float wide = Ui.Wide(text, 13, true) + 44f;
            d.Fill(x, y, w, Tab, Theme.Page);
            d.Fill(x, y, wide, Tab, Theme.Surface);
            d.Fill(x, y, wide, 2f, Theme.Blue);
            d.Icon(x + 11f, y + 8f, 16f, icon, Theme.BlueText);
            d.Text(x + 33f, y, wide - 33f, Tab, text, 13, Theme.Text, Align.Left, true);
        }

        /// <summary>What the button under the mouse does.</summary>
        private void Tip(DrawList d, Ui ui, EditorInput i, float width)
        {
            _tipFor = ui.Tip == null || ui.Tip != _tipOf ? 0f : _tipFor + i.Time;
            _tipOf = ui.Tip;
            if (ui.Tip == null || _tipFor < 0.45f) return;
            float w = Ui.Wide(ui.Tip, 13, false) + 20f, x = Math.Clamp(ui.TipX - w / 2f, 6f, width - w - 6f);
            d.Box(x, ui.TipY + 7f, w, 27f, Theme.Raised, Theme.Edge);
            d.Text(x, ui.TipY + 7f, w, 27f, ui.Tip, 13, Theme.Text, Align.Middle);
        }
        private string _tipOf;
        private float _tipFor;

        private void SetTool(Tool tool) { StopTyping(); Cancel(); _drawFor = 0; (_tool, _selected) = (tool, tool == Tool.Select ? _selected : 0); }

        private void SetPaint(LookData look)
        {
            SetTool(Tool.Paint);
            (_paint, _lookPicked) = (look, false);
            (_group, _search, _folded, _cardScroll) = (PaintGroup, "", false, default);
        }

        private float _blink, _clickedAt;
        private int _shownFrom; // the first letter that fits in the field

        private void TextField(DrawList d, Ui ui, string id, float x, float y, float w, float h, string value, string empty = "")
        {
            const int size = 14;
            const float space = 9f;
            bool on = _typing == id, over = ui.Over(x, y, w, h);
            d.Box(x, y, w, h, Field, on ? Theme.Blue : over ? Theme.DeepEdge : Theme.Edge);
            if (!on)
            {
                d.Text(x + space, y, w - 2f * space, h, Ui.Cut(value == "" ? empty : value, w - 2f * space, size, false), size, value == "" ? Theme.Faint : Ink);
                if (!ui.LeftDownOver(x, y, w, h)) return;
                StopTyping();
                if (id != HexField) Cancel(); // a new door stays on the mouse while its colour is typed
                (_typing, _text, _blink, _clickedAt, _shownFrom) = (id, value, 0f, _time, 0);
                return;
            }
            float room = w - 2f * space;
            string text = _text;
            float Wide(int from, int to) => Ui.Exactly(text[from..to], size, false);
            _shownFrom = Math.Min(_shownFrom, _edit.Caret);
            while (_shownFrom < _edit.Caret && Wide(_shownFrom, _edit.Caret) > room) _shownFrom++;
            while (_shownFrom > 0 && Wide(_shownFrom - 1, text.Length) <= room) _shownFrom--;
            int first = _shownFrom, end = text.Length;
            while (end > first && Wide(first, end) > room) end--;

            // The mouse: a click puts the cursor there, a second one takes the word, and pulling selects.
            int Under()
            {
                int at = first;
                while (at < end && x + space + (Wide(first, at) + Wide(first, at + 1)) / 2f < ui.Input.X) at++;
                return at;
            }
            if (ui.LeftDownOver(x, y, w, h))
            {
                _edit.Place(Under(), ui.Input.Shift);
                if (_time - _clickedAt < 0.35f) _edit.SelectWord(); else ui.Hold("text");
                (_blink, _clickedAt) = (0f, _time);
            }
            else if (ui.Holds("text")) { _edit.Place(Under(), true); _blink = 0f; }

            int a = Math.Clamp(_edit.From, first, end), b = Math.Clamp(_edit.To, first, end);
            if (b > a) d.Fill(x + space + Wide(first, a), y + 5f, Wide(a, b), h - 10f, Theme.Select, 2);
            d.Text(x + space, y, room, h, text[first..end], size, Theme.Text);
            if (_blink % 1f < 0.55f) d.Fill(x + space + Wide(first, Math.Clamp(_edit.Caret, first, end)) - 0.5f, y + 6f, 1.5f, h - 12f, Theme.Ice);
        }

        private void HintBar(DrawList d, EditorInput i)
        {
            float y = High - BrowserHeight - Hint, w = ViewWide;
            d.Fill(ViewX, y, w, Hint, Theme.Surface);
            d.Fill(ViewX, y, w, 1f, Theme.Line);
            string hint = _act switch
            {
                _ when Eye.Flying => "WASD: fly   Q/E: down and up   Shift: faster",
                Act.Move when _newPart != null => _newPart == WallKind.Door ? "Click a wall   R: opens the other way   Esc: stop" : _wallBack != 0 ? "Click: the wall comes back   Esc: stop" : _newPart is WallKind.Open or WallKind.Passage ? "Click a wall between two rooms   Ctrl + click: several   Esc: stop" : _newPart == WallKind.Window ? "Click a wall   R: a quarter turn   Esc: stop" : _newPart == WallKind.Switch ? "Click a wall   Wheel: height   Esc: stop" : "Click a wall   Esc: stop",
                Act.Move when _byDrag && SelectedRoom != null => "Let go to put it down   Shift: in steps   Alt: exactly",
                Act.Move when _byDrag => "Let go to put it down   Shift: in steps   Wheel: height",
                Act.Move when _newRoom != null || SelectedRoom != null => "Click: put it down   Shift: in steps   R: turn",
                Act.Move when SelectedPart?.Kind == WallKind.Window => "Click: put it down   R: a quarter turn   Esc: cancel",
                Act.Move when SelectedPart?.Kind == WallKind.Switch => "Click: put it down   Wheel: height   Esc: cancel",
                Act.Move when _newItem == null && SelectedPart != null => "Click: put it down   Esc: cancel",
                Act.Move => _mode switch
                {
                    PlaceMode.Snap => "Click: put it down   Wheel or R: turn in steps",
                    PlaceMode.Precise => "Click: put it down   Wheel or R: turn by one degree",
                    _ => "Click: put it down   R: turn   X, Y or Z: one direction"
                },
                Act.Spot when !_byDrag => "Click the floor or furniture   R: turn   Esc: cancel",
                Act.Turn => _byDrag ? "Let go when it's right   Shift: in steps   Esc: cancel" : "Click: ready   Or type degrees, then Enter   Esc: cancel",
                Act.Frame => "Let go: everything in the frame is chosen   Esc: cancel",
                Act.Spot => "Let go on the floor or on furniture   Esc: cancel",
                Act.Stretch => "Let go when it's the right size   Shift: in steps   Esc: cancel",
                Act.Widen => "Let go when it's wide enough   Shift: in steps   Esc: cancel",
                Act.Mix => _typing == HexField ? "Enter: ready   Esc: the colour it was" : "Let go when the colour is right   Esc: the colour it was",
                Act.NewRoom or Act.Resize => "Let go when it's the right size   Shift: in steps   Alt: exactly",
                _ => _tool switch
                {
                    Tool.Room when _drawFor != 0 => "Drag the new part over the ground, against the room: there will be no wall between them   Esc: stop",
                    Tool.Join => "Click the rooms that belong to this one: the wall between them goes. Again: they are two rooms   Esc: ready",
                    Tool.Room => "Drag over the ground, from corner to corner. Rooms that touch share a wall   Esc: stop",
                    Tool.Link => SelectedItem != null ? "Click the light switches for this lamp, here or in the list on the left. Again: not that one   Esc: ready" : "Click the lamps for this switch, here or in the list on the left. Again: not that one   Esc: ready",
                    Tool.Pick => "Click a thing to place the same once more, or a wall or floor to paint with it   Esc: stop",
                    Tool.Paint => _oneWall ? "Click a wall to paint only that one   Shift + click: the whole room   Esc: stop" : "Click a room to paint it   Shift + click: only that wall   Esc: stop",
                    _ when _spotUnder => "Drag: scale it   Shift: in steps   Alt: exactly",
                    _ when _ringUnder => "Drag the ring: turn   Shift: in steps   Alt: exactly",
                    _ when _tag >= 0 => "Drag or G: move   R: turn   T: a place by itself again",
                    _ when _piece != null => "Drag or G: move   R: turn   T: remove",
                    _ when _selected != 0 && _selected == HideId => "Drag its blocks: scale   Drag its inside or name: move   Drag things in or out",
                    // Nothing chosen: how to look around, and how to find anything.
                    _ => _selected == 0 ? Eye.Kind == CameraKind.Build ? "Click something to change it   Right drag: turn the view   Ctrl + F: find anything" : "Click something to change it   Hold right: look and fly   Ctrl + F: find anything" : SelectedRoom != null ? "G: move   R: turn   T: remove" : "Drag or G: move   R: turn   T: remove"
                }
            };
            uint color = Dim;
            hint = AxisHint() ?? GroundHint() ?? hint;
            if (Wrong) (hint, color) = (_why + ".   " + (_byDrag ? "" : "Esc: cancel"), Bad);
            else if (_doubt != null && (_newItem != null || SelectedItem != null)) (hint, color) = ($"This {_doubt}: you can put it here, but it looks strange", Doubt);
            if (_messageTime > 0f) { _messageTime -= MathF.Max(i.Time, 0.001f); (hint, color) = (_message, _messageBad ? Bad : Good); }
            d.Text(ViewX + 14f, y, w - 28f, Hint, Ui.Cut(hint, w - 28f, 13, false), 13, color);
        }

        // ── Dialogs ─────────────────────────────────────────────────────────────

        private void LeaveDialog(DrawList d, Ui ui, float width)
        {
            d.Fill(0f, 0f, width, High, 0x000000A0);
            float w = 560f, x = (width - w) / 2f, y = MathF.Round(High / 2f - 120f);
            d.Box(x, y, w, 180f, Theme.Surface, Theme.Edge, 12);
            d.Text(x, y + 24f, w, 40f, $"Save \"{Map.Name}\" first?", 22, Ink, Align.Middle, true);
            if (ui.Button(x + 28f, y + 100f, 160f, 48f, "Save", false, true, Align.Middle, Theme.Blue, 16)) { _dialog = Dialog.None; WantsClose = Save(); }
            if (ui.Button(x + 200f, y + 100f, 160f, 48f, "Don't save", false, true, Align.Middle, 0, 16)) { _dialog = Dialog.None; _savedText = _lastText; ForgetKept(); WantsClose = true; }
            if (ui.Button(x + 372f, y + 100f, 160f, 48f, "Stay", false, true, Align.Middle, 0, 16)) _dialog = Dialog.None;
        }

        /// <summary>The editor is opened from the menu: it starts with the list of maps.</summary>
        public void Opened()
        {
            Cancel();
            StopTyping();
            if (Walking) Look(Eye.Before);
            (WantsPlay, WantsClose, _menu) = (false, false, false);
            (_pop, _searching) = (Pop.None, false);
            ShowNext(true); // closed only until the editor is opened again
            ShowMaps();
            CheckOnline();
        }
    }
}
