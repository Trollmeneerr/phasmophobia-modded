using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>The parts of the panel on the right with pictures to choose from: which door, which window, and the ceiling lamps of a room.</summary>
    public sealed partial class EditorSession
    {
        private const float DoorSide = 72f, LampSide = 46f;
        /// <summary>The leaves chosen last, for the next door between two rooms and to the outside.</summary>
        private string _doorStyle, _frontStyle;
        private string _doorGroup = Doors.Groups[0];
        private bool _roomLamps, _lampPictures;

        /// <summary>The 3D world shows how dark it is in a match.</summary>
        public bool NightView { get; private set; }

        private bool LeadsOut(WallPart door) => Layout.Sides(Map, door) is var (low, high) && (low == null || high == null);

        /// <summary>Pictures side by side; the one under the mouse is named by the caller.</summary>
        /// <returns>What is clicked, or null.</returns>
        private string Pictures(DrawList d, Ui ui, EditorInput i, float x, ref float y, float w, float side, IReadOnlyList<(string id, string picture)> all, string now, out string over)
        {
            int perRow = Math.Max(1, (int)((w + 4f) / (side + 4f)));
            string clicked = over = null;
            for (int n = 0; n < all.Count; n++)
            {
                float bx = x + n % perRow * (side + 4f), by = y + n / perRow * (side + 4f);
                d.Fill(bx, by, side, side, CardBack);
                if (HasPicture == null || HasPicture(all[n].picture)) d.Picture(bx, by, side, all[n].picture);
                bool at = ui.Over(bx, by, side, side);
                if (at || all[n].id == now) d.Outline(bx, by, side, side, all[n].id == now ? 3f : 2f, all[n].id == now ? Accent : 0xFFFFFFFFu);
                if (!at) continue;
                over = all[n].id;
                if (i.LeftDown) clicked = all[n].id;
            }
            y += (all.Count + perRow - 1) / perRow * (side + 4f);
            return clicked;
        }

        // ── Doors ───────────────────────────────────────────────────────────────

        /// <param name="door">Null while a new one hangs on the mouse and isn't at a wall.</param>
        private void DoorChoice(DrawList d, Ui ui, EditorInput i, float x, ref float y, float w, WallPart door)
        {
            bool isNew = _newPart == WallKind.Door, front = door != null && LeadsOut(door);
            string now = Doors.Get(isNew && door == null ? _doorStyle : door?.Style)?.Id ?? "";
            const int perRow = 3;
            float bw = (w - (perRow - 1) * 4f) / perRow;
            for (int n = 0; n < Doors.Groups.Length; n++)
            {
                string group = Doors.Groups[n];
                if (ui.Button(x + n % perRow * (bw + 4f), y + n / perRow * 30f, bw, 26f, group.Split(' ')[0], _doorGroup == group, true, Align.Middle, 0, 13)) _doorGroup = group;
            }
            y += (Doors.Groups.Length + perRow - 1) / perRow * 30f;
            float ty = y;
            y += 22f;
            var all = Doors.Assets.Where(a => a.Group == _doorGroup && !(front && !isNew && a.Id == Doors.Double)).Select(a => (a.Id, a.Id)).Prepend(("", front ? Doors.Front.Id : Doors.Inside.Id)).ToList();
            string clicked = Pictures(d, ui, i, x, ref y, w, DoorSide, all, now, out string over);
            d.Text(x, ty, w, 20f, "Door: " + (Doors.Get(over ?? now)?.Name ?? "Usual, white"), 14, over != null ? Accent : Ink);
            y += 4f;
            if (Doors.WideOf(over ?? now) > 0f) d.Text(x, y, w, 18f, $"Needs {Doors.WallOf(over ?? now):0.0} m of wall. " + (Doors.IsGarage(over ?? now) ? "It opens upwards." : "Only between two rooms."), 12, Theme.Faint);
            if (Doors.WideOf(now) > 0f || all.Exists(a => Doors.WideOf(a.Item1) > 0f)) y += 20f; // also without the text, or what is below would jump with the mouse
            if (clicked != null && (isNew || _act == Act.None)) SetDoor(door, clicked == "" ? null : clicked, isNew);
            if (isNew || door == null) return;
            if (ui.Button(x, y, w, 30f, front ? "All front doors like this" : "All inside doors like this", false, true, Align.Middle, 0, 14) && _act == Act.None)
            {
                int changed = 0, small = 0;
                foreach (WallPart other in Map.WallParts.Where(p => p.Kind == WallKind.Door && LeadsOut(p) == front && (p.Style != door.Style || p.Tint != door.Tint)).ToList())
                    if (Swap(other, door.Style)) { other.Tint = door.Tint; changed++; } else small++;
                if (changed > 0) Done();
                Say(changed + small == 0 ? "They all have this one already" : $"{changed} door(s) changed" + (small > 0 ? $", {small} have too little wall beside them" : ""), small > 0);
            }
            y += 38f;
        }

        private void SetDoor(WallPart door, string style, bool isNew)
        {
            if (isNew) { DoorsLike(style); return; } // the one on the mouse takes it in the next picture
            bool front = LeadsOut(door);
            if (!Swap(door, style)) { Say($"There is too little wall here: this door needs {Doors.WallOf(style):0.0} m", true); return; }
            if (front) _frontStyle = style; else _doorStyle = style;
            Done();
        }

        /// <summary>For the next doors. A double one doesn't go to the outside, so there it stays as it was.</summary>
        private void DoorsLike(string style)
        {
            _doorStyle = style;
            if (style != Doors.Double) _frontStyle = style;
        }

        /// <summary>Another leaf. A wider one may have to go a little along the wall; when there is no place it stays as it was.</summary>
        private bool Swap(WallPart door, string style)
        {
            var (was, at, bad) = (door.Style, door.At, Layout.Problem(Map, door) != null);
            door.Style = style;
            if (Doors.WideOf(style) == 0f || bad || Layout.Problem(Map, door) == null) return true;
            if (Layout.Nearest(Map, door.Floor, WallKind.Door, door.X, door.Z, 0.3f, style) is { } to && to.AlongZ == door.AlongZ)
            {
                door.At = to.At;
                if (Layout.Problem(Map, door) == null) return true;
            }
            (door.Style, door.At) = (was, at);
            return false;
        }

        // ── Windows ─────────────────────────────────────────────────────────────

        private const float WindowStep = 0.05f;
        /// <summary>The size of the window on the mouse, and how it is turned. Null: as it was, or as in the game for a new one.</summary>
        private WallPart _windowLike;
        private string _windowGroup = Windows.Groups[0];
        private static readonly Dictionary<string, List<(string, string)>> WindowPictures = Windows.All.GroupBy(o => o.Group).ToDictionary(g => g.Key, g => g.Select(o => (o.Id, "window." + o.Id)).ToList());

        /// <param name="window">Null while a new one hangs on the mouse and isn't at a wall.</param>
        private void WindowChoice(DrawList d, Ui ui, EditorInput i, float x, ref float y, float w, WallPart window)
        {
            bool isNew = _newPart == WallKind.Window;
            string now = Windows.Get(isNew ? _windowStyle : window?.Style).Id;
            float bw = (w - 4f) / 2f;
            for (int n = 0; n < Windows.Groups.Length; n++)
                if (ui.Button(x + n % 2 * (bw + 4f), y + n / 2 * 30f, bw, 26f, Windows.Groups[n], _windowGroup == Windows.Groups[n], true, Align.Middle, 0, 13)) _windowGroup = Windows.Groups[n];
            y += (Windows.Groups.Length + 1) / 2 * 30f;
            float ty = y;
            y += 22f;
            string clicked = Pictures(d, ui, i, x, ref y, w, DoorSide, WindowPictures[_windowGroup], now, out string over);
            d.Text(x, ty, w, 20f, Ui.Cut(Windows.Get(over ?? now).Label, w, 14, false), 14, over != null ? Accent : Ink);
            y += 4f;
            if (clicked != null && isNew) (_windowStyle, _windowLike) = (clicked, _windowLike is { } like ? new WallPart { Kind = WallKind.Window, Style = clicked, Roll = like.Roll, Back = like.Back, Mirror = like.Mirror, Curtain = like.Curtain, CurtainOut = like.CurtainOut } : null); // the one on the mouse takes it in the next picture
            else if (clicked != null && clicked != now && _act == Act.None) SetWindow(window, clicked);
            if (isNew || window == null) return;
            if (ui.Button(x, y, w, 30f, "All windows like this", false, true, Align.Middle, 0, 14) && _act == Act.None) AllWindowsLike(window);
            y += 38f;
        }

        private void SetWindow(WallPart part, string style)
        {
            if (!Take(part, style, default, out string problem)) { Say($"A window this big {problem}", true); return; }
            _windowStyle = style;
            Done();
        }

        private void SizeWindow(WallPart part, WindowSize size)
        {
            if (!Take(part, part.Style, size, out string problem)) { Say($"A window this big {problem}", true); return; }
            Done();
        }

        private void AllWindowsLike(WallPart window)
        {
            int changed = 0, small = 0;
            foreach (WallPart other in Map.WallParts.Where(p => p.Kind == WallKind.Window && p.Id != window.Id).ToList())
            {
                if (Windows.Get(other.Style) == Windows.Get(window.Style) && Windows.SizeOf(other) == Windows.SizeOf(window) && (other.Roll, other.Back, other.Mirror, other.Curtain, other.CurtainOut) == (window.Roll, window.Back, window.Mirror, window.Curtain, window.CurtainOut)) continue;
                if (Take(other, window.Style, Windows.SizeOf(window), out _, window)) changed++; else small++;
            }
            if (changed > 0) Done();
            Say(changed + small == 0 ? "They are all like this already" : $"{changed} window(s) changed" + (small > 0 ? $"; {small} stay, their wall is too short" : ""), small > 0);
        }

        /// <param name="size">Nothing: as in the game.</param>
        /// <returns>False when it doesn't fit; then nothing has changed.</returns>
        /// <param name="like">Turned and mirrored as this one; null: as it is.</param>
        private bool Take(WallPart part, string style, WindowSize size, out string problem, WallPart like = null) => Fits(part, out problem, p =>
        {
            p.Style = style;
            if (like != null) (p.Roll, p.Back, p.Mirror, p.Curtain, p.CurtainOut) = (like.Roll, like.Back, like.Mirror, like.Curtain, like.CurtainOut);
            Windows.Resize(p, size == default ? Windows.Usual(p) : size);
        });

        /// <summary>Changes a window, unless it doesn't fit in its wall then.</summary>
        private bool Fits(WallPart part, out string problem, Action<WallPart> change)
        {
            WallPart was = part.Clone();
            change(part);
            problem = Layout.Problem(Map, part);
            if (problem == null) return true;
            (part.Style, part.Width, part.Height, part.Sill, part.Roll, part.Back, part.Mirror, part.Curtain, part.CurtainOut) = (was.Style, was.Width, was.Height, was.Sill, was.Roll, was.Back, was.Mirror, was.Curtain, was.CurtainOut);
            return false;
        }

        private void RotateWindow(WallPart part)
        {
            if (!Fits(part, out string problem, Windows.Rotate)) { Say($"Turned this way it {problem}", true); return; }
            Done();
        }

        /// <summary>Inside out. Between two rooms that is what Flip does.</summary>
        private void TurnWindowAround(WallPart part)
        {
            if (Layout.Sides(Map, part) is { low: not null, high: not null }) part.Flip = !part.Flip; else Windows.TurnAround(part);
            Done();
        }

        // ── Curtains ────────────────────────────────────────────────────────────

        private static readonly (string id, string picture)[] CurtainPictures = Curtains.All.Select(c => (c.Asset.Id, c.Asset.Id)).ToArray();

        /// <param name="window">Null while a new one hangs on the mouse and isn't at a wall.</param>
        private void CurtainChoice(DrawList d, Ui ui, EditorInput i, float x, ref float y, float w, WallPart window)
        {
            bool isNew = _newPart == WallKind.Window;
            string now = Curtains.Get(isNew ? _windowLike?.Curtain : window?.Curtain)?.Asset.Id;
            if (ui.Button(x, y, w, 28f, "No curtain", now == null, true, Align.Middle, 0, 13) && now != null) Put(null);
            y += 32f;
            float ty = y;
            y += 22f;
            string clicked = Pictures(d, ui, i, x, ref y, w, DoorSide, CurtainPictures, now, out string over);
            d.Text(x, ty, w, 20f, (over ?? now) is { } name ? Curtains.Get(name).Asset.Name : "None", 14, over != null ? Accent : Ink);
            y += 4f;
            if (now != null && (isNew ? _windowLike : window) is { } hung)
            {
                // Radiators and deep sills need place, and some look better close to the glass.
                d.Text(x, y, 112f, 28f, "From the window", 13, Ink);
                d.Box(x + 114f, y, 122f, 28f, Panel, Theme.Line);
                d.Text(x + 123f, y, 104f, 28f, hung.CurtainOut == 0f ? "as usual" : $"{hung.CurtainOut * 100f:+0;-0} cm", 14, Theme.Text);
                if (ui.Button(x + 240f, y, 32f, 28f, "-", false, hung.CurtainOut > MapFile.LeastCurtainOut + 0.001f, Align.Middle, 0, 16, tip: "Closer to the window")) Shift(-CurtainStep);
                if (ui.Button(x + 276f, y, 32f, 28f, "+", false, hung.CurtainOut < MapFile.MostCurtainOut - 0.001f, Align.Middle, 0, 16, tip: "Further into the room")) Shift(CurtainStep);
                y += 32f;
            }
            if (clicked != null && clicked != now) Put(clicked);

            void Put(string id)
            {
                StopTyping();
                if (isNew) (_windowLike ??= new WallPart { Kind = WallKind.Window, Style = _windowStyle }).Curtain = id; // the one on the mouse takes it in the next picture
                else if (_act == Act.None && window != null) { window.Curtain = id; if (id == null) window.CurtainOut = 0f; Done(); }
            }

            void Shift(float by)
            {
                StopTyping();
                WallPart part = isNew ? _windowLike : window;
                if (!isNew && _act != Act.None) return;
                part.CurtainOut = MathF.Round(Math.Clamp(part.CurtainOut + by, MapFile.LeastCurtainOut, MapFile.MostCurtainOut) * 100f) / 100f;
                if (!isNew) Done();
            }
        }
        private const float CurtainStep = 0.02f;

        // ── Lamps ───────────────────────────────────────────────────────────────

        /// <summary>The colours for a lamp. Clicking the chosen one again takes the choice away.</summary>
        private void Tints(DrawList d, Ui ui, EditorInput i, float x, ref float y, string usual, string now, Action<string> set)
        {
            const float side = 27f;
            string name = RoomLight.Tint(now)?.Name ?? usual;
            float ty = y;
            y += 22f;
            var all = RoomLight.Tints.Select(t => (t.Id, t.Name, color: Rgba((int)(t.R * 255f) << 16 | (int)(t.G * 255f) << 8 | (int)(t.B * 255f)))).ToList();
            for (int n = 0; n < all.Count; n++)
            {
                float bx = x + n * (side + 5f);
                d.Fill(bx, y, side, side, all[n].color);
                bool at = ui.Over(bx, y, side, side), on = now == all[n].Id || now == null && usual == all[n].Name;
                if (at || on) d.Outline(bx, y, side, side, on ? 3f : 2f, on ? Accent : 0xFFFFFFFFu);
                if (!at) continue;
                name = all[n].Name;
                if (i.LeftDown && _act == Act.None) { set(all[n].Id == now || usual == all[n].Name ? null : all[n].Id); Done(); }
            }
            d.Text(x, ty, 300f, 20f, "Colour: " + name, 14, Ink);
            y += side + 7f;
        }

        private static float Brighter(float now, float change) => Math.Clamp(MathF.Round((new Glow(now, null).Times + change * 0.1f) * 10f) / 10f, Glow.Least, Glow.Most) is var next && next == 1f ? 0f : next;

        private void LampsOfRoom(DrawList d, Ui ui, EditorInput i, float x, ref float y, float w, RoomData room, Func<string, string, string, float> number)
        {
            // Also when it isn't automatic any more: that way it can always be put back.
            if (Expert || room.OwnLight)
            {
                if (ui.Button(x, y, w, 32f, room.OwnLight ? "Lamps and switch: only my own" : "Lamps and switch: automatic", room.OwnLight, true, Align.Middle, 0, 15) && _act == Act.None) { room.OwnLight = !room.OwnLight; Done(); }
                y += 38f;
            }
            if (!room.OwnLight)
            {
                int count = Layout.LampSpots(room).Count;
                float more = number("Lamps", room.Lamps == null ? $"{count} (auto)" : count.ToString(), null), bright = number("Brightness", $"{room.Glow.Times * 100f:0} %", null);
                if (more != 0f && Math.Clamp(count + (int)more, 0, MapFile.MaxLamps) is var next && next != count) { room.Lamps = next; Done(); }
                if (bright != 0f) { room.LampBright = Brighter(room.LampBright, bright); Done(); }
                Tints(d, ui, i, x, ref y, RoomLight.Tints[0].Name, room.LampColour, id => room.LampColour = id);
                if (ui.Button(x, y, w, 30f, "Add a light switch", false, true, Align.Middle, 0, 14) && _act == Act.None) HangPart(WallKind.Switch);
                y += 34f;
                d.Text(x, y, w - 80f, 30f, Ui.Cut("Lamp: " + (Catalog.Get(room.LampStyle)?.Name ?? "Usual"), w - 80f, 14, false), 14, Ink);
                if (ui.Button(x + w - 74f, y, 74f, 30f, _lampPictures ? "Fold" : "Change", _lampPictures, true, Align.Middle, 0, 14)) _lampPictures = !_lampPictures;
                float ty = y;
                y += 35f;
                if (_lampPictures)
                {
                    if (ui.Button(x, y, w, 26f, "Usual lamp", room.LampStyle == null, true, Align.Middle, 0, 14) && _act == Act.None && room.LampStyle != null) { room.LampStyle = null; Done(); }
                    y += 30f;
                    string clicked = Pictures(d, ui, i, x, ref y, w, LampSide, RoomLamps, room.LampStyle, out string over);
                    if (over != null) { d.Fill(x, ty, w - 80f, 30f, Panel); d.Text(x, ty, w - 80f, 30f, Ui.Cut(Catalog.Get(over).Name, w - 80f, 14, false), 14, Accent); }
                    if (clicked != null && _act == Act.None) { room.LampStyle = clicked; Done(); }
                    y += 4f;
                    if (_ownLamp != 0) { d.Text(x, y, w, 22f, "Drag it or press G to move this one.", 14, Dim); y += 24f; }
                    return; // the pictures need the room of the buttons
                }
                if (Expert)
                {
                    if (ui.Button(x, y, w, 30f, "Place them one by one", false, count > 0, Align.Middle, 0, 14) && _act == Act.None) LampsToFurniture(room);
                    y += 34f;
                }
                if (ui.Button(x, y, w, 30f, "All rooms like this one", false, true, Align.Middle, 0, 14) && _act == Act.None)
                {
                    foreach (RoomData other in Map.Rooms) (other.LampStyle, other.LampBright, other.LampColour) = (room.LampStyle, room.LampBright, room.LampColour);
                    Done();
                    Say("All rooms have these lamps, brightness and colour now");
                }
                y += 34f;
            }
            NightButton(ui, x, ref y, w);
        }

        private static readonly (string, string)[] RoomLamps = Wiring.CeilingLamps.Select(a => (a.Id, a.Id)).ToArray();

        private void NightButton(Ui ui, float x, ref float y, float w)
        {
            if (ui.Button(x, y, w, 30f, NightView ? "Light: as in a match" : "Light: bright, to build", NightView, true, Align.Middle, 0, 14)) NightView = !NightView;
            y += 38f;
        }

        /// <summary>For ceiling lamps that are furniture: another one in the same place.</summary>
        private void ChangeLamp(DrawList d, Ui ui, EditorInput i, float x, ref float y, float w, ItemData item)
        {
            if (ui.Button(x, y, w, 30f, _lampPictures ? "Keep this lamp" : "Choose another lamp", _lampPictures, true, Align.Middle, 0, 14)) _lampPictures = !_lampPictures;
            y += 34f;
            if (!_lampPictures) return;
            string clicked = Pictures(d, ui, i, x, ref y, w, LampSide, RoomLamps, item.Asset, out string over);
            d.Text(x, y, w, 22f, Ui.Cut(Catalog.Get(over ?? item.Asset)?.Name ?? "", w, 14, false), 14, over != null ? Accent : Dim);
            y += 24f;
            if (clicked == null || _act != Act.None || clicked == item.Asset) return;
            foreach (ItemData lamp in Chosen().Where(o => Wiring.IsCeilingLamp(o.Asset)))
            {
                lamp.Asset = clicked;
                lamp.Y = Math.Clamp(Layout.Height - Layout.SizeOf(lamp).height, 0f, Layout.Height);
            }
            Done();
        }

        /// <summary>The room's own lamps become furniture, that can be moved, turned, copied and removed one by one. The switch stays.</summary>
        /// <param name="which">The one to select, from 1; otherwise the last.</param>
        private bool LampsToFurniture(RoomData room, int which = 0)
        {
            Asset lamp = Catalog.Get(room.LampStyle) ?? Catalog.Get("ceiling-light") ?? Wiring.CeilingLamps.First();
            var spots = Layout.LampSpots(Map, room);
            if (Map.Items.Count + spots.Count > MapFile.MaxItems) { Say("This map is full", true); return false; }
            foreach (Layout.LampSpot spot in spots)
                Map.Items.Add(new ItemData { Id = Map.TakeId(), Floor = room.Floor, Asset = lamp.Id, X = spot.X, Z = spot.Z, Y = Math.Clamp(Layout.Height - lamp.Height, 0f, Layout.Height), Bright = room.LampBright, Colour = room.LampColour });
            room.Lamps = 0;
            Done();
            _selected = Map.Items[Map.Items.Count - 1 - (which > 0 && which <= spots.Count ? spots.Count - which : 0)].Id;
            OpenRowOf(_selected);
            Say("The lamps of this room can be moved one by one now: G moves, Ctrl+D copies");
            return true;
        }
    }
}
