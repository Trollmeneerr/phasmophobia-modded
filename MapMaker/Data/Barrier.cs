using System;

namespace MapMaker.Data
{
    /// <summary>The invisible wall: a box of any size that stops players, the ghost or both, and that is only seen in the editor.</summary>
    public static class Barrier
    {
        public const string Players = "players", Ghost = "ghost";
        public const float Least = 0.1f, Longest = 40f, Highest = 6f;
        /// <summary>What it can stop; null is everybody.</summary>
        public static readonly (string id, string name)[] Ways = { (null, "Everybody"), (Players, "Players"), (Ghost, "The ghost") };
        private static readonly float[] Usual = { 2f, 2.6f, 0.2f };

        internal static readonly Asset Asset = new(Catalog.Barrier, "Invisible wall", "Building parts", "", Usual[0], Usual[1], Usual[2], 0f, 0f, 0f, 0f, 0) { Stands = Stands.Floor, Boxes = new[] { Solid.Whole(Usual[0], Usual[1], Usual[2]) } };

        public static bool Is(ItemData item) => item.Asset == Catalog.Barrier;
        /// <summary>Only a box, that isn't seen in a match: an invisible wall or where players hide.</summary>
        public static bool IsBox(ItemData item) => Is(item) || Hideout.Is(item);
        public static bool StopsPlayers(ItemData item) => item.Stops != Ghost;
        public static bool StopsGhost(ItemData item) => item.Stops != Players;

        /// <summary>Its width, height and depth; a new array that may be changed.</summary>
        public static float[] BoxOf(ItemData item) => item.Box != null || Is(item) ? (float[])(item.Box ?? Usual).Clone() : Layout.SizeOf(item) is var (w, h, d) ? new[] { w, h, d } : null;

        public static float[] Sized(float width, float height, float depth)
        {
            static float Part(float value, float most) => float.IsFinite(value) ? Math.Clamp(MathF.Round(value * 100f) / 100f, Least, most) : 1f;
            return new[] { Part(width, Longest), Part(height, Highest), Part(depth, Longest) };
        }
    }
}
