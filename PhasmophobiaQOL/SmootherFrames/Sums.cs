using System;

namespace SmootherFrames
{
    /// <summary>The rules of Smoother Frames, without anything of the game, so that they can be tested.</summary>
    public static class Rules
    {
        /// <summary>In metres. The shadow of something smaller is hardly ever noticed.</summary>
        public const float Small = 0.2f;

        /// <summary>How big something is in its longest direction.</summary>
        public static float Longest(float x, float y, float z) => MathF.Max(x, MathF.Max(y, z));

        /// <summary>Something without a size has no model, or isn't known: that is left alone.</summary>
        public static bool IsSmall(float longest) => longest > 0f && longest < Small;
    }

    /// <summary>How long the work of one frame may take.</summary>
    public readonly struct Budget
    {
        private readonly long _until;
        public Budget(long now, double milliseconds, long ticksPerSecond) => _until = now + (long)(milliseconds / 1000 * ticksPerSecond);
        public bool Left(long now) => now < _until;
    }

    /// <summary>A number of the game that is lowered here. The game may write its own in between, and that one comes back later.</summary>
    public sealed class Lowered
    {
        private const float Same = 0.001f;
        private float _own, _set;

        /// <summary>Whether the game has our number now.</summary>
        public bool On { get; private set; }

        /// <param name="now">What the game has.</param>
        /// <param name="wanted">Null: the game's own. Never higher than that.</param>
        /// <returns>What has to be written, or null when it is right already.</returns>
        public float? Next(float now, float? wanted)
        {
            if (!On || MathF.Abs(now - _set) > Same) _own = now;
            float to = wanted is { } most ? MathF.Min(_own, most) : _own;
            (On, _set) = (to != _own, to);
            return MathF.Abs(to - now) > Same ? to : null;
        }
    }

    /// <summary>The frame times of a while: a fixed number of steps of 0.1 ms, so that adding one costs nothing.</summary>
    public sealed class FrameTimes
    {
        private const int Steps = 2000, PerMillisecond = 10; // the last step has everything from 0.2 s
        private readonly int[] _count = new int[Steps + 1];
        private readonly double[] _sum = new double[Steps + 1];
        private double _all;

        public int Frames { get; private set; }
        public double Average => Frames == 0 ? 0 : _all / Frames;

        public void Add(double milliseconds)
        {
            if (!(milliseconds > 0) || double.IsInfinity(milliseconds)) return;
            int step = (int)Math.Min(milliseconds * PerMillisecond, Steps);
            _count[step]++;
            _sum[step] += milliseconds;
            _all += milliseconds;
            Frames++;
        }

        /// <summary>The average of the slowest frames.</summary>
        /// <param name="part">Which part of all frames: 0.01 is the slowest of each 100.</param>
        public double Slowest(double part)
        {
            if (Frames == 0) return 0;
            int wanted = Math.Clamp((int)Math.Ceiling(Frames * part), 1, Frames), left = wanted;
            double sum = 0;
            for (int step = Steps; step >= 0 && left > 0; step--)
            {
                if (_count[step] == 0) continue;
                int taken = Math.Min(left, _count[step]);
                sum += _sum[step] / _count[step] * taken;
                left -= taken;
            }
            return sum / wanted;
        }

        public void Clear()
        {
            Array.Clear(_count, 0, _count.Length);
            Array.Clear(_sum, 0, _sum.Length);
            (Frames, _all) = (0, 0);
        }
    }
}
