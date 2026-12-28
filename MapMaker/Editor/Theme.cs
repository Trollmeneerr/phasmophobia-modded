using System;

namespace MapMaker.Editor
{
    /// <summary>All colours of one look of the editor, 0xRRGGBBAA.</summary>
    public sealed record Palette(string Id, string Name)
    {
        /// <summary>From the darkest behind everything to what lies on it: page, panels, text fields, buttons, a button under the mouse, lines and edges.</summary>
        public uint Page { get; init; }
        public uint Surface { get; init; }
        public uint Inset { get; init; }
        public uint Raised { get; init; }
        public uint Over { get; init; }
        public uint Line { get; init; }
        public uint Edge { get; init; }
        /// <summary>Texts: titles, ordinary ones, those that matter less, and what can't be used now.</summary>
        public uint Text { get; init; }
        public uint Body { get; init; }
        public uint Muted { get; init; }
        public uint Faint { get; init; }
        /// <summary>What is on or chosen in lists and buttons, with the ink for texts on it, and what is behind chosen letters.</summary>
        public uint Blue { get; init; }
        public uint BlueOver { get; init; }
        public uint OnBlue { get; init; }
        public uint Select { get; init; }
        /// <summary>The same colour, softly: small blocks and buttons under the mouse, and as a text.</summary>
        public uint Deep { get; init; }
        public uint DeepOver { get; init; }
        public uint DeepEdge { get; init; }
        public uint BlueText { get; init; }
        /// <summary>What is chosen in the 3D picture.</summary>
        public uint Ice { get; init; }
        public uint Good { get; init; }
        public uint Warn { get; init; }
        public uint Bad { get; init; }
        public uint BadDeep { get; init; }
        public uint BadOver { get; init; }
        public uint BadEdge { get; init; }
        public uint BadText { get; init; }
        /// <summary>Behind text over the 3D picture, behind the cards, and behind the world itself.</summary>
        public uint Glass { get; init; }
        public uint Card { get; init; }
        public uint Sky { get; init; }
        /// <summary>East, north and up: for the player Z is up.</summary>
        public uint AxisX { get; init; } = 0xFF5F6DFF;
        public uint AxisY { get; init; } = 0x8BDC00FF;
        public uint AxisZ { get; init; } = 0x4C9FFFFF;
    }

    /// <summary>The colours of the editor as they are now. The player chooses the look in the settings.</summary>
    public static class Theme
    {
        /// <summary>The first one has the colours of the game's truck and menus, the second those of Blender's own default theme. The same names, in the same order, as ModTheme: it is one choice for everything.</summary>
        public static readonly Palette[] All =
        {
            new("phasmophobia", "Phasmophobia")
            {
                Page = 0x0C0D10FF, Surface = 0x181A1AFF, Inset = 0x0C0D10FF, Raised = 0x2A3034FF, Over = 0x353D42FF, Line = 0x2A3034FF, Edge = 0x404B50FF,
                Text = 0xE3FBFFFF, Body = 0xC7E4E9FF, Muted = 0xA0B8BCFF, Faint = 0x6C8085FF,
                Blue = 0xF6B610FF, BlueOver = 0xFFC83DFF, OnBlue = 0x1D1604FF, Select = 0x0F5F7DFF, Deep = 0x1D1604FF, DeepOver = 0x523C04FF, DeepEdge = 0xCA932BFF, BlueText = 0xDDA63AFF, Ice = 0xF6B610FF,
                Good = 0x52CD8AFF, Warn = 0xF2DC7CFF, Bad = 0xF0787AFF, BadDeep = 0x3A1214FF, BadOver = 0x8E2224FF, BadEdge = 0xBC2D2FFF, BadText = 0xFFD5D5FF,
                Glass = 0x0C0D10D0, Card = 0x161D1DFF, Sky = 0x161D1DFF
            },
            new("blender", "Blender")
            {
                Page = 0x1D1D1DFF, Surface = 0x303030FF, Inset = 0x1D1D1DFF, Raised = 0x545454FF, Over = 0x656565FF, Line = 0x3D3D3DFF, Edge = 0x3D3D3DFF,
                Text = 0xFFFFFFFF, Body = 0xE6E6E6FF, Muted = 0xB4B4B4FF, Faint = 0x8C8C8CFF,
                Blue = 0x4772B3FF, BlueOver = 0x4A76B8FF, OnBlue = 0xFFFFFFFF, Select = 0x4772B3FF, Deep = 0x334D80FF, DeepOver = 0x656565FF, DeepEdge = 0x7A7A7AFF, BlueText = 0xA6C6F2FF, Ice = 0xFFA028FF,
                Good = 0x8BDC00FF, Warn = 0xF0C040FF, Bad = 0xFF7480FF, BadDeep = 0x5A2A30FF, BadOver = 0x7A343CFF, BadEdge = 0x8E4048FF, BadText = 0xFFDADCFF,
                Glass = 0x181818D8, Card = 0x282828FF, Sky = 0x3D3D3DFF, AxisX = 0xFF3352FF, AxisY = 0x8BDC00FF, AxisZ = 0x2890FFFF
            },
            new("blue", "Blue")
            {
                Page = 0x040507FF, Surface = 0x0B0D12FF, Inset = 0x050609FF, Raised = 0x161A23FF, Over = 0x1E2430FF, Line = 0x1B202BFF, Edge = 0x2B3242FF,
                Text = 0xFAFAFAFF, Body = 0xD4D4D8FF, Muted = 0xA1A1AAFF, Faint = 0x64708AFF,
                Blue = 0x2563EBFF, BlueOver = 0x326CEDFF, OnBlue = 0xFFFFFFFF, Select = 0x2563EBFF, Deep = 0x0E1A36FF, DeepOver = 0x172A57FF, DeepEdge = 0x223B75FF, BlueText = 0x7DB0FFFF, Ice = 0x1FBDF5FF,
                Good = 0x4ADE80FF, Warn = 0xFBBF24FF, Bad = 0xF87171FF, BadDeep = 0x3A1518FF, BadOver = 0x5A1D22FF, BadEdge = 0x7A2A30FF, BadText = 0xFFC9C9FF,
                Glass = 0x050609C8, Card = 0x232838FF, Sky = 0x293347FF
            }
        };

        private static Palette _now = All[0];
        public static Palette Now => _now;
        /// <summary>By its number in <see cref="All"/>.</summary>
        public static void Use(int number) => _now = All[Math.Clamp(number, 0, All.Length - 1)];

        public static uint Page => _now.Page;
        public static uint Surface => _now.Surface;
        public static uint Inset => _now.Inset;
        public static uint Raised => _now.Raised;
        public static uint Over => _now.Over;
        public static uint Line => _now.Line;
        public static uint Edge => _now.Edge;
        public static uint Text => _now.Text;
        public static uint Body => _now.Body;
        public static uint Muted => _now.Muted;
        public static uint Faint => _now.Faint;
        public static uint Blue => _now.Blue;
        public static uint BlueOver => _now.BlueOver;
        public static uint OnBlue => _now.OnBlue;
        public static uint Select => _now.Select;
        public static uint Deep => _now.Deep;
        public static uint DeepOver => _now.DeepOver;
        public static uint DeepEdge => _now.DeepEdge;
        public static uint BlueText => _now.BlueText;
        public static uint Ice => _now.Ice;
        public static uint Good => _now.Good;
        public static uint Warn => _now.Warn;
        public static uint Bad => _now.Bad;
        public static uint BadDeep => _now.BadDeep;
        public static uint BadOver => _now.BadOver;
        public static uint BadEdge => _now.BadEdge;
        public static uint BadText => _now.BadText;
        public static uint Glass => _now.Glass;
        public static uint Card => _now.Card;
        public static uint AxisX => _now.AxisX;
        public static uint AxisY => _now.AxisY;
        public static uint AxisZ => _now.AxisZ;
        public const uint White = 0xFFFFFFFF;
        public const int Round = 5;

        /// <summary>The same colour, partly see-through.</summary>
        public static uint Fade(uint color, byte left) => color & 0xFFFFFF00u | left;

        /// <summary>How well one colour can be read on another: 1 not at all, 21 black on white. Ordinary text needs 4.5.</summary>
        public static float Contrast(uint a, uint b)
        {
            float x = Light(a), y = Light(b);
            return (MathF.Max(x, y) + 0.05f) / (MathF.Min(x, y) + 0.05f);

            static float Light(uint c) => 0.2126f * One(c >> 24) + 0.7152f * One(c >> 16) + 0.0722f * One(c >> 8);
            static float One(uint c) => (c & 0xFF) / 255f is var v && v <= 0.04045f ? v / 12.92f : MathF.Pow((v + 0.055f) / 1.055f, 2.4f);
        }
    }
}
