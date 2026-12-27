using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// A hiding spot is an outline on the floor. Its blocks scale it, its inside or its name moves all of it, and what is put
    /// down in it belongs to it: no other way to choose its parts is needed.
    /// </summary>
    public sealed partial class EditorSession
    {
        private const uint SpotColor = 0xFFB340FF;
        private const float SpotY = 0.02f, SpotTagHigh = 22f, NearLine = 7f, NearHandle = 11f, LeastForSides = 48f;

        private readonly List<(ItemData box, Vector3[] corners, string text, string more)> _spotLines = new();
        private (int, int, MapData) _spotLinesOf = (-1, 0, null);

        /// <summary>The hiding spots of this floor; worked out again when something changed.</summary>
        private List<(ItemData box, Vector3[] corners, string text, string more)> SpotLines()
        {
            var now = (Version, Floor, Map);
            if (now == _spotLinesOf) return _spotLines;
            _spotLinesOf = now;
            _spotLines.Clear();
            foreach (ItemData box in Map.Items)
            {
                if (box.Floor != Floor || !Hideout.Is(box)) continue;
                var (w, _, deep) = Layout.SizeOf(box);
                Vector3 At(int r, int f) => Placing.InWorld(box, r * w / 2f, f * deep / 2f) is var (x, z) ? new Vector3(x, SpotY, z) : default;
                string name = NameOf(box) + (IsShut(box.Id) ? " (blocked)" : "");
                if (!Map.Items.Exists(o => o.Hide == box.Id)) name += ": drag things in here";
                _spotLines.Add((box, new[] { At(-1, -1), At(1, -1), At(1, 1), At(-1, 1) }, name, FormattableString.Invariant($"{name}   {w:0.0#} x {deep:0.0#} m")));
            }
            return _spotLines;
        }

        /// <summary>Its name is at the side that is lowest in the picture, where the least stands before it.</summary>
        private bool SpotTagAt(Vector3[] corners, string text, out float x, out float y, out float wide)
        {
            (x, y, wide) = (0f, float.MinValue, Ui.Wide(text, 13, true) + 18f);
            for (int n = 0; n < 4; n++)
                if (Eye.OnScreen((corners[n] + corners[(n + 1) % 4]) / 2f, out float sx, out float sy) && sy > y) (x, y) = (sx, sy);
            y += 20f;
            return y > 0f;
        }

        private void DrawSpots(DrawList d, in EditorInput i)
        {
            foreach (var (box, c, text, more) in SpotLines())
            {
                bool on = box.Id == _selected, takes = _act == Act.Move && !on && SelectedItem is { } held && held.Hide == box.Id;
                uint color = on ? Wrong ? Bad : Accent : takes ? Good : box.Id == HoverId ? 0xFFFFFFFFu : SpotColor;
                for (int n = 0; n < 4; n++) Eye.Line(d, c[n], c[(n + 1) % 4], takes ? 5 : on ? 3 : 2, color);
                string says = on ? more : text;
                if (SpotTagAt(c, says, out float x, out float y, out float wide))
                {
                    d.Fill(x - wide / 2f, y - SpotTagHigh / 2f, wide, SpotTagHigh, Theme.Glass, 5);
                    d.Text(x - wide / 2f, y - SpotTagHigh / 2f, wide, SpotTagHigh, says, 13, color, Align.Middle, true);
                }
                if (!on || !SpotScales) continue;
                foreach (var (hx, hz) in Handles)
                {
                    if (!SpotHandle(box, c, hx, hz, out x, out y)) continue;
                    d.Fill(x - 8f, y - 8f, 16f, 16f, Theme.Page);
                    d.Fill(x - 6f, y - 6f, 12f, 12f, MathF.Abs(i.X - x) < NearHandle && MathF.Abs(i.Y - y) < NearHandle ? 0xFFFFFFFF : color);
                }
            }
        }

        // ── Scaling ─────────────────────────────────────────────────────────────

        private bool SpotScales => _act is Act.None or Act.Press or Act.Stretch && _tool == Tool.Select && _also.Count == 0 && SelectedItem is { Locked: false };

        /// <summary>The block under the mouse.</summary>
        private bool _spotUnder;
        private int _spotX, _spotZ;

        /// <summary>Where a block is on the screen. On a side that is short there, only the corners have one.</summary>
        private bool SpotHandle(ItemData box, Vector3[] c, int hx, int hz, out float x, out float y)
        {
            var (w, _, deep) = Layout.SizeOf(box);
            var (wx, wz) = Placing.InWorld(box, hx * w / 2f, hz * deep / 2f);
            if (!Eye.OnScreen(new Vector3(wx, SpotY, wz), out x, out y)) return false;
            if (hx != 0 && hz != 0) return true;
            var (a, b) = hx == 0 ? (c[0], c[1]) : (c[1], c[2]);
            return Eye.OnScreen(a, out float ax, out float ay) && Eye.OnScreen(b, out float bx, out float by) && MathF.Abs(ax - bx) + MathF.Abs(ay - by) > LeastForSides;
        }

        private bool OnSpotHandle(in EditorInput i, out int hx, out int hz)
        {
            (hx, hz) = (0, 0);
            if (!_inside || Walking || _act != Act.None || !SpotScales || !Hideout.Is(SelectedItem)) return false;
            foreach (var (box, c, _, _) in SpotLines())
            {
                if (box.Id != _selected) continue;
                foreach (var (x, z) in Handles)
                    if (SpotHandle(box, c, x, z, out float sx, out float sy) && MathF.Abs(sx - i.X) < NearHandle && MathF.Abs(sy - i.Y) < NearHandle) { (hx, hz) = (x, z); return true; }
            }
            return false;
        }

        /// <summary>The side or corner follows the mouse and the other side stays. What comes in it belongs to it then.</summary>
        private void StretchSpot()
        {
            if (!_inside || !Picker.AtHeight(Eye.Place, _way, 0f, out Vector3 at)) return;
            Map = _start.Clone();
            if (SelectedItem is not { } box) { Cancel(); return; }
            Hideout.Stretch(Map, box, _edgeX, _edgeZ, at.X, at.Z, _mode == PlaceMode.Snap ? 0.25f : _mode == PlaceMode.Precise ? 0.01f : 0.05f, _mode != PlaceMode.Precise);
            Hideout.TakeIn(Map.Items, box, _start.Items.Find(o => o.Id == box.Id));
            ItemsChanged();
        }

        // ── Pointing at it ──────────────────────────────────────────────────────

        /// <summary>The name, the line and the free floor in it mean the whole spot; a thing in it means that thing.</summary>
        private Hit OverSpotLines(Hit hit, in EditorInput i)
        {
            if (!_inside) return hit;
            bool thing = hit.Kind is HitKind.Item or HitKind.Part or HitKind.Own, more = i.Shift || i.Ctrl;
            ItemData found = null;
            foreach (var (box, c, text, long1) in SpotLines())
            {
                if (box.Locked) continue;
                if (SpotTagAt(c, box.Id == _selected ? long1 : text, out float x, out float y, out float wide) && MathF.Abs(i.X - x) < wide / 2f && MathF.Abs(i.Y - y) < SpotTagHigh / 2f) { found = box; break; }
                if (thing) continue;
                if (!more && hit.Kind == HitKind.Floor && Layout.Covers(box, hit.At.X, hit.At.Z)) found ??= box;
                else for (int n = 0; n < 4 && found == null; n++) if (NearTo(i.X, i.Y, c[n], c[(n + 1) % 4])) found = box;
            }
            return found != null && Picker.AtHeight(Eye.Place, _way, 0f, out Vector3 at) ? new Hit(HitKind.Item, found.Id, at, Vector3.UnitY, 0.1f) : hit;
        }

        private bool NearTo(float x, float y, Vector3 from, Vector3 to)
        {
            if (!Eye.OnScreen(from, out float ax, out float ay) || !Eye.OnScreen(to, out float bx, out float by)) return false;
            float dx = bx - ax, dy = by - ay, along = Math.Clamp(((x - ax) * dx + (y - ay) * dy) / MathF.Max(1f, dx * dx + dy * dy), 0f, 1f);
            (dx, dy) = (x - ax - dx * along, y - ay - dy * along);
            return dx * dx + dy * dy < NearLine * NearLine;
        }

        // ── In and out ──────────────────────────────────────────────────────────

        /// <summary>What was moved or put down belongs to the spot it stands in now. What goes with its own spot stays in that.</summary>
        /// <param name="before">How it was; null for what is new.</param>
        private void CrossSpots(List<ItemData> before)
        {
            if (!Map.Items.Exists(Hideout.Is)) return;
            List<ItemData> chosen = Chosen().ToList();
            foreach (ItemData o in chosen)
                if (!Hideout.Is(o) && (o.Hide == 0 || !chosen.Exists(b => b.Id == o.Hide))) Hideout.Cross(Map.Items, o, before, IsShut);
        }

        private void SayCrossed(ItemData item, int had)
        {
            if (Hideout.Is(item) || item.Hide == had) return;
            ItemData spot = Map.Items.Find(o => o.Id == (item.Hide != 0 ? item.Hide : had));
            if (spot == null) return;
            Say(item.Hide == 0 ? $"Not a part of \"{NameOf(spot)}\" any more"
                : item.Only == HideState.Blocked ? $"In \"{NameOf(spot)}\", only when the game blocks it"
                : IsShut(spot.Id) ? "This is there in both states: " + char.ToLowerInvariant(StaysText[0]) + StaysText[1..] : $"A part of \"{NameOf(spot)}\" now");
        }
    }
}
