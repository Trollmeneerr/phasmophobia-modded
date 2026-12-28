using System;

namespace MapMaker.Data
{
    /// <summary>
    /// How big the pattern of a wall, floor or ceiling is: 1 is as in the game, 2 has everything twice as big. In the map file 0 is
    /// "not chosen": 1, or for one wall and in a closet the size of the room.
    /// </summary>
    public static class TextureSize
    {
        public const float Least = 0.1f, Most = 5f, Step = 0.1f;

        /// <summary>A size that can be, in whole percents; 0 for nonsense.</summary>
        public static float Clean(float size) => float.IsFinite(size) && size > 0f ? MathF.Round(Math.Clamp(size, Least, Most) * 100f) / 100f : 0f;

        /// <summary>For where 0 already is 1, so that the file only has what differs.</summary>
        public static float Whole(float size) => Clean(size) is var clean && clean == 1f ? 0f : clean;

        public static float Of(float chosen) => chosen > 0f ? chosen : 1f;

        /// <summary>A number of steps further, on whole steps: from 125 % up is 130 %.</summary>
        public static float Next(float now, float steps) => Clean(MathF.Max(Least, ((steps > 0f ? MathF.Floor(now / Step + 0.01f) : MathF.Ceiling(now / Step - 0.01f)) + steps) * Step));
    }
}
