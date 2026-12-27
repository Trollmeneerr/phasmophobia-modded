using UnityEngine;

namespace ModShared
{
    /// <summary>
    /// A short message on the screen in the chosen theme. Only for mods that draw something themselves:
    /// <c>&lt;Compile Include="$(SharedDir)Screen\*.cs" LinkBase="Shared" /&gt;</c>
    /// </summary>
    internal static class ThemedMessage
    {
        private static GUIStyle _style;
        private static string _theme;
        private static Color _back, _edge, _text;

        /// <summary>Only from OnGUI. In the middle of the screen's width, as wide as the text needs.</summary>
        /// <param name="up">From the bottom of the screen to the top of the message.</param>
        public static void Draw(string text, float up, float least)
        {
            if (Event.current.type != EventType.Repaint) return;
            _style ??= new GUIStyle(GUI.skin.label) { fontSize = 20, alignment = TextAnchor.MiddleCenter, wordWrap = false };
            string theme = ModTheme.Id;
            if (theme != _theme)
            {
                _theme = theme;
                (int back, int edge, int ink) = ModTheme.Message;
                (_back, _edge, _text) = (Rgb(back), Rgb(edge), Rgb(ink));
            }
            float width = Mathf.Max(least, _style.CalcSize(new GUIContent(text)).x + 40f);
            var box = new Rect(Mathf.Round((Screen.width - width) / 2f), Screen.height - up, width, 40f);
            Color before = GUI.color;
            GUI.color = _back;
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = _edge;
            GUI.DrawTexture(new Rect(box.x, box.y, 3f, box.height), Texture2D.whiteTexture);
            GUI.color = _text; // the label itself is white
            GUI.Label(box, text, _style);
            GUI.color = before;
        }

        private static Color Rgb(int c) => new((c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f, (c & 255) / 255f, 1f);
    }
}
