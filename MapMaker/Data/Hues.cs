using System;
using System.Globalization;

namespace MapMaker.Data
{
    /// <summary>The maths of the colour wheel: hue around it, from 0 to 1, starting with red at the right; how full the colour is from its middle to its edge; and how bright. Colours are 0xRRGGBB.</summary>
    public static class Hues
    {
        public static int Rgb(float hue, float full, float bright)
        {
            float h = (hue - MathF.Floor(hue)) * 6f;
            float Part(float at)
            {
                float k = (at + h) % 6f;
                return bright - bright * full * MathF.Max(0f, MathF.Min(1f, MathF.Min(k, 4f - k)));
            }
            static int Whole(float v) => (int)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f);
            return Whole(Part(5f)) << 16 | Whole(Part(3f)) << 8 | Whole(Part(1f));
        }

        /// <summary>The other way around. What the colour doesn't say stays: grey has no hue, and black isn't more or less full.</summary>
        public static void Of(int rgb, ref float hue, ref float full, ref float bright)
        {
            float r = (rgb >> 16 & 255) / 255f, g = (rgb >> 8 & 255) / 255f, b = (rgb & 255) / 255f, most = MathF.Max(r, MathF.Max(g, b)), range = most - MathF.Min(r, MathF.Min(g, b));
            bright = most;
            if (most <= 0f) return;
            full = range / most;
            if (range <= 0f) return;
            float h = most == r ? (g - b) / range : most == g ? 2f + (b - r) / range : 4f + (r - g) / range;
            hue = (h < 0f ? h + 6f : h) / 6f;
        }

        /// <summary>What somebody typed: three or six digits, with or without a #. Eight aren't taken: whether the first or the last two are for glass isn't sure.</summary>
        public static bool TryHex(string text, out int rgb)
        {
            rgb = 0;
            ReadOnlySpan<char> digits = text.AsSpan().Trim();
            if (digits.Length > 0 && digits[0] == '#') digits = digits[1..];
            if (digits.Length is not (3 or 6)) return false;
            foreach (char c in digits) if (!Uri.IsHexDigit(c)) return false;
            int typed = int.Parse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            rgb = digits.Length == 6 ? typed : (typed >> 8) * 17 << 16 | (typed >> 4 & 15) * 17 << 8 | (typed & 15) * 17;
            return true;
        }

        /// <summary>The wheel at its brightest, RGBA from the bottom row up; outside it nothing. Another brightness is the same picture with grey over it.</summary>
        public static byte[] Wheel(int side)
        {
            var dots = new byte[side * side * 4];
            float half = side / 2f;
            for (int y = 0, to = 0; y < side; y++)
                for (int x = 0; x < side; x++, to += 4)
                {
                    float dx = x + 0.5f - half, dy = y + 0.5f - half, away = MathF.Sqrt(dx * dx + dy * dy);
                    int rgb = Rgb(MathF.Atan2(dy, dx) / MathF.Tau, MathF.Min(1f, away / half), 1f);
                    (dots[to], dots[to + 1], dots[to + 2], dots[to + 3]) = ((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, (byte)(255f * Math.Clamp(half - away + 0.5f, 0f, 1f)));
                }
            return dots;
        }

        /// <summary>One row from black to white; with a colour over it: how bright that can be.</summary>
        public static byte[] Bar(int wide)
        {
            var dots = new byte[wide * 4];
            for (int x = 0; x < wide; x++) (dots[4 * x], dots[4 * x + 1], dots[4 * x + 2], dots[4 * x + 3]) = ((byte)(255 * x / (wide - 1)), (byte)(255 * x / (wide - 1)), (byte)(255 * x / (wide - 1)), 255);
            return dots;
        }
    }
}
