namespace MapMaker.Editor
{
    /// <summary>
    /// Where the panels are: a setting. Usual: the browser over the full width below the others. Otherwise a panel at the side goes
    /// on to the bottom of the screen, and the browser ends beside it.
    /// </summary>
    public sealed partial class EditorSession
    {
        /// <summary>In the order of <see cref="PanelLayout"/>.</summary>
        private static readonly string[] PanelNames = { "Usual", "Settings full height", "Both full height", "Settings on the left" };

        private bool Swapped => Prefs.Panels == PanelLayout.SettingsLeft;
        private bool TallSettings => Prefs.Panels != PanelLayout.Usual;
        private bool TallTree => Prefs.Panels == PanelLayout.TallBoth;

        private float TreeX => Swapped ? _width - Left : 0f;
        private float SettingsX => Swapped ? 0f : _width - Right;
        private float TreeBottom => TallTree ? High : High - BrowserHeight;
        private float SettingsBottom => TallSettings ? High : High - BrowserHeight;
        /// <summary>The west and east side of the browser.</summary>
        private float BrowserX => Swapped ? Right : TallTree ? Left : 0f;
        private float BrowserEnd => TallSettings && !Swapped ? _width - Right : _width;
        /// <summary>The 3D picture and the bars above and below it.</summary>
        private float ViewX => Swapped ? Right : Left;
        private float ViewWide => _width - Left - Right;

        /// <summary>The small pictures of the ways to put the panels, to choose from.</summary>
        private void PanelChoice(DrawList d, Ui ui, EditorInput i, float x, float y, float w)
        {
            const float gap = 12f, h = 62f;
            float cw = (w - (PanelNames.Length - 1) * gap) / PanelNames.Length;
            for (int n = 0; n < PanelNames.Length; n++)
            {
                float cx = x + n * (cw + gap);
                bool over = ui.Over(cx, y, cw, h + 24f), on = (int)Prefs.Panels == n;
                PanelSample(d, (PanelLayout)n, cx, y, cw, h);
                if (on || over) d.Outline(cx - 3f, y - 3f, cw + 6f, h + 6f, on ? 3f : 2f, on ? Theme.Ice : Theme.Faint);
                d.Text(cx, y + h + 4f, cw, 20f, PanelNames[n], 13, on ? Theme.Text : Ink, Align.Middle);
                if (over && i.LeftDown) Prefs.Panels = (PanelLayout)n;
            }
        }

        private static void PanelSample(DrawList d, PanelLayout panels, float x, float y, float w, float h)
        {
            const float tree = 22f, settings = 30f, low = 20f, line = 1f;
            bool swapped = panels == PanelLayout.SettingsLeft, tall = panels != PanelLayout.Usual, both = panels == PanelLayout.TallBoth;
            float treeX = swapped ? x + w - tree : x, settingsX = swapped ? x : x + w - settings, from = swapped ? x + settings + line : both ? x + tree + line : x, to = tall && !swapped ? x + w - settings - line : x + w;
            d.Fill(x, y, w, h, Theme.Page);
            d.Fill(from, y + h - low + line, to - from, low - line, Theme.Raised);
            for (float cx = from + 4f; cx + 9f < to; cx += 12f) d.Fill(cx, y + h - low + 6f, 9f, 9f, Theme.Faint, 2);
            d.Fill(treeX, y, tree, both ? h : h - low, Theme.Raised);
            for (int n = 0; n < 4; n++) d.Fill(treeX + 4f, y + 6f + n * 8f, n % 3 == 0 ? 10f : 14f, 4f, Theme.Faint);
            d.Fill(settingsX, y, settings, tall ? h : h - low, Theme.Blue);
            for (int n = 0; n < 3; n++) d.Fill(settingsX + 5f, y + 7f + n * 9f, 20f, 4f, Theme.OnBlue);
        }
    }
}
