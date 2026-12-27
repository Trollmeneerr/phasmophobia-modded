namespace SmootherMultiplayer
{
    /// <summary>The rule of this mod, without anything of the game, so that it can be tested.</summary>
    public static class Sums
    {
        /// <summary>
        /// Whether the game would put a thing exactly where it already is. Each frame it moves a thing by a part of the distance and
        /// the angle that were left at the last message, so with both 0 nothing changes.
        /// </summary>
        public static bool Rests(float distance, float angle) => distance == 0f && angle == 0f;
    }
}
