using System;
using System.Collections.Generic;

namespace CameraScreens
{
    /// <summary>The sums of Faster Cameras, without anything of the game, so that they can be tested.</summary>
    public static class Turns
    {
        private const double Away = 0.5, AtOnce = 0.1; // seconds

        /// <summary>Whether a step in a list went past one end and came in at the other.</summary>
        public static bool GoesRound(int from, int to, int count) => count > 2 && Math.Abs(to - from) == count - 1;

        /// <summary>
        /// Which screen gets a new picture in this frame: never more than one. A camera that was just switched on goes first and
        /// doesn't wait. Then, when it is time for a picture, the screen with the oldest one.
        /// </summary>
        /// <returns>Its place in the list, or -1 when every screen keeps its picture.</returns>
        public static int Choose(IReadOnlyList<Turn> all, double now, bool due)
        {
            int best = -1;
            bool bestIsNew = false;
            for (int n = 0; n < all.Count; n++)
            {
                Turn turn = all[n];
                if (!turn.Live) continue;
                if (now - turn.Seen > Away) turn.Shows = 0;
                turn.Seen = now;
                bool isNew = turn.Camera != turn.Shows && now - turn.DrawnAt >= AtOnce;
                if (!isNew && (!due || bestIsNew)) continue;
                if (best < 0 || isNew && !bestIsNew || turn.DrawnAt < all[best].DrawnAt) (best, bestIsNew) = (n, isNew);
            }
            if (best < 0) return -1;
            (all[best].Shows, all[best].DrawnAt) = (all[best].Camera, now);
            return best;
        }
    }

    /// <summary>One camera screen.</summary>
    public class Turn
    {
        /// <summary>Whether a camera is on for it in this frame, and which one: any number that isn't 0.</summary>
        public bool Live;
        public long Camera;
        internal long Shows;
        internal double Seen = double.MinValue, DrawnAt = double.MinValue;
    }

    /// <summary>
    /// How often all screens together get a new picture. It measures how much longer the frames with a picture take than those
    /// without, and waits so long that the pictures never take more than their part of the time.
    /// </summary>
    public sealed class TimeLimit
    {
        // A picture is also paid for in the frames after it, because the graphics card runs behind.
        private const int With = 3, Without = 5, Samples = 3;
        private const double MeasureEvery = 1, Longest = 0.5; // seconds

        private readonly double[] _quiet = new double[Without], _costs = new double[Samples], _sorted = new double[Without];
        private int _since = With + Without, _measured;
        private bool _measuring;
        private double _sum, _next = double.MinValue, _measureAt = double.MinValue;

        /// <summary>What one picture costs, in milliseconds. 0 until it is known.</summary>
        public double Cost { get; private set; }

        /// <summary>Each frame, with how long the one before it took.</summary>
        public void Frame(double milliseconds)
        {
            if (_since >= With + Without) return;
            if (_since < With) _sum += milliseconds;
            else _quiet[_since - With] = milliseconds;
            _since++;
            if (_since < With + Without || !_measuring) return;
            _measuring = false;
            _costs[_measured++ % Samples] = Math.Max(0, _sum - With * Middle(_quiet, Without));
            Cost = Middle(_costs, Math.Min(_measured, Samples)); // so one hitch says nothing
        }

        /// <summary>Whether it is time for a new picture. Once per second it waits a few frames longer, to measure.</summary>
        public bool Due(double now) => now >= _next && !_measuring;

        /// <summary>Seconds between two pictures.</summary>
        /// <param name="perSecond">The most pictures per second.</param>
        /// <param name="percent">The most time that they may take, or 0 for no limit.</param>
        public double Every(double perSecond, double percent) =>
            Math.Max(1 / perSecond, percent <= 0 ? 0 : Math.Min(Longest, Cost / 10 / percent)); // ms / 1000 / (percent / 100)

        public void Drawn(double now, double perSecond, double percent)
        {
            double every = Every(perSecond, percent);
            // From when it should have been, so that the pace is right on average; but it doesn't catch up after a hitch.
            _next = _next + every > now ? _next + every : now + every;
            (_since, _sum) = (0, 0);
            if (_measuring || now < _measureAt) return;
            _measuring = true;
            _measureAt = now + MeasureEvery;
        }

        /// <summary>Another map: what was measured doesn't hold there.</summary>
        public void Forget() => (_since, _measured, _measuring, _next, _measureAt, Cost) = (With + Without, 0, false, double.MinValue, double.MinValue, 0);

        private double Middle(double[] of, int count)
        {
            Array.Copy(of, _sorted, count);
            Array.Sort(_sorted, 0, count);
            return _sorted[(count - 1) / 2];
        }
    }
}
