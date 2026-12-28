using System;
using System.IO;

namespace MapMaker.Editor
{
    /// <summary>The settings of the editor: its look, where its panels are, how big the cards of the browser are, and how big everything is.</summary>
    public sealed partial class EditorSession
    {
        /// <summary>The top bar and the panels need at least this much room, of a screen that is <see cref="High"/> high.</summary>
        private const float LeastWide = 1152f;
        private Prefs _prefs;
        internal Prefs Prefs => _prefs ??= new Prefs(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_maps.Folder)), "editor.txt"));

        private float _aspect = 16f / 9f, _width = 1920f;
        /// <summary>How much wider than high the screen is; the window sets it.</summary>
        public float Aspect { get => _aspect; set => _aspect = value > 0.1f && float.IsFinite(value) ? value : 16f / 9f; }
        /// <summary>The biggest size at which everything still fits on this screen, in percent.</summary>
        private int MostSize => Math.Clamp((int)(_aspect * 1080f / LeastWide * 20f) * 5, 100, Prefs.MostSize);
        /// <summary>How high the screen is in the units that everything is measured in: 1080 at the usual size, less when all of it is bigger.</summary>
        public float High => 108000f / Math.Min(Prefs.Size, MostSize);

        /// <summary>On a narrow screen, or when everything is big, the panels need less.</summary>
        private bool Tight => _width < 1400f;

        // While a slider is held only its number changes: the dialog itself would move away under the mouse.
        private int _sizeTo = -1;
        private bool _justOpened; // by the click that is still going on

        private void OpenSettings()
        {
            StopTyping();
            Cancel();
            (_dialog, _sizeTo, _justOpened) = (Dialog.Settings, -1, true);
        }

        private void SettingsDialog(DrawList d, Ui ui, EditorInput i, float width)
        {
            const float w = 680f, h = 700f, pad = 32f;
            float x = MathF.Round((width - w) / 2f), y = MathF.Round((High - h) / 2f), wide = w - 2f * pad;
            d.Fill(0f, 0f, width, High, 0x000000A0);
            d.Box(x, y, w, h, Theme.Surface, Theme.Edge, 12);
            d.Icon(x + pad, y + 25f, 24f, "system", Theme.BlueText);
            d.Text(x + pad + 34f, y + 20f, 300f, 34f, "Settings", 22, Theme.Text, Align.Left, true);
            bool close = ui.Button(x + w - pad - 92f, y + 20f, 92f, 34f, "Close", false, true, Align.Middle, 0, 14, "close");

            float ty = y + 78f;
            d.Text(x + pad, ty, wide, 22f, "Colours", 14, Theme.Text, Align.Left, true);
            ty += 30f;
            float cw = (wide - 2f * 12f) / 3f;
            for (int n = 0; n < Theme.All.Length; n++)
            {
                float cx = x + pad + n * (cw + 12f);
                Sample(d, Theme.All[n], cx, ty, cw, 116f);
                bool over = ui.Over(cx, ty, cw, 116f), on = Prefs.Theme == n;
                if (on || over) d.Outline(cx - 3f, ty - 3f, cw + 6f, 122f, on ? 3f : 2f, on ? Theme.Ice : Theme.Faint);
                if (over && i.LeftDown) Prefs.Theme = n;
            }
            ty += 130f;

            d.Text(x + pad, ty, wide, 22f, "Places of the panels", 14, Theme.Text, Align.Left, true);
            ty += 30f;
            PanelChoice(d, ui, i, x + pad, ty, wide);
            ty += 100f;

            d.Text(x + pad, ty, wide, 22f, "Tool bar", 14, Theme.Text, Align.Left, true);
            ty += 28f;
            float half = (wide - 8f) / 2f;
            if (ui.Button(x + pad, ty, half, 30f, "New: with menus", !Prefs.ManyButtons, true, Align.Middle, 0, 13)) Prefs.ManyButtons = false;
            if (ui.Button(x + pad + half + 8f, ty, half, 30f, "Old: all buttons separate", Prefs.ManyButtons, true, Align.Middle, 0, 13)) Prefs.ManyButtons = true;
            ty += 42f;

            d.Text(x + pad, ty, wide, 22f, "Pictures in the asset browser", 14, Theme.Text, Align.Left, true);
            ty += 28f;
            int cards = ui.Slider("cards", x + pad, ty, wide - 84f, Prefs.Cards, Prefs.LeastCards, Prefs.MostCards, 10);
            d.Text(x + w - pad - 70f, ty, 70f, 24f, $"{cards} %", 15, Theme.Text, Align.Right);
            Prefs.Cards = cards;
            ty += 46f;

            d.Text(x + pad, ty, wide, 22f, "Size of everything", 14, Theme.Text, Align.Left, true);
            ty += 28f;
            int most = MostSize, now = Math.Min(Prefs.Size, most);
            int size = ui.Slider("size", x + pad, ty, wide - 84f, _sizeTo >= 0 ? _sizeTo : now, Prefs.LeastSize, most, 5);
            if (ui.Holds("size")) _sizeTo = size;
            d.Text(x + w - pad - 70f, ty, 70f, 24f, $"{size} %", 15, Theme.Text, Align.Right);
            ty += 32f;
            d.Text(x + pad, ty, wide, 20f, _sizeTo >= 0 ? "Let go to see it" : most < Prefs.MostSize ? $"More than {most} % doesn't fit on this screen." : "", 13, Theme.Muted);
            if (_sizeTo >= 0 && !ui.Holds("size")) (Prefs.Size, _sizeTo) = (_sizeTo, -1);

            if (ui.Button(x + pad, y + h - 60f, 170f, 34f, "Back to usual", false, Prefs.Theme != 0 || Prefs.Cards != 100 || Prefs.Size != 100 || Prefs.Panels != PanelLayout.Usual || Prefs.ManyButtons, Align.Middle, 0, 14, "undo")) (Prefs.Theme, Prefs.Cards, Prefs.Size, Prefs.Panels, Prefs.ManyButtons) = (0, 100, 100, PanelLayout.Usual, false);
            if (close || i.Escape || i.LeftDown && !_justOpened && !ui.Holds("size") && !ui.Holds("cards") && !ui.Over(x, y, w, h)) _dialog = Dialog.None;
            _justOpened = false;
        }

        /// <summary>A small picture of the editor in these colours.</summary>
        private static void Sample(DrawList d, Palette p, float x, float y, float w, float h)
        {
            d.Fill(x, y, w, h, p.Page);
            d.Fill(x, y, w, 12f, p.Surface);
            d.Fill(x + 4f, y + 3f, 16f, 6f, p.Raised, 2);
            d.Fill(x + 23f, y + 3f, 16f, 6f, p.Raised, 2);
            d.Fill(x + w / 2f - 14f, y + 3f, 28f, 6f, p.Blue, 2);
            d.Fill(x, y + 13f, 38f, h - 45f, p.Surface);
            for (int n = 0; n < 5; n++) d.Fill(x + 4f, y + 18f + n * 10f, n == 2 ? 30f : 24f, 7f, n == 2 ? p.Blue : p.Line, 2);
            d.Fill(x + 39f, y + 13f, w - 86f, h - 45f, p.Sky);
            float mx = x + 39f + (w - 86f) / 2f, my = y + 13f + (h - 45f) / 2f;
            d.Outline(mx - 17f, my - 12f, 34f, 24f, 2f, p.Ice);
            d.Fill(mx - 12f, my - 7f, 24f, 14f, p.Faint);
            d.Fill(x + w - 46f, y + 13f, 46f, h - 45f, p.Surface);
            d.Fill(x + w - 41f, y + 18f, 36f, 8f, p.Raised, 2);
            d.Fill(x + w - 41f, y + 30f, 17f, 8f, p.Inset);
            d.Fill(x + w - 22f, y + 30f, 17f, 8f, p.Inset);
            d.Text(x + 10f, y + h - 32f, w - 20f, 32f, p.Name, 14, p.Text, Align.Left, true);
        }
    }
}
