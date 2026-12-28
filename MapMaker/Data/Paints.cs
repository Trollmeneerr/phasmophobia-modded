using System;
using System.Globalization;

namespace MapMaker.Data
{
    /// <summary>
    /// The colours that can be laid over a wall, floor, ceiling, door or thing: one of these by its name, or any other as "#RRGGBB".
    /// A colour only tints the picture that is there.
    /// </summary>
    public static class Paints
    {
        public static readonly (string Id, string Name, byte R, byte G, byte B)[] All =
        {
            ("white", "White", 255, 255, 255), ("cream", "Cream", 240, 225, 190), ("grey", "Grey", 150, 150, 150), ("black", "Black", 55, 55, 55),
            ("red", "Red", 190, 60, 55), ("orange", "Orange", 220, 130, 55), ("yellow", "Yellow", 225, 195, 80), ("green", "Green", 95, 145, 90),
            ("teal", "Teal", 70, 140, 145), ("blue", "Blue", 75, 110, 175), ("purple", "Purple", 125, 90, 160), ("pink", "Pink", 215, 140, 160),
            ("brown", "Brown", 130, 90, 60), ("beige", "Beige", 200, 175, 140)
        };

        /// <summary>For drawings: a colour with another one over it.</summary>
        public static int Over(int rgb, string id)
        {
            if (!TryRgb(id, out byte r, out byte g, out byte b)) return rgb;
            return (rgb >> 16 & 255) * r / 255 << 16 | (rgb >> 8 & 255) * g / 255 << 8 | (rgb & 255) * b / 255;
        }

        /// <summary>For one wall of a room with a colour: that wall has none.</summary>
        public const string None = "none";

        /// <summary>The colour that is being mixed: it changes in every picture, so all that has it shares one material. Only while the mouse holds the wheel; never in a file.</summary>
        public const string Live = "~";
        /// <summary>What that one is now, 0xRRGGBB.</summary>
        public static int LiveRgb { get; set; }

        /// <summary>Not one of the fixed colours, so older versions don't know it.</summary>
        public static bool IsOwn(string id) => id is { Length: > 0 } && id[0] == '#';

        /// <summary>False for no colour, and for what isn't one.</summary>
        public static bool TryRgb(string id, out byte r, out byte g, out byte b)
        {
            (r, g, b) = (0, 0, 0);
            if (id == null) return false;
            if (id == Live) { (r, g, b) = ((byte)(LiveRgb >> 16), (byte)(LiveRgb >> 8), (byte)LiveRgb); return true; }
            foreach (var (name, _, red, green, blue) in All) if (name == id) { (r, g, b) = (red, green, blue); return true; }
            if (id.Length != 7 || id[0] != '#' || !int.TryParse(id.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out int rgb)) return false;
            (r, g, b) = ((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            return true;
        }

        /// <summary>As it is saved. A fixed colour goes by its name, so that older versions can open the map.</summary>
        public static string IdOf(byte r, byte g, byte b)
        {
            foreach (var (name, _, red, green, blue) in All) if ((red, green, blue) == (r, g, b)) return name;
            return FormattableString.Invariant($"#{r:X2}{g:X2}{b:X2}");
        }

        /// <summary>Null when it isn't a colour.</summary>
        public static string Clean(string id) => id != Live && TryRgb(id, out byte r, out byte g, out byte b) ? IdOf(r, g, b) : null;
    }
}
