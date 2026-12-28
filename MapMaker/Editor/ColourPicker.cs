using System;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// Any colour: a wheel with a bar for how bright it is, a field for its code, and the colours that were mixed before. It opens
    /// under any of the boxes with colours. While a colour is mixed the map has <see cref="Paints.Live"/> in its place, so nothing
    /// is made again until the mouse lets go; that is one step for Undo.
    /// </summary>
    public sealed partial class EditorSession
    {
        private const string HexField = "hex", WheelHold = "colour wheel", BarHold = "colour bar";
        /// <summary>In place of a colour: the walls of the room don't all have the same.</summary>
        private const string Several = "several";
        private const float WheelSide = 148f, MixerWide = 308f, MixerHigh = 212f;

        /// <summary>The box whose wheel is open; 0: none. New: opened in this frame.</summary>
        private int _pickerOf;
        private bool _pickerNew;
        /// <summary>Where the wheel that was just opened ends, to bring it in sight.</summary>
        private float _pickerLow;

        private bool _mixing;
        /// <summary>For Esc: these aren't in the map.</summary>
        private string _wasDoor, _wasPaint;

        // The colour as the wheel shows it, kept apart: grey has no hue, but the wheel stays where it was. "_huesOf" is the colour they are of.
        private float _hue, _full, _bright = 1f;
        private int _huesOf = 0xFFFFFF;

        /// <summary>What it was when the wheel was opened for this thing.</summary>
        private string _oldColour;
        private (int, int, int, bool) _oldOf;

        private string _hexText = "";
        private int _hexOf = -1;
        private float _hexX, _hexY, _hexW, _hexH;

        /// <summary>As it is typed. Only one is kept: that of now.</summary>
        private string HexOf(int rgb)
        {
            if (rgb != _hexOf) (_hexOf, _hexText) = (rgb, "#" + rgb.ToString("X6"));
            return _hexText;
        }

        /// <returns>True when mixing begins: then "now" is the colour that is being mixed. Another colour that was clicked is in "clicked".</returns>
        private bool Mixer(DrawList d, Ui ui, EditorInput i, float x, ref float y, ref string now, ref string clicked)
        {
            if (_pickerNew) (_pickerNew, _pickerLow) = (false, y + MixerHigh);
            var about = (_pickerOf, _selected, _wallSide, _newPart != null);
            if (about != _oldOf) (_oldOf, _oldColour) = (about, now);
            // While something else hangs on the mouse nothing in the map can change.
            bool can = _act == Act.None || _newPart == WallKind.Door, starts = false;
            bool any = Paints.TryRgb(now, out byte r, out byte g, out byte b);
            int rgb = any ? r << 16 | g << 8 | b : 0xFFFFFF;
            if (!_mixing && rgb != _huesOf) { _huesOf = rgb; Hues.Of(rgb, ref _hue, ref _full, ref _bright); }

            // ── The wheel ──
            const float half = WheelSide / 2f;
            float dx = i.X - x - half, dy = y + half - i.Y;
            if (can && !_mixing && dx * dx + dy * dy <= half * half && ui.LeftDownOver(x, y, WheelSide, WheelSide))
            {
                starts = true;
                ui.Hold(WheelHold);
                if (_bright < 0.05f) _bright = 1f; // in the dark all of the wheel is black
            }
            float barY = y + WheelSide + 10f, barX = x + 76f, barW = MixerWide - 76f;
            if (can && !_mixing && !starts && ui.LeftDownOver(barX - 4f, barY - 2f, barW + 8f, 22f)) { starts = true; ui.Hold(BarHold); }
            if (starts) BeginMix();
            if (_mixing && (ui.Holds(WheelHold) || ui.Holds(BarHold)))
            {
                if (ui.Holds(BarHold)) _bright = Math.Clamp((i.X - barX) / barW, 0f, 1f);
                else
                {
                    float away = MathF.Sqrt(dx * dx + dy * dy);
                    _full = away < 4f ? 0f : MathF.Min(1f, away / half); // the middle is easy to hit
                    if (_full > 0f) _hue = MathF.Atan2(dy, dx) / MathF.Tau;
                }
                rgb = Paints.LiveRgb = _huesOf = Hues.Rgb(_hue, _full, _bright);
                any = true;
            }
            uint grey = (uint)MathF.Round(_bright * 255f);
            d.Shade(x, y, WheelSide, WheelSide, "wheel", grey << 24 | grey << 16 | grey << 8 | 0xFFu);
            var (sin, cos) = MathF.SinCos(_hue * MathF.Tau);
            Knob(d, x + half + cos * _full * half, y + half - sin * _full * half, rgb);
            d.Text(x, barY - 3f, 74f, 24f, "Brightness", 13, Ink);
            d.Shade(barX, barY, barW, 18f, "bar", Rgba(Hues.Rgb(_hue, _full, 1f)));
            Knob(d, barX + 7f + _bright * (barW - 14f), barY + 9f, rgb);

            // ── Beside it ──
            float px = x + WheelSide + 14f, pw = MixerWide - WheelSide - 14f, part = pw / 2f;
            d.Text(px, y - 2f, part, 16f, "Before", 12, Dim);
            d.Text(px + part, y - 2f, part, 16f, "Now", 12, Dim);
            Sample(d, _oldColour, px, y + 15f, part);
            Sample(d, any ? now : null, px + part, y + 15f, part, rgb);
            if (_oldColour != Several && ui.LeftDownOver(px, y + 15f, part, 28f)) clicked = _oldColour;

            (_hexX, _hexY, _hexW, _hexH) = (px, y + 49f, pw, 28f);
            TextField(d, ui, HexField, _hexX, _hexY, _hexW, _hexH, any ? HexOf(rgb) : "", "#RRGGBB");
            if (_typing == HexField && (can || _mixing) && Hues.TryHex(_text, out int typed) && (_mixing || !any || typed != rgb))
            {
                if (!_mixing) { BeginMix(); starts = true; }
                if (_huesOf != typed) Hues.Of(typed, ref _hue, ref _full, ref _bright);
                Paints.LiveRgb = _huesOf = typed;
            }

            d.Text(px, y + 80f, pw, 18f, Prefs.Colours.Count == 0 ? "Your colours come here" : "Your colours", 12, Dim);
            for (int n = 0; n < Prefs.Colours.Count; n++)
            {
                string one = Prefs.Colours[n];
                float side = 24f, cx = px + n % 5 * 29f, cy = y + 98f + n / 5 * 27f;
                bool over = ui.Over(cx, cy, side, side);
                Paints.TryRgb(one, out r, out g, out b);
                d.Fill(cx, cy, side, side, Rgba(r << 16 | g << 8 | b));
                if (one == now || over) d.Outline(cx, cy, side, side, one == now ? 3f : 2f, one == now ? Accent : 0xFFFFFFFFu);
                if (over && i.LeftDown) clicked = one;
            }
            d.Text(x, barY + 23f, MixerWide, 20f, "A colour only tints the look: a dark look stays dark.", 12, Theme.Faint);
            y += MixerHigh;
            if (starts) now = Paints.Live;
            return starts;
        }

        /// <summary>A round knob in its colour, to be seen on any other.</summary>
        private static void Knob(DrawList d, float x, float y, int rgb)
        {
            d.Fill(x - 9f, y - 9f, 18f, 18f, 0x000000FFu, 9);
            d.Fill(x - 8f, y - 8f, 16f, 16f, 0xFFFFFFFFu, 8);
            d.Fill(x - 6f, y - 6f, 12f, 12f, Rgba(rgb), 6);
        }

        /// <param name="rgb">Which it is, when that is known; -1: that of the name.</param>
        private static void Sample(DrawList d, string colour, float x, float y, float w, int rgb = -1)
        {
            if (Paints.TryRgb(colour, out byte r, out byte g, out byte b)) { d.Fill(x, y, w, 28f, Rgba(rgb >= 0 ? rgb : r << 16 | g << 8 | b)); return; }
            d.Box(x, y, w, 28f, Theme.Inset, Theme.Edge, 0);
            d.Icon(x + w / 2f - 6f, y + 8f, 12f, "close", Dim);
        }

        private void BeginMix()
        {
            (_wasDoor, _wasPaint) = (_doorTint, _paintTint);
            if (_act == Act.None) Begin(Act.Mix, true);
            _mixing = true;
        }

        /// <summary>At the start of every frame: the mouse let go, or something else was clicked while the code of a colour was typed.</summary>
        private void WatchMixing(Ui ui, in EditorInput i)
        {
            if (_typing == HexField)
            {
                if (i.LeftDown && !(i.X >= _hexX && i.X < _hexX + _hexW && i.Y >= _hexY && i.Y < _hexY + _hexH)) StopTyping();
            }
            else if (_mixing && !ui.Holds(WheelHold) && !ui.Holds(BarHold)) EndMix();
        }

        private void SetHex(string text)
        {
            if (Hues.TryHex(text, out _)) { EndMix(); return; }
            DropMix();
            if (text.Trim() != "") Say($"\"{text}\" isn't a colour. Write it like #C08040", true);
        }

        /// <summary>The colour is right: it goes where <see cref="Paints.Live"/> was.</summary>
        private void EndMix()
        {
            if (!_mixing) return;
            _mixing = false;
            string id = Paints.IdOf((byte)(Paints.LiveRgb >> 16), (byte)(Paints.LiveRgb >> 8), (byte)Paints.LiveRgb);
            PutColour(id);
            Prefs.AddColour(id);
            if (_act != Act.Mix) { Changed(); return; }
            (_act, _start) = (Act.None, null);
            Done();
        }

        /// <summary>Esc: as it was.</summary>
        private void DropMix()
        {
            if (!_mixing) return;
            if (_act == Act.Mix) { Cancel(); return; }
            (_mixing, _doorTint, _paintTint) = (false, _wasDoor, _wasPaint);
            PutColour(_doorTint); // only the new door on the mouse can have it
            Changed();
        }

        private void PutColour(string id)
        {
            OwnWalls.Recolour(Map, Paints.Live, id);
            if (_doorTint == Paints.Live) _doorTint = id;
            if (_paintTint == Paints.Live) _paintTint = id;
        }
    }
}
