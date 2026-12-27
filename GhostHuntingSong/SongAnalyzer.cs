using System;
using System.Collections.Generic;

namespace GhostHuntingSong
{
    /// <summary>Measures how loud a song is and finds the beats the lights flash on.</summary>
    public sealed class SongAnalyzer
    {
        /// <summary>
        /// At least this many seconds between two flashes. More than three flashes per second, red ones most of all,
        /// can cause epileptic seizures. Don't lower this.
        /// </summary>
        public const float MinGap = 0.4f;

        private const int BlockFrames = 1024;
        private const float TypicalLoudness = 0.28f;

        private readonly int _channels;
        private readonly float _blockTime, _bassFilter;
        private readonly List<float> _levels = new(), _bassLevels = new();
        private float _low1, _low2;

        public SongAnalyzer(int frequency, int channels)
        {
            _channels = channels;
            _blockTime = (float)BlockFrames / frequency;
            _bassFilter = 1f - (float)Math.Exp(-2 * Math.PI * 150 / frequency);
        }

        /// <summary>Adds the next samples. The number of frames has to be a multiple of 1024.</summary>
        public void Add(float[] samples)
        {
            int blockSize = BlockFrames * _channels;
            for (int start = 0; start + blockSize <= samples.Length; start += blockSize)
            {
                double power = 0, bass = 0;
                for (int i = start; i < start + blockSize; i += _channels)
                {
                    float mono = 0;
                    for (int c = 0; c < _channels; c++)
                    {
                        float sample = samples[i + c];
                        mono += sample;
                        power += sample * sample;
                    }
                    _low1 += (mono / _channels - _low1) * _bassFilter;
                    _low2 += (_low1 - _low2) * _bassFilter;
                    bass += _low2 * _low2;
                }
                _levels.Add((float)Math.Sqrt(power / blockSize));
                _bassLevels.Add((float)Math.Sqrt(bass / BlockFrames));
            }
        }

        /// <summary>The average level (RMS). Parts below -40 dB don't count, like with the cassette tapes.</summary>
        public float Loudness
        {
            get
            {
                double sum = 0;
                int count = 0;
                foreach (float level in _levels)
                {
                    if (level < 0.01f) continue;
                    sum += level * level;
                    count++;
                }
                return count > 0 ? (float)Math.Sqrt(sum / count) : TypicalLoudness;
            }
        }

        /// <summary>The moments, in seconds, where the sound and mostly the bass suddenly gets louder.</summary>
        public float[] FindBeats()
        {
            int count = _levels.Count;
            var rise = new float[count];
            var sums = new double[count + 1];
            for (int i = 0; i < count; i++)
            {
                if (i > 0) rise[i] = Math.Max(0f, _bassLevels[i] - _bassLevels[i - 1]) + 0.5f * Math.Max(0f, _levels[i] - _levels[i - 1]);
                sums[i + 1] = sums[i] + rise[i];
            }

            int second = (int)(1f / _blockTime);
            var beats = new List<int>();
            for (int i = 1; i < count; i++)
            {
                int from = Math.Max(0, i - second), to = Math.Min(count, i + second);
                if (rise[i] < 0.005f || rise[i] < 1.8 * (sums[to] - sums[from]) / (to - from) || !IsPeak(rise, i)) continue;
                if (beats.Count == 0 || (i - beats[^1]) * _blockTime >= MinGap) beats.Add(i);
                else if (rise[i] > 1.5f * rise[beats[^1]]) beats[^1] = i; // a much stronger beat right after a weak one
            }
            return beats.ConvertAll(i => i * _blockTime).ToArray();
        }

        private static bool IsPeak(float[] values, int index)
        {
            for (int i = Math.Max(0, index - 3); i <= Math.Min(values.Length - 1, index + 3); i++)
                if (values[i] > values[index]) return false;
            return true;
        }
    }
}
