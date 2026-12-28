using System;
using System.Collections.Generic;

namespace MapMaker.Editor
{
    public enum DrawKind { Fill, Text, Line, Picture, Clip, Unclip, Icon, Shade }
    public enum Align { Left, Middle, Right }

    /// <summary>One thing to draw. "Rgba" is 0xRRGGBBAA. Measured on a screen that is always 1080 high. A line goes from X,Y to W,H and is "Size" thick. A picture has the asset's id in "Text", an icon its name, and a shade "wheel" or "bar", see <see cref="Data.Hues"/>. A fill can have round corners of "Size". Between Clip and Unclip only what is inside that area is seen; no lines there.</summary>
    public readonly record struct DrawOp(DrawKind Kind, float X, float Y, float W, float H, uint Rgba, string Text, int Size, Align Align, bool Bold);

    /// <summary>What the editor wants over the 3D picture this frame. The editor doesn't draw itself, so it can be tested without the game.</summary>
    public sealed class DrawList
    {
        public readonly List<DrawOp> Ops = new();

        public void Fill(float x, float y, float w, float h, uint rgba, int round = 0) { if (w > 0f && h > 0f) Ops.Add(new DrawOp(DrawKind.Fill, x, y, w, h, rgba, null, round, Align.Left, false)); }

        /// <summary>With an edge around it; both without holes, so the edge is drawn first.</summary>
        public void Box(float x, float y, float w, float h, uint rgba, uint edge, int round = Theme.Round, float thick = 1f)
        {
            Fill(x, y, w, h, edge, round);
            Fill(x + thick, y + thick, w - 2f * thick, h - 2f * thick, rgba, Math.Max(0, round - (int)thick));
        }

        /// <summary>One of the icons in Data/ui, in any colour.</summary>
        public void Icon(float x, float y, float size, string name, uint rgba) => Ops.Add(new DrawOp(DrawKind.Icon, x, y, size, size, rgba, name, 0, Align.Left, false));

        /// <summary>The colour wheel or the bar from black to white, with a colour over it.</summary>
        public void Shade(float x, float y, float w, float h, string name, uint rgba) => Ops.Add(new DrawOp(DrawKind.Shade, x, y, w, h, rgba, name, 0, Align.Left, false));

        public void Outline(float x, float y, float w, float h, float thick, uint rgba)
        {
            Fill(x, y, w, thick, rgba);
            Fill(x, y + h - thick, w, thick, rgba);
            Fill(x, y + thick, thick, h - 2f * thick, rgba);
            Fill(x + w - thick, y + thick, thick, h - 2f * thick, rgba);
        }

        public void Text(float x, float y, float w, float h, string text, int size, uint rgba, Align align = Align.Left, bool bold = false) =>
            Ops.Add(new DrawOp(DrawKind.Text, x, y, w, h, rgba, text, size, align, bold));

        /// <summary>The 3D picture of an asset, square.</summary>
        public void Picture(float x, float y, float size, string asset) => Ops.Add(new DrawOp(DrawKind.Picture, x, y, size, size, 0xFFFFFFFF, asset, 0, Align.Left, false));

        /// <summary>Until <see cref="Unclip"/> everything outside this area is cut off. Never two at a time, and no lines in it.</summary>
        public void Clip(float x, float y, float w, float h) => Ops.Add(new DrawOp(DrawKind.Clip, x, y, w, h, 0, null, 0, Align.Left, false));
        public void Unclip() => Ops.Add(new DrawOp(DrawKind.Unclip, 0f, 0f, 0f, 0f, 0, null, 0, Align.Left, false));

        public void Line(float x0, float y0, float x1, float y1, int thick, uint rgba) => Ops.Add(new DrawOp(DrawKind.Line, x0, y0, x1, y1, rgba, null, thick, Align.Left, false));
    }

    /// <summary>What the mouse and keyboard did since the last frame.</summary>
    public struct EditorInput
    {
        /// <summary>Mouse: its place, and how far it was moved (also when it is locked for walking). Y goes down.</summary>
        public float X, Y, MovedX, MovedY, Wheel;
        public bool LeftDown, Left, RightDown, Right, Middle, Shift, Alt;
        /// <summary>Seconds since the last frame.</summary>
        public float Time;
        /// <summary>Held keys, from -1 to 1: W/S, D/A and E/Q.</summary>
        public float Forward, Side, Rise;
        public string Typed;
        /// <summary>"/": the search of the assets. Ctrl + F: search everything.</summary>
        public bool Backspace, Enter, Escape, Undo, Redo, Save, Duplicate, Find, FindAll;
        /// <summary>Up and down through a list, with repeats: -1, 0 or 1 (down).</summary>
        public int Row;
        /// <summary>For text: the Delete key alone, Ctrl (whole words), Home and End, and the arrows with their repeats: -1, 0 or 1.</summary>
        public bool Erase, Ctrl, Home, End;
        public int Caret;
        /// <summary>Ctrl + A, C and X. Ctrl + V brings the text of the clipboard; empty when that isn't text, and null when it wasn't pressed.</summary>
        public bool SelectAll, Copy, Cut;
        public string Paste;
        /// <summary>F1, and N for the names.</summary>
        public bool Help, Names;
        /// <summary>I: once more what the mouse points at. The full stop and the comma: 1 for the next thing of the same type, -1 for the one before it.</summary>
        public bool Pick;
        public int Other;
        /// <summary>G, R, M, T or Delete, F, Q, E, Page up, Page down.</summary>
        public bool Grab, Turn, Mirror, Delete, Focus, TurnLeft, TurnRight, Higher, Lower;
        /// <summary>X, Y or Z: 1 west and east, 2 south and north, 3 up and down; otherwise 0.</summary>
        public int Axis;
        /// <summary>The arrow keys, once per press: -1, 0 or 1 to the right and up on the screen. They move the selected item a centimetre.</summary>
        public int NudgeX, NudgeZ;
        /// <summary>1, 2 or 3 for the cameras; otherwise 0.</summary>
        public int View;
        /// <summary>Home and End: 1 for a floor higher, -1 for a floor lower.</summary>
        public int Floor;
    }
}
