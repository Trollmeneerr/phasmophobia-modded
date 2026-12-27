using System;
using System.Collections.Generic;

namespace CameraScreens
{
    /// <summary>The sums of Faster Cameras, without anything of the game, so that they can be tested.</summary>
    public static class Turns
    {
        public const int LeastPercent = 10, Whole = 100;

        /// <summary>A smaller picture with exactly the same shape, because the game's cameras take their view from it.</summary>
        public static (int width, int height) Smaller(int width, int height, int percent)
        {
            if (width <= 0 || height <= 0 || percent >= Whole) return (width, height);
            int steps = Shared(width, height);
            int left = Math.Max(1, (int)Math.Round(steps * Math.Max(percent, LeastPercent) / 100.0, MidpointRounding.AwayFromZero));
            return (width / steps * left, height / steps * left);
        }

        /// <summary>Whether a step in a list went past one end and came in at the other.</summary>
        public static bool GoesRound(int from, int to, int count) => count > 2 && Math.Abs(to - from) == count - 1;

        private static int Shared(int a, int b)
        {
            while (b != 0) (a, b) = (b, a % b);
            return a;
        }

        /// <summary>Which screen gets a new picture in this frame: never more than one. A camera that was just switched on goes
        /// first, then the one that is late the longest.</summary>
        /// <returns>Its place in the list, or -1 when every screen can keep its picture.</returns>
        public static int Choose(IReadOnlyList<Turn> all, double now, double seconds)
        {
            int best = -1;
            for (int n = 0; n < all.Count; n++)
            {
                Turn turn = all[n];
                if (!turn.Live)
                {
                    turn.Shows = 0;
                    continue;
                }
                if (turn.Camera != turn.Shows) turn.Next = double.MinValue;
                turn.Shows = turn.Camera;
                if (turn.Next <= now && (best < 0 || turn.Next < all[best].Next)) best = n;
            }
            if (best < 0) return -1;
            Turn drawn = all[best];
            // From when it should have been, so that the pace is right on average; but it doesn't catch up after a hitch.
            drawn.Next = drawn.Next + seconds > now ? drawn.Next + seconds : now + seconds;
            return best;
        }
    }

    /// <summary>When a camera screen is due.</summary>
    public class Turn
    {
        /// <summary>Whether a camera is on for it in this frame, and which one: any number that isn't 0.</summary>
        public bool Live;
        public long Camera;
        internal long Shows;
        internal double Next = double.MinValue;
    }
}
