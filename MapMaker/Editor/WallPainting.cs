using System;
using System.Collections.Generic;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>One wall of a room: painting it, choosing it in the settings of the room, and the line around it.</summary>
    public sealed partial class EditorSession
    {
        // ── The Paint tool ──────────────────────────────────────────────────────

        /// <summary>Only the wall that is clicked; with Shift it is the other way around.</summary>
        private bool _oneWall;
        /// <summary>What a click gives. The look was chosen: until then a colour alone leaves the look of a wall as it is.</summary>
        private bool _paintLook = true, _paintColour, _lookPicked;
        private string _paintTint;

        /// <summary>In place of the settings of the map, while the tool is on.</summary>
        private void PaintPart(DrawList d, Ui ui, EditorInput i, float x, ref float y, float w)
        {
            float half = (w - 6f) / 2f, top = y;
            bool Half(int n, string text, bool on, string icon, string tip) => ui.Button(x + n * (half + 6f), top, half, 32f, text, on, true, Align.Middle, 0, 13, icon, tip) && _act == Act.None;
            d.Text(x, y - 4f, w, 22f, "A click paints", 13, Theme.Text, Align.Left, true);
            top += 20f;
            if (Half(0, "Whole room", !_oneWall, "room", "All walls of the room. Shift + click: one wall")) { StopTyping(); _oneWall = false; }
            if (Half(1, "One wall", _oneWall, "walls", "Only the wall under the mouse. Shift + click: the whole room")) { StopTyping(); _oneWall = true; }
            top += 44f;
            d.Text(x, top - 4f, w, 22f, "With", 13, Theme.Text, Align.Left, true);
            top += 20f;
            // One of the two is always on, or a click would do nothing.
            if (Half(0, "Look", _paintLook, _paintLook ? "good" : null, "The look that is chosen below")) { StopTyping(); _paintLook = !_paintLook; _paintColour |= !_paintLook; _lookPicked = true; }
            if (Half(1, "Colour", _paintColour, _paintColour ? "good" : null, "The colour that is chosen here; None takes a colour away")) { StopTyping(); _paintColour = !_paintColour; _paintLook |= !_paintColour; }
            top += 42f;
            Swatch(d, _paint, x, top, 30f);
            d.Text(x + 40f, top, w - 40f, 30f, Ui.Cut(_paint.Name, w - 40f, 13, false), 13, _paintLook ? Ink : Theme.Faint);
            y = top + 42f;
            if (Paintbox(d, ui, i, x, ref y, ref _paintTint)) (_paintColour, _paintLook) = (true, _paintLook && _lookPicked);
            d.Text(x, y, w, 20f, _paintLook ? "Other looks are below, in \"Walls and floors\"." : "Only the colour changes: each wall keeps its look.", 12, Theme.Faint);
            y += 24f;
        }

        /// <param name="one">Only the wall that is pointed at.</param>
        /// <returns>False when nothing was painted.</returns>
        private bool Paint(RoomData room, bool one)
        {
            bool wall = _hit.Kind == HitKind.Wall;
            LookKind kind = _paintLook ? _paint.Kind : wall || one ? LookKind.Wall : LookKind.Floor;
            if (kind == LookKind.Wall)
            {
                if (one && !wall) { Say("Click a wall: only one wall is painted now", true); return false; }
                int side = one ? SideOf(room, _hit) : -1;
                if (_paintLook) OwnWalls.Look(Map, room, side, _paint.Id);
                if (_paintColour) OwnWalls.Tint(Map, room, side, _paintTint);
                return true;
            }
            if (kind == LookKind.Floor)
            {
                if (_paintLook) room.Ground = _paint.Id;
                if (_paintColour) room.GroundTint = _paintTint;
            }
            else
            {
                if (_paintLook) room.Ceiling = _paint.Id;
                if (_paintColour) room.CeilingTint = _paintTint;
            }
            return true;
        }

        /// <summary>The inside of a closet; a colour alone goes on its walls.</summary>
        private bool Paint(WallPart closet)
        {
            LookKind kind = _paintLook ? _paint.Kind : LookKind.Wall;
            if (kind == LookKind.Ceiling) { Say("A closet only has walls and a floor", true); return false; }
            if (_paintLook) { if (kind == LookKind.Floor) closet.InGround = _paint.Id; else closet.InWall = _paint.Id; }
            if (_paintColour) { if (kind == LookKind.Floor) TintGround(closet, _paintTint); else TintWall(closet, _paintTint); }
            return true;
        }

        // No colour in a room with one: only with a look of its own (Layout.InsideOf).
        private void TintWall(WallPart closet, string tint)
        {
            string look = Layout.InsideOf(Map, closet).Wall;
            closet.InWallTint = tint;
            if (tint == null && Layout.InsideOf(Map, closet).WallTint != null) closet.InWall = look;
        }

        private void TintGround(WallPart closet, string tint)
        {
            string look = Layout.InsideOf(Map, closet).Ground;
            closet.InGroundTint = tint;
            if (tint == null && Layout.InsideOf(Map, closet).GroundTint != null) closet.InGround = look;
        }

        // ── In the settings of a room ───────────────────────────────────────────

        private static readonly string[] SideNames = { "North", "East", "South", "West" }, WallNames = { "North wall", "East wall", "South wall", "West wall" };

        /// <summary>Which wall of the chosen room is changed; -1: all. And the one whose button is under the mouse.</summary>
        private int _wallSide = -1, _wallOver = -1;
        private int _wallSideOf;
        private readonly bool[] _hasWall = new bool[4];
        private (int, int) _hasWallOf;

        private static bool HasOwnTints(RoomData room) => room.SideTints != null;

        /// <returns>0 north, 1 east, 2 south, 3 west, or -1 for all of them.</returns>
        private int WhichWall(Ui ui, float x, ref float y, float w, RoomData room)
        {
            if (_hasWallOf != (room.Id, Version))
            {
                _hasWallOf = (room.Id, Version);
                for (int n = 0; n < 4; n++) _hasWall[n] = OwnWalls.Runs(Map, room, n).Count > 0;
            }
            if (_wallSideOf != room.Id || _wallSide >= 0 && !_hasWall[_wallSide]) (_wallSideOf, _wallSide) = (room.Id, -1);
            float bw = (w - 16f) / 5f;
            for (int n = -1; n < 4; n++)
            {
                float bx = x + (n + 1) * (bw + 4f);
                bool there = n < 0 || _hasWall[n];
                if (ui.Button(bx, y, bw, 28f, n < 0 ? "All" : SideNames[n], _wallSide == n, there, Align.Middle, 0, 13, null, n < 0 ? "All walls of the room" : there ? "Only this wall" : "The room goes on there") && _act == Act.None)
                {
                    StopTyping();
                    if (_choosing == (_wallSide < 0 ? "Walls" : WallNames[_wallSide])) _choosing = n < 0 ? "Walls" : WallNames[n]; // the list stays open
                    _wallSide = n;
                }
                if (n >= 0 && there && ui.Over(bx, y, bw, 28f)) _wallOver = n;
            }
            y += 34f;
            return _wallSide;
        }

        // ── Around a wall ───────────────────────────────────────────────────────

        private readonly List<(Vector3 from, Vector3 to, float high)> _frames = new();
        private (int, int, int) _framesOf;

        private void WallMarks(DrawList d, in EditorInput i)
        {
            int over = _wallOver;
            _wallOver = -1; // the settings are drawn later: it is always that of the last picture
            if (_act is not (Act.None or Act.Mix)) return;
            if (_tool == Tool.Paint)
            {
                if (!_inside || _act != Act.None || _hit.Kind is not (HitKind.Wall or HitKind.Floor)) return;
                RoomData room = null;
                foreach (RoomData r in Map.Rooms) if (r.Id == _hit.Id) { room = r; break; }
                if (room == null) return;
                bool walls = _paintLook ? _paint.Kind == LookKind.Wall : _hit.Kind == HitKind.Wall || _oneWall != i.Shift;
                if (!walls || _oneWall == i.Shift) Around(d, room, HandleY, 3, Accent);
                else if (_hit.Kind == HitKind.Wall) FrameWall(d, room, SideOf(room, _hit), 3, Accent);
                return;
            }
            if (SelectedRoom is not { } chosen || _roomLamps || _roomFill) return;
            if (_wallSide >= 0 && _wallSideOf == chosen.Id && !Marks.IsOff(LooksPart)) FrameWall(d, chosen, _wallSide, 2, Accent);
            if (over >= 0 && over != _wallSide) FrameWall(d, chosen, over, 2, 0xFFFFFFFFu);
        }

        private const string LooksPart = "Walls, floor and ceiling";

        /// <summary>Around the inner side of a wall, as high as it is shown.</summary>
        private void FrameWall(DrawList d, RoomData room, int side, int thick, uint color)
        {
            if (_framesOf != (room.Id, side, Version))
            {
                _framesOf = (room.Id, side, Version);
                _frames.Clear();
                foreach (Shape.Run run in OwnWalls.Runs(Map, room, side))
                {
                    float at = run.Line - run.Outward * (Layout.Half + 0.01f), from = run.From + Layout.Half, to = run.To - Layout.Half, middle = run.Line - run.Outward * Layout.Half / 2f, high = 0f;
                    foreach (Block b in _near)
                    {
                        if (b.Kind != BlockKind.Wall || b.Y1 <= high) continue;
                        var (l0, l1, a0, a1) = run.AlongZ ? (b.X0, b.X1, b.Z0, b.Z1) : (b.Z0, b.Z1, b.X0, b.X1);
                        if (l0 < middle && l1 > middle && l1 - l0 < Layout.Half + 0.01f && a0 < to - 0.05f && a1 > from + 0.05f) high = b.Y1;
                    }
                    _frames.Add(run.AlongZ ? (new Vector3(at, 0.01f, from), new Vector3(at, 0.01f, to), MathF.Max(high, 0.1f)) : (new Vector3(from, 0.01f, at), new Vector3(to, 0.01f, at), MathF.Max(high, 0.1f)));
                }
            }
            foreach (var (from, to, high) in _frames)
            {
                Vector3 a = new(from.X, high, from.Z), b = new(to.X, high, to.Z);
                Eye.Line(d, from, to, thick, color);
                Eye.Line(d, to, b, thick, color);
                Eye.Line(d, b, a, thick, color);
                Eye.Line(d, a, from, thick, color);
            }
        }
    }
}
