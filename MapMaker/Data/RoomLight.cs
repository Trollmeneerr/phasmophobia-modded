using System;

namespace MapMaker.Data
{
    /// <summary>The colour of a lamp, for the player to choose.</summary>
    public sealed record LampTint(string Id, string Name, float R, float G, float B);

    /// <summary>What the player chose about the light of a lamp.</summary>
    public readonly record struct Glow(float Bright, string Colour)
    {
        public const float Least = 0.25f, Most = 2.5f;
        public float Times => Bright > 0f ? Bright : 1f;
        public LampTint Tint => RoomLight.Tint(Colour);
    }

    /// <summary>The numbers of the light in a house, taken from the game's own houses (Tools/HOW-LIGHT.md).</summary>
    public static class RoomLight
    {
        /// <summary>The ceiling lamps of Edgefield and Tanglewood.</summary>
        public static readonly (float r, float g, float b) LampColour = (1f, 0.89f, 0.68f);

        // As bright as a screen shows it (sRGB). A real room is about ten times darker, but has windows and street lamps.
        private const float Night = 0.15f;
        /// <summary>The part of that light that is left when the maker of a map doesn't choose; and the most that can be chosen.</summary>
        public const float UsualNight = 0.3f, MostNight = 1.5f;

        /// <summary>How bright a whole map is, all its lamps, the night and the moon together, when its maker doesn't choose. 1 is as until 0.8.0-test5.</summary>
        public const float UsualWhole = 0.5f, LeastWhole = 0.1f, MostWhole = 2f;

        /// <summary>The part of all light in this map, as an amount of light and not as it looks on a screen.</summary>
        public static float Whole(MapData map) => map?.Bright ?? UsualWhole;
        /// <summary>The part of the night's light, with the brightness of the whole map in it.</summary>
        public static float NightLeft(MapData map) => (map?.Night ?? UsualNight) * Whole(map);
        /// <summary>What the player chose for one lamp, with the brightness of the whole map in it.</summary>
        public static Glow Of(MapData map, Glow own) => own with { Bright = own.Times * Whole(map) };

        /// <summary>The first one is the usual one.</summary>
        public static readonly LampTint[] Tints =
        {
            new("warm", "Warm, as in the game", LampColour.r, LampColour.g, LampColour.b), new("white", "White", 1f, 0.98f, 0.94f), new("cold", "Cold", 0.74f, 0.87f, 1f), new("candle", "Candle", 1f, 0.6f, 0.26f),
            new("red", "Red", 1f, 0.12f, 0.07f), new("green", "Green", 0.25f, 1f, 0.32f), new("blue", "Blue", 0.2f, 0.36f, 1f), new("purple", "Purple", 0.62f, 0.24f, 1f), new("pink", "Pink", 1f, 0.42f, 0.68f)
        };
        /// <returns>Null when nothing was chosen, or something unknown.</returns>
        public static LampTint Tint(string id) => string.IsNullOrEmpty(id) ? null : Array.Find(Tints, t => t.Id == id);
        // How grey the moon's colour is made: a red moon may colour the night, not turn everything red.
        private const float Grey = 0.45f;

        /// <summary>The little light that is everywhere at night, blue, red or orange like the moon of today's weather.</summary>
        /// <param name="left">Which part of the light is left, as an amount of light and not as it looks on a screen.</param>
        public static (float r, float g, float b) NightColour(float moonR, float moonG, float moonB, float left = UsualNight)
        {
            float most = MathF.Max(moonR, MathF.Max(moonG, moonB));
            if (!(most > 0.01f && most < 100f)) (moonR, moonG, moonB, most) = (0.55f, 0.68f, 1f, 1f); // no moon: plain night
            // At sunrise the light is stronger than in any night.
            float strength = Night * (1f + 0.5f * Math.Clamp(most - 0.5f, 0f, 0.5f));
            float Part(float c) => Screen(left * Linear(strength * (Grey + (1f - Grey) * Math.Clamp(c / most, 0f, 1f))));
            return (Part(moonR), Part(moonG), Part(moonB));
        }

        /// <summary>From a colour as on the screen to an amount of light.</summary>
        public static float Linear(float screen) => screen <= 0.04045f ? MathF.Max(0f, screen) / 12.92f : MathF.Pow((screen + 0.055f) / 1.055f, 2.4f);

        /// <summary>And back.</summary>
        public static float Screen(float light) => light <= 0.0031308f ? MathF.Max(0f, light) * 12.92f : 1.055f * MathF.Pow(light, 1f / 2.4f) - 0.055f;

        /// <summary>How strong a lamp has to be for its part of the ceiling, and how far it has to reach.</summary>
        /// <param name="width">Of the part of the room this lamp is for.</param>
        public static (float strength, float range) LampFor(float width, float depth)
        {
            float corner = MathF.Sqrt(width * width / 4f + depth * depth / 4f);
            float floor = MathF.Sqrt(corner * corner + Layout.Height * Layout.Height);
            return (Math.Clamp(0.9f + 0.25f * corner, 1.2f, 2f), Math.Clamp(floor * 1.35f, 4.4f, 8.6f));
        }

        /// <summary>Whether someone is in or by the truck, whose light is baked for things that move.</summary>
        /// <param name="was">The last answer, so that it doesn't jump on the edge.</param>
        public static bool ByTruck(TruckPlace truck, float x, float z, bool was) => Surroundings.Away(truck.Lit, x, z) < (was ? 3f : 2f);
    }
}
