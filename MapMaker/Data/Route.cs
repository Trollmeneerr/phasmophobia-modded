using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// Finds ways over the ground around the house, in straight pieces along x and z: with as few corners as possible, and as
    /// wide as they should be wherever there is room for it. Worked out once for each place where something begins.
    /// </summary>
    internal sealed class Route
    {
        private const float Corner = 3f, Narrow = 2.5f; // Corner: metres it is worth; Narrow: times as long
        private static readonly (int x, int z)[] Four = { (0, 1), (1, 0), (0, -1), (-1, 0) };

        private readonly float[] _xs, _zs;
        private readonly byte[] _free; // 0: something stands there, 1: narrow, 2: wide enough
        private readonly float[] _cost;
        private readonly int[] _from;
        private readonly int _n;
        private readonly bool _starts;
        private readonly float _step;

        /// <param name="half">Half as wide as the way should be.</param>
        /// <param name="body">Half as wide as it has to be at least.</param>
        /// <param name="also">Places it has to be able to come to.</param>
        public Route((float x, float z) start, float half, float body, List<Area> solid, Area within, IEnumerable<(float x, float z)> also, float step = 0.5f)
        {
            _step = step;
            var ends = also.Append(start).ToList();
            _xs = Lines(within.X0, within.X1, step, ends.Select(e => e.x));
            _zs = Lines(within.Z0, within.Z1, step, ends.Select(e => e.z));
            _n = _xs.Length;
            _free = new byte[_n * _zs.Length];
            _cost = new float[_free.Length * 4];
            _from = new int[_cost.Length];
            Array.Fill(_free, (byte)2);
            foreach (Area a in solid)
            {
                Mark(a, half - 0.01f, 1);
                Mark(a, body, 0);
            }
            // Against the edge of the garden it can't be wide either.
            for (int j = 0; j < _zs.Length; j++)
                for (int i = 0; i < _n; i++)
                    if (_free[j * _n + i] == 2 && (_xs[i] < within.X0 + half || _xs[i] > within.X1 - half || _zs[j] < within.Z0 + half || _zs[j] > within.Z1 - half)) _free[j * _n + i] = 1;
            Array.Fill(_cost, float.MaxValue);
            Array.Fill(_from, -1);
            int first = At(start);
            _starts = first >= 0 && _free[first] > 0;
            if (_starts) Walk(first);

            void Mark(Area a, float more, byte to)
            {
                int i0 = First(_xs, a.X0 - more), i1 = First(_xs, a.X1 + more - 0.0001f), j0 = First(_zs, a.Z0 - more), j1 = First(_zs, a.Z1 + more - 0.0001f);
                for (int j = j0; j < j1; j++) for (int i = i0; i < i1; i++) if (_free[j * _n + i] > to) _free[j * _n + i] = to;
            }
        }

        private static int First(float[] lines, float above)
        {
            int n = Array.BinarySearch(lines, above);
            return n >= 0 ? n : ~n;
        }

        private static float[] Lines(float from, float to, float step, IEnumerable<float> also)
        {
            var lines = new List<float>(also.Where(v => v > from && v < to));
            int own = lines.Count;
            for (float v = MathF.Ceiling(from / step) * step; v <= to; v += step) if (!lines.Take(own).Any(o => MathF.Abs(o - v) < 0.05f)) lines.Add(v);
            lines.Sort();
            return lines.Distinct().ToArray();
        }

        private int At((float x, float z) p)
        {
            int Nearest(float[] lines, float v) { int n = Math.Clamp(First(lines, v), 0, lines.Length - 1); if (n > 0 && v - lines[n - 1] < lines[n] - v) n--; return MathF.Abs(lines[n] - v) < _step ? n : -1; }
            int i = Nearest(_xs, p.x), j = Nearest(_zs, p.z);
            return i < 0 || j < 0 ? -1 : j * _n + i;
        }

        private void Walk(int first)
        {
            var next = new PriorityQueue<int, float>();
            for (int way = 0; way < 4; way++) { _cost[first * 4 + way] = 0f; next.Enqueue(first * 4 + way, 0f); }
            while (next.TryDequeue(out int now, out float cost))
            {
                if (cost > _cost[now]) continue;
                int place = now / 4, i = place % _n, j = place / _n;
                for (int way = 0; way < 4; way++)
                {
                    int x = i + Four[way].x, z = j + Four[way].z;
                    if (x < 0 || z < 0 || x >= _n || z >= _zs.Length || _free[z * _n + x] is var free && free == 0) continue;
                    float far = MathF.Abs(_xs[x] - _xs[i]) + MathF.Abs(_zs[z] - _zs[j]), then = cost + far * (free == 1 ? Narrow : 1f) + (way == now % 4 ? 0f : Corner);
                    int to = (z * _n + x) * 4 + way;
                    if (then >= _cost[to] - 0.0001f) continue;
                    (_cost[to], _from[to]) = (then, now);
                    next.Enqueue(to, then);
                }
            }
        }

        /// <returns>The corners of the way to a place, from its beginning; null when it can't be reached.</returns>
        public List<(float x, float z)> To((float x, float z) end) => At(end) is >= 0 and var place ? Back(Best(place)) : null;

        /// <summary>To the part of an area that is the nearest.</summary>
        public List<(float x, float z)> To(Area any)
        {
            int best = -1;
            for (int j = First(_zs, any.Z0); j < _zs.Length && _zs[j] <= any.Z1; j++)
                for (int i = First(_xs, any.X0); i < _n && _xs[i] <= any.X1; i++)
                    if (Best(j * _n + i) is var one && _cost[one] < (best < 0 ? float.MaxValue : _cost[best])) best = one;
            return best < 0 ? null : Back(best);
        }

        private int Best(int place)
        {
            int best = place * 4;
            for (int way = 1; way < 4; way++) if (_cost[place * 4 + way] < _cost[best]) best = place * 4 + way;
            return best;
        }

        private List<(float x, float z)> Back(int state)
        {
            if (!_starts || _cost[state] == float.MaxValue) return null;
            var corners = new List<(float x, float z)>();
            int way = -1;
            for (; state >= 0; state = _from[state])
            {
                int place = state / 4;
                (float x, float z) p = (_xs[place % _n], _zs[place / _n]);
                if (_from[state] < 0 || state % 4 != way) corners.Add(p);
                way = state % 4;
            }
            corners.Reverse();
            if (corners.Count == 1) corners.Add(corners[0]);
            return corners;
        }
    }
}
