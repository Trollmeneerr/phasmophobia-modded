namespace RealisticSound
{
    /// <summary>What makes a sound. The ghost's own are kept clearer than the rest.</summary>
    internal enum Kind { Other, Ghost, Footstep }

    /// <summary>Which sounds go first when there are too many. Without Unity, so it can be tested.</summary>
    internal static class Slots
    {
        public const int MostPlaced = 8, StaysPlaced = 11; // of the first ones
        private const float Nearer = 1.5f; // so many metres before a sound takes the place of another, or two would keep swapping

        /// <summary>The ghost's sounds, and then the nearest.</summary>
        public static int Compare(bool ghost, float away, bool otherGhost, float otherAway) =>
            ghost != otherGhost ? (ghost ? -1 : 1) : away.CompareTo(otherAway);

        /// <summary>Whether a new sound takes the place of the last one. The ghost never makes room for something else.</summary>
        public static bool TakesPlace(bool ghost, float away, bool lastGhost, float lastAway) =>
            ghost != lastGhost ? ghost : lastAway > away + Nearer;

        /// <summary>Where a new sound starts, until all are sorted again.</summary>
        public static int FirstRank(bool ghost, int followed) => ghost ? 0 : followed;

        /// <summary>Whether this mod may choose from which side a sound comes.</summary>
        public static bool Places(int rank, bool placed) => rank < (placed ? StaysPlaced : MostPlaced);
    }
}
