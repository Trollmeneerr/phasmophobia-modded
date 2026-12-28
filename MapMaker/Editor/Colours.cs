using System;
using System.Linq;
using System.Runtime.CompilerServices;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>In the settings of what is chosen: the switch between easy and expert, own colours, and which light switch it is.</summary>
    public sealed partial class EditorSession
    {
        /// <summary>Chosen last, for the next one.</summary>
        private string _doorTint, _switchStyle, _breakerStyle;
        private const float SwitchStep = 0.05f;

        private bool Expert => Prefs.Expert;

        /// <summary>In the head of the panel, so that it is always in sight.</summary>
        private void ExpertSwitch(Ui ui, float x0)
        {
            const float easy = 52f, expert = 62f, h = 24f;
            float x = x0 + Right - expert - easy - 10f, y = Top + 4f;
            if (ui.Button(x, y, easy, h, "Easy", !Expert, true, Align.Middle, 0, 13, null, "Only the settings that are used most")) SetExpert(false);
            if (ui.Button(x + easy + 3f, y, expert, h, "Expert", Expert, true, Align.Middle, 0, 13, null, "All settings")) SetExpert(true);
        }

        private void SetExpert(bool on)
        {
            StopTyping();
            if (!on && _tool == Tool.Link) SetTool(Tool.Select); // its button isn't there any more
            Prefs.Expert = on;
        }

        private static readonly uint[] PaintColours = Array.ConvertAll(Paints.All, p => (uint)(p.R << 24 | p.G << 16 | p.B << 8 | 0xFF));

        /// <summary>None and all colours, with the name of the chosen one beside them, and the wheel for any other. A click changes it at once.
        /// While a colour is mixed "now" is <see cref="Paints.Live"/>, once; the picker puts the real one in its place, in the map too.</summary>
        /// <param name="box">Which of the boxes with colours it is: only one has its wheel open. By itself the line that calls this.</param>
        /// <returns>True when one was clicked; null in "now" is none.</returns>
        private bool Paintbox(DrawList d, Ui ui, EditorInput i, float x, ref float y, ref string now, [CallerLineNumber] int box = 0)
        {
            const float side = 24f, step = 28f, left = 84f;
            const int perRow = 8;
            string name = now == null ? "None" : now == Several ? "Different" : now == Paints.Live ? HexOf(Paints.LiveRgb) : now, clicked = now;
            bool overOne = false;
            for (int n = 0; n <= Paints.All.Length; n++)
            {
                float bx = x + left + n % perRow * step, by = y + n / perRow * step;
                string id = n == 0 ? null : Paints.All[n - 1].Id;
                if (n == 0) { d.Box(bx, by, side, side, Theme.Inset, Theme.Edge, 0); d.Icon(bx + 6f, by + 6f, 12f, "close", Dim); }
                else d.Fill(bx, by, side, side, PaintColours[n - 1]);
                bool on = id == now, over = ui.Over(bx, by, side, side);
                if (on || over) d.Outline(bx, by, side, side, on ? 3f : 2f, on ? Accent : 0xFFFFFFFFu);
                if (over || on && !overOne) name = n == 0 ? "None" : Paints.All[n - 1].Name;
                overOne |= over;
                if (over && i.LeftDown) clicked = id;
            }
            {
                // Any other colour, in the place that is left at the end of the second row.
                float bx = x + left + (perRow - 1) * step, by = y + step;
                bool open = _pickerOf == box, over = ui.Over(bx, by, side, side), on = Paints.IsOwn(now) || now == Paints.Live;
                d.Shade(bx, by, side, side, "wheel", 0xFFFFFFFFu);
                if (on || over || open) d.Outline(bx, by, side, side, on ? 3f : 2f, on ? Accent : 0xFFFFFFFFu);
                if (over) (name, overOne, ui.Tip, ui.TipX, ui.TipY) = ("Custom", true, "Any colour: a wheel, and a field for its code", bx + side / 2f, by + side);
                if (over && i.LeftDown) { StopTyping(); (_pickerOf, _pickerNew) = (open ? 0 : box, !open); }
            }
            d.Text(x, y, left - 6f, 24f, "Colour", 13, Ink);
            d.Text(x, y + 20f, left - 6f, 24f, name, 13, overOne ? Accent : Dim);
            y += (Paints.All.Length / perRow + 1) * step + 6f;
            if (_pickerOf == box && Mixer(d, ui, i, x, ref y, ref now, ref clicked)) return true;
            if (clicked == now) return false;
            StopTyping();
            now = clicked;
            return true;
        }

        // ── Light switches ──────────────────────────────────────────────────────

        /// <summary>The usual one is empty here, as nothing clicked is null.</summary>
        private static readonly (string id, string picture)[] SwitchPictures = SwitchStyles.All.Select(s => (s.Id ?? "", SwitchStyles.PictureOf(s.Id))).ToArray();

        private static string SwitchName(string id) => SwitchStyles.All.First(s => (s.Id ?? "") == (id ?? "")).Name;

        /// <param name="part">Null while a new one hangs on the mouse and isn't at a wall.</param>
        private void SwitchChoice(DrawList d, Ui ui, EditorInput i, float x, ref float y, float w, WallPart part)
        {
            bool isNew = _newPart == WallKind.Switch;
            string now = isNew ? _switchStyle : part?.Style;
            float ty = y;
            y += 22f;
            string clicked = Pictures(d, ui, i, x, ref y, w, DoorSide, SwitchPictures, now ?? "", out string over);
            d.Text(x, ty, w, 20f, "Switch: " + SwitchName(over ?? now), 14, over != null ? Accent : Ink);
            y += 3f;
            if (clicked != null && clicked != (now ?? ""))
            {
                string id = clicked == "" ? null : clicked;
                StopTyping();
                if (isNew) _switchStyle = id; // the one on the mouse takes it in the next picture
                else if (_act == Act.None)
                {
                    part.Style = _switchStyle = id;
                    Done();
                }
            }
            if (isNew || part == null) return;
            if (ui.Button(x, y, w, 30f, "All light switches like this", false, true, Align.Middle, 0, 13) && _act == Act.None)
            {
                StopTyping();
                int changed = 0;
                foreach (WallPart other in Map.WallParts.Where(p => p.Kind == WallKind.Switch && p.Style != part.Style)) { other.Style = part.Style; changed++; }
                if (changed > 0) Done();
                Say(changed == 0 ? "They all have this one already" : $"{changed} light switch(es) changed");
            }
            y += 35f;
        }

        // ── Fuse boxes ──────────────────────────────────────────────────────────

        private static readonly (string id, string picture)[] BreakerPictures = BreakerStyles.All.Select(s => (s.Id ?? "", BreakerStyles.PictureOf(s.Id))).ToArray();

        /// <param name="part">Null while a new one hangs on the mouse and isn't at a wall.</param>
        private void BreakerChoice(DrawList d, Ui ui, EditorInput i, float x, ref float y, float w, WallPart part)
        {
            bool isNew = _newPart == WallKind.Breaker;
            string now = BreakerStyles.Get(isNew ? _breakerStyle : part?.Style)?.Id;
            float ty = y;
            y += 22f;
            string clicked = Pictures(d, ui, i, x, ref y, w, DoorSide, BreakerPictures, now ?? "", out string over);
            d.Text(x, ty, w, 20f, "Fuse box: " + BreakerStyles.All.First(s => (s.Id ?? "") == (over ?? now ?? "")).Name, 14, over != null ? Accent : Ink);
            y += 3f;
            if (clicked != null && clicked != (now ?? ""))
            {
                string id = clicked == "" ? null : clicked;
                StopTyping();
                if (isNew) _breakerStyle = id; // the one on the mouse takes it in the next picture
                else if (_act == Act.None)
                {
                    string was = part.Style;
                    part.Style = id;
                    if (Layout.Problem(Map, part) is { } problem) { part.Style = was; Say($"A fuse box this wide {problem}", true); }
                    else { _breakerStyle = id; Done(); }
                }
            }
            if (isNew || part == null) return;
            int all = Map.WallParts.Count(p => p.Kind == WallKind.Breaker);
            d.Text(x, y, w, 20f, all > 1 ? $"There are {all}: each match uses one, by chance." : "With more of them, each match uses one.", 12, Theme.Faint);
            y += 24f;
            if (ui.Button(x, y, w, 30f, "Add another place for it", false, true, Align.Middle, 0, 13, "add") && _act == Act.None) { StopTyping(); HangLike(part); }
            y += 35f;
        }

        private void SetSwitchHeight(WallPart part, float high)
        {
            high = MathF.Round(Math.Clamp(high, Layout.LeastSwitch, Layout.MostSwitch) * 100f) / 100f;
            part.Sill = high == Layout.UsualSwitch ? 0f : high;
            Done();
        }
    }
}
