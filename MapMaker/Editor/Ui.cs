using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>Where a list is, and where it is going to. In units on the screen.</summary>
    internal struct Scrolling { public float At, To; }

    /// <summary>What the mouse holds from the click until the button is let go: a scrollbar or an edge.</summary>
    internal sealed class Held { public object What; public float From; }

    /// <summary>Buttons, lists and how wide text is. A click counts when the mouse goes down on them.</summary>
    internal sealed class Ui
    {
        private readonly DrawList _d;
        private readonly EditorInput _i;
        private readonly Held _held;
        /// <summary>True for everything behind a dialog.</summary>
        public bool Blocked;
        /// <summary>Below this is another panel, that is drawn later and gets the clicks.</summary>
        public float Bottom = float.MaxValue;
        /// <summary>The same for what is above it, of an area that scrolls.</summary>
        public float Above = float.MinValue;

        public Ui(DrawList d, EditorInput i, Held held)
        {
            (_d, _i, _held) = (d, i, held);
            if (!i.Left) held.What = null;
        }

        /// <summary>What the button under the mouse does, and the middle of its underside.</summary>
        public string Tip;
        public float TipX, TipY;
        public EditorInput Input => _i;

        public void Hold(object what) => _held.What = what;
        public bool Holds(object what) => what.Equals(_held.What);

        public bool Over(float x, float y, float w, float h) => !Blocked && _held.What == null && _i.Y < Bottom && _i.Y >= Above && _i.X >= x && _i.X < x + w && _i.Y >= y && _i.Y < y + h;

        public bool LeftDownOver(float x, float y, float w, float h) => Over(x, y, w, h) && _i.LeftDown;

        public bool Button(float x, float y, float w, float h, string text, bool on = false, bool enabled = true, Align align = Align.Middle, uint color = 0, int size = 14, string icon = null, string tip = null)
        {
            bool over = enabled && Over(x, y, w, h);
            bool bad = color == Theme.Bad;
            uint back = bad ? over ? Theme.BadOver : Theme.BadDeep : color != 0 ? over ? Theme.BlueOver : color : on ? over ? Theme.BlueOver : Theme.Blue : over ? Theme.DeepOver : Theme.Raised;
            uint edge = bad ? Theme.BadEdge : color != 0 || on ? back : over ? Theme.DeepEdge : Theme.Edge;
            uint ink = !enabled ? Theme.Faint : bad ? Theme.BadText : on || color != 0 ? Theme.OnBlue : over ? Theme.Text : Theme.Body;
            _d.Box(x, y, w, h, back, edge);
            float left = align == Align.Left ? 10f : 0f, wide = w - (align == Align.Left ? 14f : 0f), side = MathF.Min(18f, h - 8f);
            if (icon != null && string.IsNullOrEmpty(text)) _d.Icon(x + (w - side) / 2f, y + (h - side) / 2f, side, icon, ink);
            else if (icon != null)
            {
                // Icon and text together in the middle.
                float room = side + 6f, all = room + Wide(text, size, false), at = align == Align.Left ? left : MathF.Max(5f, (w - all) / 2f);
                _d.Icon(x + at, y + (h - side) / 2f, side, icon, ink);
                (left, wide, align) = (at + room, w - at - room, Align.Left);
            }
            if (!string.IsNullOrEmpty(text)) _d.Text(x + left, y, wide, h, text, size, ink, align);
            if (tip != null && Over(x, y, w, h)) (Tip, TipX, TipY) = (tip, x + w / 2f, y + h);
            return over && _i.LeftDown;
        }

        /// <summary>A list that scrolls with the wheel. Only whole rows are shown, so nothing has to be cut off.</summary>
        public void List(float x, float y, float w, float h, float row, int count, ref float scroll, Action<int, float> draw)
        {
            int fit = Math.Max(1, (int)(h / row)), most = Math.Max(0, count - fit);
            if (Over(x, y, w, h) && _i.Wheel != 0f) scroll -= MathF.Sign(_i.Wheel) * (row > 50f ? 1f : 3f);
            scroll = Math.Clamp(scroll, 0f, most);
            int first = (int)scroll;
            for (int n = first; n < Math.Min(count, first + fit); n++) draw(n, y + (n - first) * row);
            if (most == 0) return;
            float at = scroll / most;
            Bar(x + w - 6f, y, 6f, h, (float)fit / count, ref at);
            scroll = at * most;
        }

        /// <summary>The scrollbar and wheel of an area with everything in it that high. The caller draws what is in it, between a Clip and an Unclip.</summary>
        /// <param name="step">For one step of the wheel.</param>
        public void Scroll(float x, float y, float w, float h, float total, float step, ref Scrolling scroll)
        {
            float most = MathF.Max(0f, total - h);
            if (_i.Wheel != 0f && Over(x, y, w, h)) scroll.To -= MathF.Sign(_i.Wheel) * step;
            scroll.To = Math.Clamp(scroll.To, 0f, most);
            // Quick at first and then slower; at once when no time goes by.
            float left = scroll.To - scroll.At;
            scroll.At = _i.Time <= 0f || MathF.Abs(left) < 0.5f ? scroll.To : scroll.At + left * (1f - MathF.Exp(-_i.Time * 20f));
            scroll.At = Math.Clamp(scroll.At, 0f, most);
            if (most <= 0f) return;
            float at = scroll.At / most;
            if (Bar(x + w - 8f, y, 8f, h, h / total, ref at)) scroll.At = scroll.To = at * most;
        }

        /// <summary>A scrollbar that can be pulled; a click beside the block brings it there.</summary>
        /// <param name="at">From 0 to 1.</param>
        private bool Bar(float x, float y, float w, float h, float part, ref float at)
        {
            float size = MathF.Max(24f, h * part), room = h - size, block = y + room * at;
            var me = (x, y);
            bool over = Over(x - 4f, y, w + 6f, h);
            if (over && _i.LeftDown)
            {
                Hold(me);
                _held.From = _i.Y >= block && _i.Y < block + size ? _i.Y - block : size / 2f;
            }
            bool holds = Holds(me);
            if (holds && room > 0f)
            {
                at = Math.Clamp((_i.Y - _held.From - y) / room, 0f, 1f);
                block = y + room * at;
            }
            _d.Fill(x, y, w, h, Theme.Inset, 3);
            _d.Fill(x, block, w, size, holds ? Theme.Blue : over ? Theme.Faint : Theme.Edge, 3);
            return holds;
        }

        /// <summary>A line with a knob for a whole number, in steps.</summary>
        /// <returns>What it is now.</returns>
        public int Slider(string id, float x, float y, float w, int value, int least, int most, int step)
        {
            const float high = 24f, knob = 16f;
            bool over = Over(x - 4f, y, w + 8f, high);
            if (over && _i.LeftDown) Hold(id);
            bool holds = Holds(id);
            if (holds) value = Math.Clamp((int)MathF.Round((least + (most - least) * Math.Clamp((_i.X - x - knob / 2f) / (w - knob), 0f, 1f)) / step) * step, least, most);
            float at = most > least ? x + (w - knob) * (value - least) / (most - least) : x;
            _d.Fill(x, y + high / 2f - 3f, w, 6f, Theme.Inset, 3);
            _d.Fill(x, y + high / 2f - 3f, at - x + knob / 2f, 6f, Theme.Blue, 3);
            _d.Box(at, y + high / 2f - knob / 2f, knob, knob, holds || over ? Theme.BlueOver : Theme.Blue, Theme.Text, (int)(knob / 2f), 2f);
            return value;
        }

        // ── Text ────────────────────────────────────────────────────────────────

        /// <summary>How wide the letters from space to ~ are, in thousandths of the size: Inter regular and semibold, printed by Tools/ui/make.py.</summary>
        private static readonly short[] Letters = { 281, 288, 466, 633, 642, 982, 644, 300, 365, 365, 501, 662, 288, 460, 288, 360, 631, 407, 610, 618, 646, 608, 620, 566, 619, 620, 288, 302, 662, 662, 662, 511, 966, 690, 654, 730, 722, 601, 590, 746, 743, 269, 571, 672, 565, 903, 753, 765, 639, 765, 644, 642, 646, 744, 690, 985, 682, 679, 629, 365, 360, 365, 471, 456, 323, 562, 612, 571, 612, 583, 370, 613, 591, 242, 242, 549, 242, 876, 591, 600, 612, 612, 376, 528, 327, 591, 562, 818, 546, 562, 552, 426, 333, 426, 662 }, BoldLetters = { 252, 321, 523, 644, 650, 1004, 663, 326, 373, 373, 540, 673, 319, 465, 319, 379, 660, 423, 623, 636, 666, 629, 640, 576, 640, 640, 319, 329, 673, 673, 673, 543, 999, 728, 659, 737, 722, 605, 588, 749, 746, 277, 580, 703, 565, 922, 759, 769, 645, 773, 652, 650, 660, 736, 728, 1020, 720, 713, 652, 373, 379, 373, 481, 469, 351, 574, 624, 583, 624, 591, 389, 625, 612, 262, 262, 569, 262, 900, 612, 609, 624, 624, 397, 549, 353, 612, 587, 839, 569, 588, 566, 455, 359, 455, 673 };

        /// <summary>How wide a text really gets, from the engine; the editor doesn't know it.</summary>
        public static Func<string, int, bool, float> Measured { get; set; }
        public static float Exactly(string text, int size, bool bold) => text == "" ? 0f : Measured?.Invoke(text, size, bold) ?? Wide(text, size, bold);

        /// <summary>About how wide a text gets, a little too wide rather than too narrow.</summary>
        public static float Wide(ReadOnlySpan<char> text, int size, bool bold)
        {
            int wide = 0;
            short[] letters = bold ? BoldLetters : Letters;
            foreach (char c in text) wide += c is >= ' ' and <= '~' ? letters[c - ' '] : 700;
            return wide * size * 0.00102f;
        }

        /// <summary>The text, or as much of it as fits with ... behind it.</summary>
        public static string Cut(string text, float room, int size, bool bold)
        {
            if (Wide(text, size, bold) <= room) return text;
            int n = text.Length;
            while (n > 0 && Wide(text.AsSpan(0, n), size, bold) + Wide("...", size, bold) > room) n--;
            return n == 0 ? "" : text[..n].TrimEnd() + "...";
        }

        /// <summary>Over more lines; what doesn't fit on the last one is cut off.</summary>
        public static List<string> Wrap(string text, float room, int size, bool bold, int most)
        {
            var lines = new List<string>();
            string line = "";
            foreach (string word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                string longer = line == "" ? word : line + " " + word;
                if (line == "" || lines.Count == most - 1 || Wide(longer, size, bold) <= room) { line = longer; continue; }
                lines.Add(line);
                line = word;
            }
            if (line != "") lines.Add(line);
            return lines.ConvertAll(l => Cut(l, room, size, bold));
        }
    }

    /// <summary>What is drawn over the 3D picture itself: grid, chosen room, handles, names and faults.</summary>
    public sealed partial class EditorSession
    {
        /// <summary>The bar over the full width, the bar with tools over the 3D picture, the heads of the panels, and the panels beside it.</summary>
        private const float Top = 52f, Bar = 42f, Tab = 32f, Right = 340f, Hint = 32f;
        private float Left => Tight ? 232f : 300f;
        private static uint Accent => Theme.Ice;
        private static uint Good => Theme.Good;
        private static uint Bad => Theme.Bad;
        private static uint Ink => Theme.Body;
        private static uint Dim => Theme.Muted;
        private static uint Panel => Theme.Surface;
        private static uint Field => Theme.Inset;

        private static uint Rgba(int rgb) => (uint)rgb << 8 | 0xFFu;

        private void Overlay(DrawList d, EditorInput i)
        {
            bool rooms = _tool == Tool.Room || _act is Act.NewRoom or Act.Resize || _act is Act.Move or Act.Turn && (_newRoom != null || SelectedRoom != null);
            uint edge = rooms ? 0xB8C4B8A0u : 0x8A968A50u;
            if (rooms)
            {
                for (float x = Layout.West + 1f; x < Layout.East; x++) Eye.Line(d, new Vector3(x, 0.01f, Layout.South), new Vector3(x, 0.01f, Layout.North), 1, x % 5f == 0f ? 0xB8C4B860u : 0xB8C4B828u);
                for (float z = Layout.South + 1f; z < Layout.North; z++) Eye.Line(d, new Vector3(Layout.West, 0.01f, z), new Vector3(Layout.East, 0.01f, z), 1, z % 5f == 0f ? 0xB8C4B860u : 0xB8C4B828u);
            }
            Square(d, Layout.West, Layout.South, Layout.East, Layout.North, 0.01f, 2, edge);

            DrawSpots(d, i);
            BelowLines(d);
            GhostLines(d);
            if (Marks.Names && !SpotsShown) foreach (RoomData room in Here.Rooms) // those names would hide the cursed items
            {
                if (_act is Act.Move or Act.Turn || room.PartOf != 0 || room.Id == _selected || !Eye.OnScreen(new Vector3(room.MiddleX, 0f, room.MiddleZ), out float x, out float y)) continue;
                float wide = Ui.Wide(room.Name, 13, true) + 18f;
                d.Fill(x - wide / 2f, y - 11f, wide, 22f, Theme.Glass, 5);
                d.Text(x - wide / 2f, y - 11f, wide, 22f, room.Name, 13, Theme.Text, Align.Middle, true);
            }
            if (HoverId != _selected && Map.Rooms.FirstOrDefault(r => r.Id == HoverId) is { } under) Around(d, under, 0.04f, 2, 0xFFFFFF90);
            else if (HoverId != _selected && HoverId != 0) Mark(d, HoverId, 0xFFFFFFB0, 1);

            uint color = Wrong ? Bad : Accent;
            if (SelectedRoom is { } chosen)
            {
                if (Shape.IsJoined(Map, chosen)) Around(d, chosen, HandleY, 2, color & 0xFFFFFF00 | 0x90);
                Square(d, chosen.X, chosen.Z, chosen.East, chosen.North, HandleY, 3, color);
                if (Eye.OnScreen(new Vector3(chosen.MiddleX, 0f, chosen.MiddleZ), out float x, out float y))
                {
                    string about = $"{chosen.Name}  {chosen.Width:0.##} x {chosen.Depth:0.##} m";
                    float wide = Ui.Wide(about, 14, true) + 22f;
                    d.Fill(x - wide / 2f, y - 13f, wide, 26f, Theme.Glass, 5);
                    d.Text(x - wide / 2f, y - 13f, wide, 26f, about, 14, color, Align.Middle, true);
                }
                if (_act is Act.None or Act.Press && _tool is Tool.Select)
                    foreach (var (hx, hz) in Handles)
                        if (Eye.OnScreen(HandleAt(chosen, hx, hz), out x, out y))
                        {
                            d.Fill(x - 8f, y - 8f, 16f, 16f, Theme.Page);
                            d.Fill(x - 6f, y - 6f, 12f, 12f, MathF.Abs(i.X - x) < 11f && MathF.Abs(i.Y - y) < 11f ? 0xFFFFFFFF : color);
                        }
            }
            else if (_selected != 0) Mark(d, _selected, color, 2);
            OpenTags(d);
            GardenMarks(d);
            SpotTags(d);
            Links(d);
            BandLines(d);
            WallMarks(d, i);
            if (_refused is { } box) Cage(d, box, Bad, 3);
            if (_tool == Tool.Room && _act == Act.None && _inside && Picker.AtHeight(Eye.Place, _way, 0f, out Vector3 at)
                && RoomEdges.Place(Map, null, Floor, new Area(at.X, at.Z, at.X, at.Z), true, false, true, false, RoomSteps) is var corner
                && Eye.OnScreen(new Vector3(corner.X0, 0f, corner.Z0), out float px, out float py)) d.Fill(px - 6f, py - 6f, 12f, 12f, Good);

            Frame(d, i);
            if (_act != Act.None) return;
            foreach (Finding f in _findings.Where(f => f.Fault && f.Id != 0))
            {
                var (fx, fz, _) = PlaceOf(f.Id);
                if (!Eye.OnScreen(new Vector3(fx, 0.5f, fz), out float x, out float y)) continue;
                d.Fill(x - 10f, y - 36f, 20f, 24f, Bad);
                d.Text(x - 10f, y - 36f, 20f, 24f, "!", 18, 0xFFFFFFFF, Align.Middle, true);
            }
        }

        /// <summary>The walls of the rooms with a line around them, kept until something changes.</summary>
        private readonly Dictionary<int, List<Shape.Run>> _runs = new();
        private int _runsOf = -1;

        /// <summary>Along the walls of a whole room.</summary>
        private void Around(DrawList d, RoomData room, float y, int thick, uint color)
        {
            if (_runsOf != Version) { _runsOf = Version; _runs.Clear(); }
            if (!_runs.TryGetValue(room.Id, out List<Shape.Run> walls)) _runs[room.Id] = walls = Shape.Runs(Map, room);
            foreach (Shape.Run w in walls)
                Eye.Line(d, w.AlongZ ? new Vector3(w.Line, y, w.From) : new Vector3(w.From, y, w.Line), w.AlongZ ? new Vector3(w.Line, y, w.To) : new Vector3(w.To, y, w.Line), thick, color);
        }

        private void Square(DrawList d, float x0, float z0, float x1, float z1, float y, int thick, uint color)
        {
            Vector3 a = new(x0, y, z0), b = new(x1, y, z0), c = new(x1, y, z1), e = new(x0, y, z1);
            Eye.Line(d, a, b, thick, color);
            Eye.Line(d, b, c, thick, color);
            Eye.Line(d, c, e, thick, color);
            Eye.Line(d, e, a, thick, color);
        }

        /// <summary>A box of lines around an item or wall part, unless the 3D world gives it a real outline.</summary>
        private void Mark(DrawList d, int id, uint color, int thick)
        {
            if (id < 0) { if (!RealOutlines && FindOwn(id, out Thing own) && (own.Kind == ThingKind.Switch || ShowsLamp(own))) Cage(d, BoxOf(own), color, thick); return; }
            if (Map.WallParts.FirstOrDefault(p => p.Id == id) is { } part) { if (!RealOutlines || Layout.CanWiden(part.Kind)) Cage(d, Picker.BoxOf(Map, part), color, thick); }
            else if (!RealOutlines && Map.Items.FirstOrDefault(o => o.Id == id) is { } item && !Hideout.Is(item)) Cage(d, Picker.BoxOf(Map, item), color, thick);
        }

        private void Cage(DrawList d, Picker.Box box, uint color, int thick)
        {
            Vector3[] c = Picker.Corners(box, 0.01f);
            for (int n = 0; n < 8; n++)
                foreach (int bit in new[] { 1, 2, 4 })
                    if ((n & bit) == 0) Eye.Line(d, c[n], c[n | bit], thick, color);
        }
    }
}
