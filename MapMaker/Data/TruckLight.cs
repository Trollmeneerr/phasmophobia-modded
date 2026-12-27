using System;

namespace MapMaker.Data
{
    /// <summary>
    /// The sums with the light of the truck's light probes. A probe is 27 numbers, nine for red, then green, then blue: the
    /// light from all sides, and how it differs per side. They are amounts of light, not colours of a screen.
    /// </summary>
    public static class TruckLight
    {
        public const int Numbers = 27, PerColour = 9;
        /// <summary>What a shader takes: seven times four numbers.</summary>
        public const int ForShader = 28;

        /// <summary>One probe with the average of all.</summary>
        public static float[] Middle(ReadOnlySpan<float> probes)
        {
            var middle = new float[Numbers];
            int count = probes.Length / Numbers;
            for (int n = 0; count > 0 && n < Numbers; n++)
            {
                double sum = 0;
                for (int p = 0; p < count; p++) sum += probes[p * Numbers + n];
                middle[n] = (float)(sum / count);
            }
            return middle;
        }

        /// <summary>The same light from all sides.</summary>
        public static float[] Even(float r, float g, float b)
        {
            var probe = new float[Numbers];
            (probe[0], probe[PerColour], probe[2 * PerColour]) = (r, g, b);
            return probe;
        }

        /// <summary>Every probe the same.</summary>
        public static void Fill(Span<float> probes, ReadOnlySpan<float> with)
        {
            for (int p = 0; p + Numbers <= probes.Length; p += Numbers) with.CopyTo(probes[p..]);
        }

        /// <summary>Whether every probe has the same light from all sides. The truck's own never do; those are ours, for the night.</summary>
        public static bool IsEven(ReadOnlySpan<float> probes)
        {
            for (int n = 0; n < probes.Length; n++)
                if (probes[n] != (n % PerColour == 0 ? probes[n % Numbers] : 0f)) return false;
            return true;
        }

        /// <summary>The average amount of light, all colours together.</summary>
        public static float Brightness(ReadOnlySpan<float> probes)
        {
            float[] middle = Middle(probes);
            return (middle[0] + middle[PerColour] + middle[2 * PerColour]) / 3f;
        }

        /// <summary>
        /// A probe the way Unity's shaders take it: unity_SHAr, SHAg, SHAb, SHBr, SHBg, SHBb and SHC, four numbers each. The nine
        /// numbers of a colour belong to 1, y, z, x, xy, yz, 3zz-1, xz and xx-yy of the way a surface looks.
        /// </summary>
        public static float[] Shader(ReadOnlySpan<float> probe)
        {
            var to = new float[ForShader];
            for (int colour = 0; colour < 3; colour++)
            {
                ReadOnlySpan<float> c = probe.Slice(colour * PerColour, PerColour);
                int a = colour * 4, b = 12 + a;
                (to[a], to[a + 1], to[a + 2], to[a + 3]) = (c[3], c[1], c[2], c[0] - c[6]);
                (to[b], to[b + 1], to[b + 2], to[b + 3]) = (c[4], c[5], 3f * c[6], c[7]);
                to[24 + colour] = c[8];
            }
            to[27] = 1f;
            return to;
        }

        /// <summary>Whether the game's own probes have to be put back at the end of a match: when ours are in them, and they still exist.
        /// They can outlive the level, and then the next match would take our night for the light of the truck.</summary>
        public static bool PutBack(bool known, bool ours, bool alive) => known && ours && alive;
    }
}
