using System.Collections.Generic;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>Where the ghost can walk, as lines over the floor that is shown.</summary>
    public sealed partial class EditorSession
    {
        private const uint Walks = 0x4FB4FFFF, CantReach = 0xFF7A2EFF, Rounds = 0xF2D34BFF;
        private const float WalkY = 0.03f;
        private const string WalkText = "Estimate:", WalksText = "the ghost can walk here", CantReachText = "it can't get here", RoundsText = "you can run around this";
        private static readonly float WalkWide = Ui.Wide(WalkText, 13, true), WalksWide = Ui.Wide(WalksText, 13, false), CantReachWide = Ui.Wide(CantReachText, 13, false), RoundsWide = Ui.Wide(RoundsText, 13, false);

        private bool _ghostWalk;
        private (int edits, int floor) _walkOf = (-1, 0);
        private readonly List<(Vector3 from, Vector3 to, int thick, uint color)> _walkLines = new();

        /// <summary>Worked out again after a change of the map or on another floor; not while something is being moved, then the old lines stay.</summary>
        private void GhostLines(DrawList d)
        {
            if (!_ghostWalk) return;
            if (_walkOf.floor != Floor || _walkOf.edits != _edits && _act is Act.None or Act.Press or Act.Pan)
            {
                _walkOf = (_edits, Floor);
                _walkLines.Clear();
                var walk = new Walkable(Seen, Floor);
                Add(walk.Filling(true, 6), 1, Theme.Fade(Walks, 0x70));
                Add(walk.Outline(true), 2, Walks);
                Add(walk.Filling(false, 3), 1, Theme.Fade(CantReach, 0xA0));
                Add(walk.Outline(false), 2, CantReach);
                foreach (Walkable.Loop loop in walk.Loops()) Add(loop.Lines, 3, Rounds);
            }
            foreach (var (from, to, thick, color) in _walkLines) Eye.Line(d, from, to, thick, color);

            void Add(List<(Vector2 from, Vector2 to)> lines, int thick, uint color)
            {
                foreach (var (from, to) in lines) _walkLines.Add((new Vector3(from.X, WalkY, from.Y), new Vector3(to.X, WalkY, to.Y), thick, color));
            }
        }

        /// <summary>What the colours mean, at the bottom of the 3D picture.</summary>
        private void GhostLegend(DrawList d)
        {
            if (!_ghostWalk) return;
            float w = WalkWide + WalksWide + CantReachWide + RoundsWide + 115f, x = Eye.ViewX + (Eye.ViewW - w) / 2f, y = Eye.ViewY + Eye.ViewH - 38f;
            d.Fill(x, y, w, 28f, Theme.Glass, 5);
            d.Text(x + 11f, y, WalkWide, 28f, WalkText, 13, Theme.Text, Align.Left, true);
            x += WalkWide + 20f;
            d.Fill(x, y + 8f, 12f, 12f, Walks, 2);
            d.Text(x + 18f, y, WalksWide, 28f, WalksText, 13, Theme.Text);
            x += WalksWide + 33f;
            d.Fill(x, y + 8f, 12f, 12f, CantReach, 2);
            d.Text(x + 18f, y, CantReachWide, 28f, CantReachText, 13, Theme.Text);
            x += CantReachWide + 33f;
            d.Fill(x, y + 8f, 12f, 12f, Rounds, 2);
            d.Text(x + 18f, y, RoundsWide, 28f, RoundsText, 13, Theme.Text);
        }
    }
}
