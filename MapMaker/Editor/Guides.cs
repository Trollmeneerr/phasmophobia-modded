using System;
using System.Linq;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>Lines that help while furniture hangs on the mouse: where it stands, its front, how far the walls are and what it's in line with.</summary>
    public sealed partial class EditorSession
    {
        private const uint Doubt = 0xF0943CFF;
        private static uint InLine => Theme.BlueText;

        private void PlacingGuides(DrawList d)
        {
            AxisGuide(d);
            if (_act is Act.Move or Act.NewRoom or Act.Resize)
                foreach (Guide g in _roomGuides) Eye.Line(d, new Vector3(g.X0, 0.03f, g.Z0), new Vector3(g.X1, 0.03f, g.Z1), 3, InLine);
            if (_act is not (Act.Move or Act.Turn) || SelectedItem is not { } item || Hideout.Is(item)) return;
            uint color = Wrong ? Bad : _doubt != null ? Doubt : Accent;
            if (_doubt != null && !Wrong) Cage(d, Picker.BoxOf(Map, item), Doubt, 2);
            Print(d, item, item.Y + 0.01f, color, 2);
            if (item.Y > 0.3f && Catalog.Get(item.Asset)?.Stands is Stands.Wall or Stands.Ceiling)
            {
                // Where that is on the floor.
                Print(d, item, 0.01f, color & 0xFFFFFF00 | 0x80, 1);
                Eye.Line(d, new Vector3(item.X, 0.01f, item.Z), new Vector3(item.X, item.Y, item.Z), 1, color & 0xFFFFFF00 | 0x80);
            }
            if (_act == Act.Move)
                foreach (Guide g in _hanging.Guides) Eye.Line(d, new Vector3(g.X0, g.Y + 0.03f, g.Z0), new Vector3(g.X1, g.Y + 0.03f, g.Z1), 3, InLine);
            if (Layout.RoomAt(Map, item) is { } room && _others.All(o => !Placing.StandsOn(item, o)))
            {
                Distance(d, room, item, 1, 3);
                Distance(d, room, item, 0, 2);
            }
        }

        /// <summary>The footprint, with an arrow out of the front.</summary>
        private void Print(DrawList d, ItemData item, float y, uint color, int thick)
        {
            var (w, _, depth) = Layout.SizeOf(item);
            Vector3[] c = Picker.Corners(new Picker.Box(new Vector3(item.X, y, item.Z), new Vector3(w, 0f, depth), item.Angle));
            Eye.Line(d, c[0], c[1], thick, color);
            Eye.Line(d, c[1], c[3], thick, color);
            Eye.Line(d, c[3], c[2], thick, color);
            Eye.Line(d, c[2], c[0], thick, color);
            float looks = Placing.LooksTo(item), front = (looks - item.Angle) * MathF.PI / 180f, long1 = Math.Clamp((w + depth) * 0.2f, 0.12f, 0.35f);
            var (sin, cos) = MathF.SinCos(looks * MathF.PI / 180f);
            Vector3 way = new(sin, 0f, cos), side = new(cos, 0f, -sin), middle = new(item.X, y, item.Z);
            Vector3 edge = middle + way * (MathF.Abs(MathF.Sin(front)) * w + MathF.Abs(MathF.Cos(front)) * depth) / 2f, tip = edge + way * long1;
            Eye.Line(d, edge, tip, thick, color);
            Eye.Line(d, tip, tip + (side - way) * long1 * 0.4f, thick, color);
            Eye.Line(d, tip, tip - (side + way) * long1 * 0.4f, thick, color);
        }

        /// <summary>A line with the free space to the nearest of two walls.</summary>
        private void Distance(DrawList d, RoomData room, ItemData item, int one, int other)
        {
            WallSide a = new(room, one), b = new(room, other), wall = a.Away(item.X, item.Z) < b.Away(item.X, item.Z) ? a : b;
            float half = wall.Of(Layout.Footprint(item)).deep / 2f, away = wall.Away(item.X, item.Z) - half, along = wall.Along(item.X, item.Z);
            if (away < 0.03f) return;
            var (x0, z0) = wall.At(along, 0f);
            var (x1, z1) = wall.At(along, away);
            Eye.Line(d, new Vector3(x0, 0.02f, z0), new Vector3(x1, 0.02f, z1), 1, 0xFFFFFFB0);
            if (!Eye.OnScreen(new Vector3((x0 + x1) / 2f, 0.02f, (z0 + z1) / 2f), out float x, out float y)) return;
            d.Fill(x - 27f, y - 10f, 54f, 20f, Theme.Glass);
            d.Text(x - 27f, y - 10f, 54f, 20f, $"{away:0.00} m", 13, 0xFFFFFFFF, Align.Middle);
        }
    }
}
