using System;
using System.Collections.Generic;
using System.IO;
using MapMaker.Data;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MapMaker.Editor
{
    /// <summary>Reads the mouse and keyboard for the editor, and draws what it asks for. All of its logic is in <see cref="EditorSession"/>, which doesn't know the game.</summary>
    internal static class EditorWindow
    {
        private static readonly Dictionary<(int size, bool bold, Align align), GUIStyle> Styles = new();
        private static readonly Dictionary<int, GUIStyle> Rounds = new();
        // The engine's own text objects: making one for every text in every picture costs memory again and again.
        private static readonly Dictionary<string, GUIContent> Texts = new(StringComparer.Ordinal);
        private static readonly Dictionary<(string text, int size, bool bold), float> Widths = new();
        private static Font _regular, _bold;
        private static bool _fontsTried;
        private static Material _lines;
        private static string _notice;
        private static float _noticeUntil;

        /// <summary>Shows a message for a while, also in the main menu.</summary>
        public static void Tell(string text) => (_notice, _noticeUntil) = (text, Time.realtimeSinceStartup + 14f);

        public static void DrawNotice()
        {
            if (_notice == null) return;
            if (Time.realtimeSinceStartup > _noticeUntil) { _notice = null; return; }
            var screen = new DrawList();
            float width = Width;
            screen.Fill(width / 2f - 480f, 40f, 960f, 50f, 0x0B0D12F0, 8);
            screen.Text(width / 2f - 480f, 40f, 960f, 50f, _notice, 17, Theme.Text, Align.Middle);
            Paint(screen);
        }

        private static float Width => Screen.width * 1080f / Mathf.Max(1, Screen.height);
        private const float NextTop = 98f, NextHalf = 360f, NextHigh = 40f;

        /// <summary>In the main menu and the lobby: which map comes next, with a cross to go back to the game's own maps.</summary>
        public static void DrawNext(string text)
        {
            var screen = new DrawList();
            float left = Width / 2f - NextHalf, cross = Width / 2f + NextHalf - NextHigh;
            screen.Fill(left, NextTop, 2f * NextHalf, NextHigh, 0x0B0D12E8, 6);
            screen.Text(left + 14f, NextTop, 2f * NextHalf - NextHigh - 20f, NextHigh, text, 16, Theme.Text);
            screen.Fill(cross, NextTop, NextHigh, NextHigh, OverCross ? Theme.BadDeep : Theme.Raised, 6);
            screen.Icon(cross + 11f, NextTop + 11f, 18f, "close", Theme.White);
            Paint(screen);
        }

        /// <summary>The cross of <see cref="DrawNext"/> was clicked in this frame.</summary>
        public static bool CrossClicked => OverCross && Mouse.current.leftButton.wasPressedThisFrame;

        private static bool OverCross
        {
            get
            {
                if (Mouse.current is not { } mouse || !Cursor.visible) return false;
                Vector2 at = mouse.position.ReadValue();
                float scale = Screen.height / 1080f, x = at.x / scale - (Width / 2f + NextHalf - NextHigh), y = (Screen.height - at.y) / scale - NextTop;
                return x >= 0f && x <= NextHigh && y >= 0f && y <= NextHigh;
            }
        }

        // ── Input ───────────────────────────────────────────────────────────────

        /// <param name="numbers">What is typed is wanted too, though the keys keep their meaning.</param>
        internal static EditorInput ReadInput(float scale, bool typing, bool numbers = false)
        {
            var input = new EditorInput { X = -1f, Y = -1f, Typed = "", Time = Mathf.Clamp(Time.unscaledDeltaTime, 0.0001f, 0.25f) }; // loading a map mustn't count as holding a key
            if (Mouse.current is { } mouse)
            {
                Vector2 at = mouse.position.ReadValue();
                input.X = at.x / scale;
                input.Y = (Screen.height - at.y) / scale;
                Vector2 moved = mouse.delta.ReadValue();
                (input.MovedX, input.MovedY) = (moved.x / scale, -moved.y / scale);
                float wheel = mouse.scroll.ReadValue().y; // 1 or 120 per step, depending on the system
                input.Wheel = wheel > 0f ? 1f : wheel < 0f ? -1f : 0f;
                input.LeftDown = mouse.leftButton.wasPressedThisFrame;
                input.Left = mouse.leftButton.isPressed;
                input.RightDown = mouse.rightButton.wasPressedThisFrame;
                input.Right = mouse.rightButton.isPressed;
                input.Middle = mouse.middleButton.isPressed;
            }
            if (Keyboard.current is not { } keys) return input;
            // The right Alt key counts as Ctrl + Alt: with it signs such as @ are typed on many keyboards.
            bool ctrl = keys.ctrlKey.isPressed && !keys.rightAltKey.isPressed, shift = keys.shiftKey.isPressed;
            bool Down(Key key) => keys[key].wasPressedThisFrame;
            (input.Shift, input.Alt) = (shift, keys.altKey.isPressed);
            input.Ctrl = ctrl;
            input.Typed = Game.Typing.Take(keys, shift, typing || numbers);
            if (typing)
            {
                input.Backspace = Game.Typing.Repeats(keys, Key.Backspace);
                input.Erase = Game.Typing.Repeats(keys, Key.Delete);
                input.Caret = Game.Typing.Repeats(keys, Key.RightArrow) ? 1 : Game.Typing.Repeats(keys, Key.LeftArrow) ? -1 : 0;
                (input.Home, input.End) = (Down(Key.Home) || Down(Key.UpArrow), Down(Key.End) || Down(Key.DownArrow));
                input.Row = Game.Typing.Repeats(keys, Key.DownArrow) ? 1 : Game.Typing.Repeats(keys, Key.UpArrow) ? -1 : 0;
            }
            else if (numbers) input.Backspace = Down(Key.Backspace);
            input.Help = Down(Key.F1);
            input.Enter = Down(Key.Enter) || Down(Key.NumpadEnter);
            input.Escape = Down(Key.Escape);
            input.Delete = Down(Key.Delete);
            input.Higher = Down(Key.PageUp);
            input.Lower = Down(Key.PageDown);
            input.Floor = Down(Key.Home) ? 1 : Down(Key.End) ? -1 : 0;
            (input.NudgeX, input.NudgeZ) = ((Down(Key.RightArrow) ? 1 : 0) - (Down(Key.LeftArrow) ? 1 : 0), (Down(Key.UpArrow) ? 1 : 0) - (Down(Key.DownArrow) ? 1 : 0));
            if (ctrl)
            {
                input.Undo = Down(Key.Z) && !shift;
                input.Redo = Down(Key.Y) || Down(Key.Z) && shift;
                input.Save = Down(Key.S);
                input.Duplicate = Down(Key.D);
                input.FindAll = Down(Key.F);
                (input.SelectAll, input.Copy, input.Cut) = (Down(Key.A), Down(Key.C), Down(Key.X));
                if (Down(Key.V)) input.Paste = GUIUtility.systemCopyBuffer ?? "";
                return input;
            }
            float Held(Key plus, Key minus) => (keys[plus].isPressed ? 1f : 0f) - (keys[minus].isPressed ? 1f : 0f);
            (input.Forward, input.Side, input.Rise) = (Held(Key.W, Key.S), Held(Key.D, Key.A), Held(Key.E, Key.Q));
            (input.Grab, input.Turn, input.Focus, input.TurnLeft, input.TurnRight) = (Down(Key.G), Down(Key.R), Down(Key.F), Down(Key.Q), Down(Key.E));
            input.Delete |= Down(Key.T);
            input.Mirror = Down(Key.M);
            input.Names = Down(Key.N);
            input.Axis = Down(Key.X) ? 1 : Down(Key.Y) ? 2 : Down(Key.Z) ? 3 : 0;
            input.Pick = Down(Key.I);
            input.Other = Down(Key.Period) ? 1 : Down(Key.Comma) ? -1 : 0;
            input.Find = Down(Key.Slash) || Down(Key.NumpadDivide);
            input.View = Down(Key.Digit1) ? 1 : Down(Key.Digit2) ? 2 : Down(Key.Digit3) ? 3 : 0;
            return input;
        }

        private static Vector2? _mouseWas;

        /// <summary>Holds the mouse, unseen, while it turns the camera; after that it is back where it was. Only when it changes: every time this is set, the engine calls Windows to place and limit the mouse again.</summary>
        /// <param name="back">Put it back where it was; for walking there is no such place.</param>
        internal static void HoldMouse(bool held, bool back)
        {
            CursorLockMode mode = held ? CursorLockMode.Locked : CursorLockMode.None;
            if (Cursor.lockState != mode)
            {
                if (held) _mouseWas = back && Mouse.current is { } now ? now.position.ReadValue() : null;
                Cursor.lockState = mode;
                if (!held && _mouseWas is { } at && Mouse.current is { } mouse) mouse.WarpCursorPosition(at);
            }
            if (Cursor.visible == held) Cursor.visible = !held;
        }

        // ── Drawing ─────────────────────────────────────────────────────────────

        /// <summary>How many pixels one unit of the editor is. Only the editor has another size than the notices and the list in the lobby.</summary>
        public static float Scale
        {
            get => _scale > 0f ? _scale : Usual;
            set { if (value != _scale) { _scale = value; Widths.Clear(); } }
        }
        private static float _scale;
        private static float Usual => Screen.height / 1080f;

        /// <param name="scale">0: as on a screen of 1080 high.</param>
        internal static void Paint(DrawList screen, float scale = 0f)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!_fontsTried) LoadFonts();
            if (scale <= 0f) scale = Usual;
            Color before = GUI.color;
            uint? color = null;
            float left = 0f, top = 0f; // inside a clip everything is measured from its corner
            bool clipped = false;
            try
            {
                for (int n = 0; n < screen.Ops.Count; n++)
                {
                    DrawOp op = screen.Ops[n];
                    if (op.Kind == DrawKind.Line) { n = Lines(screen.Ops, n, scale) - 1; continue; }
                    // Whole pixels, or thin lines get lost.
                    float x = Mathf.Round(op.X * scale), y = Mathf.Round(op.Y * scale);
                    float w = Mathf.Max(1f, Mathf.Round((op.X + op.W) * scale) - x), h = Mathf.Max(1f, Mathf.Round((op.Y + op.H) * scale) - y);
                    if (op.Kind is DrawKind.Clip or DrawKind.Unclip)
                    {
                        if (clipped) GUI.EndGroup();
                        (clipped, left, top) = (op.Kind == DrawKind.Clip, op.Kind == DrawKind.Clip ? x : 0f, op.Kind == DrawKind.Clip ? y : 0f);
                        if (clipped) GUI.BeginGroup(new Rect(x, y, w, h));
                        continue;
                    }
                    var area = new Rect(x - left, y - top, w, h);
                    if (color != op.Rgba)
                    {
                        color = op.Rgba;
                        GUI.color = new Color32((byte)(op.Rgba >> 24), (byte)(op.Rgba >> 16), (byte)(op.Rgba >> 8), (byte)op.Rgba);
                    }
                    switch (op.Kind)
                    {
                        case DrawKind.Fill:
                            int round = Mathf.Min(Mathf.RoundToInt(op.Size * scale), (int)(Mathf.Min(w, h) / 2f));
                            if (round < 2) GUI.DrawTexture(area, Texture2D.whiteTexture);
                            else Round(round).Draw(area, GUIContent.none, false, false, false, false);
                            break;
                        case DrawKind.Picture:
                            Texture2D picture = World.Pictures.Get(op.Text);
                            if (picture != null) GUI.DrawTexture(area, picture, ScaleMode.StretchToFill, true);
                            break;
                        case DrawKind.Icon:
                            Texture2D icon = World.Pictures.Icon(op.Text);
                            if (icon != null) GUI.DrawTexture(area, icon, ScaleMode.StretchToFill, true);
                            break;
                        case DrawKind.Shade:
                            GUI.DrawTexture(area, Shade(op.Text), ScaleMode.StretchToFill, true);
                            break;
                        case DrawKind.Text:
                            if (!string.IsNullOrEmpty(op.Text)) Style(PixelsOf(op.Size, scale), op.Bold, op.Align).Draw(area, Content(op.Text), false, false, false, false);
                            break;
                    }
                }
            }
            finally { if (clipped) GUI.EndGroup(); GUI.color = before; }
        }

        private static int PixelsOf(int size, float scale) => Mathf.Max(8, Mathf.RoundToInt(size * scale));

        private static GUIContent Content(string text)
        {
            if (Texts.TryGetValue(text, out GUIContent content)) return content;
            if (Texts.Count > 3000) Texts.Clear(); // names of things that were looked at long ago
            return Texts[text] = new GUIContent(text);
        }

        /// <summary>How wide a text is, for the cursor in a text field.</summary>
        private static float Measure(string text, int size, bool bold)
        {
            if (Widths.TryGetValue((text, size, bold), out float wide)) return wide;
            float scale = Scale;
            if (!Styles.TryGetValue((PixelsOf(size, scale), bold, Align.Left), out GUIStyle style)) return Ui.Wide(text, size, bold); // before the first picture
            if (Widths.Count > 2000) Widths.Clear();
            // A space at the end isn't measured, so a letter goes behind it.
            float Of(string t) => style.CalcSize(Content(t)).x;
            wide = text[^1] == ' ' ? Of(text + "|") - Of("|") : Of(text);
            return Widths[(text, size, bold)] = wide / scale;
        }

        private static Texture2D _wheel, _bar;

        /// <summary>Made when somebody first mixes a colour, and then kept: there are only these two.</summary>
        private static Texture2D Shade(string name)
        {
            ref Texture2D made = ref name == "bar" ? ref _bar : ref _wheel;
            if (made != null) return made;
            const int side = 256;
            byte[] from = name == "bar" ? Hues.Bar(side) : Hues.Wheel(side);
            var dots = new Color32[from.Length / 4];
            for (int n = 0; n < dots.Length; n++) dots[n] = new Color32(from[4 * n], from[4 * n + 1], from[4 * n + 2], from[4 * n + 3]);
            made = new Texture2D(side, dots.Length / side, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            made.SetPixels32(dots);
            made.Apply(false, true);
            return made;
        }

        /// <summary>A white block with round corners; the corners keep their size, whatever the block's.</summary>
        private static GUIStyle Round(int radius)
        {
            if (Rounds.TryGetValue(radius, out GUIStyle style) && style.normal.background != null) return style;
            int side = 2 * radius + 2;
            var dots = new Color32[side * side];
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++)
                {
                    float dx = Mathf.Max(0f, Mathf.Max(radius - (x + 0.5f), x + 0.5f - (side - radius))), dy = Mathf.Max(0f, Mathf.Max(radius - (y + 0.5f), y + 0.5f - (side - radius)));
                    dots[y * side + x] = new Color32(255, 255, 255, (byte)(255f * Mathf.Clamp01(radius + 0.5f - Mathf.Sqrt(dx * dx + dy * dy))));
                }
            var corners = new Texture2D(side, side, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            corners.SetPixels32(dots);
            corners.Apply(false, true);
            style = new GUIStyle { border = new RectOffset(radius, radius, radius, radius) };
            style.normal.background = corners;
            return Rounds[radius] = style;
        }

        /// <summary>Inter, from the mod. The engine only reads fonts from a file.</summary>
        private static void LoadFonts()
        {
            _fontsTried = true;
            Ui.Measured = Measure;
            try
            {
                Font Load(string name)
                {
                    string folder = Path.Combine(World.EditorWorld.Folder, "fonts"), file = Path.Combine(folder, name);
                    using Stream from = typeof(EditorWindow).Assembly.GetManifestResourceStream("MapMaker." + name) ?? throw new InvalidOperationException(name + " isn't in the mod");
                    if (!File.Exists(file) || new FileInfo(file).Length != from.Length)
                    {
                        Directory.CreateDirectory(folder);
                        using FileStream to = File.Create(file);
                        from.CopyTo(to);
                    }
                    return new Font(file) { hideFlags = HideFlags.HideAndDontSave };
                }
                (_regular, _bold) = (Load("Inter-Regular.ttf"), Load("Inter-SemiBold.ttf"));
                const string some = "Map Maker 0123";
                float wide = Style(16, false, Align.Left).CalcSize(new GUIContent(some)).x, want = Ui.Wide(some, 16, false);
                bool good = wide > want * 0.8f && wide < want * 1.2f;
                if (!good) (_regular, _bold) = (null, null);
                Core.Log($"CHECK {(good ? "OK " : "BAD")} the editor's letters: a text is {wide:0} wide and should be {want:0}");
            }
            catch (Exception ex)
            {
                (_regular, _bold) = (null, null);
                Core.Fail("CHECK BAD the editor uses the game's usual letters: " + ex.Message);
            }
            Styles.Clear();
        }

        /// <summary>Lines at any angle, which the game's interface can't draw; all that follow each other in one go.</summary>
        /// <returns>The first thing after them.</returns>
        private static int Lines(List<DrawOp> ops, int first, float scale)
        {
            int end = first;
            while (end < ops.Count && ops[end].Kind == DrawKind.Line) end++;
            if (_lines == null) _lines = World.Outline.Flat(Color.white, true);
            if (_lines == null) return end;
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            GL.PushMatrix();
            _lines.SetPass(0);
            GL.LoadPixelMatrix(0f, Screen.width, Screen.height, 0f); // like the interface: from the top left
            GL.Begin(7); // squares
            for (int n = first; n < end; n++)
            {
                DrawOp op = ops[n];
                Color color = new Color32((byte)(op.Rgba >> 24), (byte)(op.Rgba >> 16), (byte)(op.Rgba >> 8), (byte)op.Rgba);
                GL.Color(linear ? color.linear : color);
                var from = new Vector2(op.X, op.Y) * scale;
                var to = new Vector2(op.W, op.H) * scale;
                Vector2 way = (to - from).normalized * (Mathf.Max(1f, op.Size * scale) / 2f), side = new Vector2(-way.y, way.x);
                GL.Vertex3(from.x - side.x, from.y - side.y, 0f);
                GL.Vertex3(from.x + side.x, from.y + side.y, 0f);
                GL.Vertex3(to.x + side.x, to.y + side.y, 0f);
                GL.Vertex3(to.x - side.x, to.y - side.y, 0f);
            }
            GL.End();
            GL.PopMatrix();
            return end;
        }

        private static GUIStyle Style(int size, bool bold, Align align)
        {
            if (Styles.TryGetValue((size, bold, align), out GUIStyle style)) return style;
            Font own = bold ? _bold : _regular;
            style = own == null ? new GUIStyle(GUI.skin.label) { fontStyle = bold ? FontStyle.Bold : FontStyle.Normal } : new GUIStyle { font = own };
            (style.fontSize, style.alignment, style.wordWrap, style.clipping, style.padding, style.richText) = (size,
                align switch { Align.Left => TextAnchor.MiddleLeft, Align.Middle => TextAnchor.MiddleCenter, _ => TextAnchor.MiddleRight }, false, TextClipping.Overflow, new RectOffset(0, 0, 0, 0), false);
            style.normal.textColor = Color.white; // GUI.color gives the real colour
            return Styles[(size, bold, align)] = style;
        }
    }
}
