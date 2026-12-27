using System;

namespace MapMaker.Data
{
    /// <summary>
    /// How big the pictures are that the engine draws for shadows, and what that does to our walls. All lamps share one picture, and a
    /// lamp that shines all around takes six parts of it. The numbers are those of Unity's URP 17; see Tools/HOW-LIGHT.md.
    /// </summary>
    public static class ShadowSize
    {
        /// <summary>The least for a map of ours. The game's lowest setting has 256, for all lamps together.</summary>
        public const int Least = 2048, Most = 4096;
        /// <summary>What a lamp asks for each of its six sides, and the player's flashlight for its one.</summary>
        public const int Asked = 512, Flashlight = 1024;
        /// <summary>
        /// As many pixels as each side needs to keep the light in a room when all lamps are on: worked out for all ready-made houses in
        /// ShadowTests. Then a trace is left here and there, weaker than the night; with twice as many (up to ten lamps on) nothing.
        /// </summary>
        public const int Enough = 128;

        /// <summary>The pixels that one side of a lamp gets, with this many shadows in the shared picture: the engine halves all of them until they fit.</summary>
        public static int Side(int picture, int sides)
        {
            long all = (long)sides * Asked * Asked + (long)Flashlight * Flashlight, fits = (long)picture * picture;
            int parts = 1;
            while (all > fits * parts * parts) parts *= 2;
            return Asked / parts;
        }

        /// <summary>The shared picture for a map with this many shadows.</summary>
        public static int For(int sides) => Side(Least, sides) >= Enough ? Least : Most;

        /// <summary>
        /// How far from a lamp its light starts to come through a wall of 0.2 m that it shines along. The engine pushes each surface
        /// 2.5 pixels back along its own slope, and mixes in the pixels around it.
        /// </summary>
        public static float Holds(int side, float thick = Layout.Half * 2f) => thick / (4f * 2f * MathF.Tan((90f + Wider(side)) / 2f * MathF.PI / 180f) / side);

        /// <summary>Degrees that the engine adds to each side of a lamp with soft shadows, so that they overlap.</summary>
        public static float Wider(int side) => side <= 16 ? 43f : side <= 32 ? 27.9f : side <= 64 ? 12.7f : side <= 128 ? 5.9f : side <= 256 ? 2.88f : side <= 512 ? 1.39f : 0.67f;
    }
}
