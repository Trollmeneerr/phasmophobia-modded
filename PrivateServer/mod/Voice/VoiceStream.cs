using System;

namespace PrivateServer.Voice
{
    public enum VoiceRead
    {
        /// <summary>A frame was written.</summary>
        Sound,

        /// <summary>Nobody is speaking, or the first packets are still being collected.</summary>
        Nothing
    }

    /// <summary>
    /// One player's voice on one channel. The network thread adds packets in any order, the game thread takes frames in the
    /// right order. Packets wait here for a moment, because they never arrive evenly; the wait grows on a bad connection.
    /// </summary>
    public sealed unsafe class VoiceStream : IDisposable
    {
        private const int Slots = 64, MinWait = 2, MaxWait = 8, MaxFill = 5, CalmFrames = 500, LateFrames = 25;

        private readonly object _lock = new();
        private readonly byte[] _data = new byte[Slots * VoiceFormat.MaxSound];
        private readonly int[] _size = new int[Slots]; // -1: empty
        private IntPtr _decoder;
        private bool _started;
        private ushort _next;
        private int _count, _wait = MinWait, _filled, _calm, _behind;
        private long _first, _heard;
        private float _level;

        /// <summary>For the log: packets received, lost on the way, and too late.</summary>
        public int Received { get; private set; }
        public int Lost { get; private set; }
        public int Late { get; private set; }

        /// <summary>True when there is something to play. Costs nothing, so it can be asked every frame.</summary>
        public bool HasSound => _count > 0 || _started;

        public VoiceStream()
        {
            int error;
            _decoder = VoiceNative.DecoderCreate(VoiceFormat.Rate, 1, &error);
            if (_decoder == IntPtr.Zero || error != 0) throw new InvalidOperationException($"Opus decoder: error {error}");
            Array.Fill(_size, -1);
        }

        /// <summary>How loud the player speaks right now (RMS, up to 0.255), before their volume was evened out.</summary>
        public float Level(long now) => now - _heard < 300 ? _level : 0;

        /// <summary>Network thread. An empty sound means that the player stopped speaking.</summary>
        public void Add(ushort sequence, ReadOnlySpan<byte> sound, long now)
        {
            if (sound.Length > VoiceFormat.MaxSound) return;
            lock (_lock)
            {
                if (_count == 0 && !_started)
                {
                    _next = sequence;
                    _first = now;
                }

                int ahead = (short)(sequence - _next);
                if (ahead < 0 && !_started && ahead > -Slots / 2)
                {
                    _next = sequence; // the first packets came in the wrong order
                    ahead = 0;
                }
                if (ahead < 0 && ahead > -Slots)
                {
                    Late++;
                    Grow();
                    return;
                }
                if (ahead < 0 || ahead >= Slots) // a new start, for example after a break in the connection
                {
                    Clear();
                    _next = sequence;
                    _first = now;
                }

                int slot = sequence % Slots;
                if (_size[slot] >= 0) return; // twice the same packet
                sound.CopyTo(_data.AsSpan(slot * VoiceFormat.MaxSound));
                _size[slot] = sound.Length;
                _count++;
                Received++;
                _heard = now;
                _level = sound.Length > 0 ? sound[0] / 1000f : 0;
            }
        }

        /// <summary>Game thread. Writes the next frame of 960 samples to <paramref name="pcm"/>, or returns Nothing.</summary>
        public VoiceRead Read(float* pcm, long now)
        {
            lock (_lock)
            {
                if (_decoder == IntPtr.Zero) return VoiceRead.Nothing;
                if (!_started)
                {
                    if (_count == 0 || _count < _wait && now - _first < (_wait + 1) * VoiceFormat.FrameMs) return VoiceRead.Nothing;
                    _started = true;
                    _filled = 0;
                }

                CatchUp(pcm);
                int slot = _next % Slots;
                if (_size[slot] > 0)
                {
                    Decode(slot, pcm, false);
                    Free(slot);
                    _filled = 0;
                    if (++_calm > CalmFrames && _wait > MinWait)
                    {
                        _wait--;
                        _calm = 0;
                    }
                    return VoiceRead.Sound;
                }
                if (_size[slot] == 0) // stopped speaking
                {
                    Free(slot);
                    _started = false;
                    if (_count > 0) _first = now;
                    return VoiceRead.Nothing;
                }

                if (_count > 0) // this one is lost, but a later one is here
                {
                    int after = (_next + 1) % Slots;
                    Lost++;
                    if (_size[after] > 0) Decode(after, pcm, true);
                    else Decode(-1, pcm, false);
                    _next++;
                    return VoiceRead.Sound;
                }

                // Nothing here yet: stretch the last sound for a moment, and wait longer from now on.
                if (_filled == 0) Grow();
                if (++_filled <= MaxFill)
                {
                    Decode(-1, pcm, false);
                    return VoiceRead.Sound;
                }
                _started = false;
                return VoiceRead.Nothing;
            }
        }

        /// <summary>Forgets what is waiting, for example because the player can't be heard now.</summary>
        public void Drop()
        {
            lock (_lock) Clear();
        }

        /// <summary>When too much is waiting, voices lag behind: skips frames until the wait is normal again.</summary>
        private void CatchUp(float* pcm)
        {
            _behind = _count > _wait + 2 ? _behind + 1 : 0;
            if (_behind <= LateFrames && _count <= _wait + 10) return;
            _behind = 0;
            int skip = _count > _wait + 10 ? _count - _wait : 1;
            for (; skip > 0 && _count > 1; skip--)
            {
                int slot = _next % Slots;
                if (_size[slot] == 0) return; // don't skip the end
                if (_size[slot] > 0)
                {
                    Decode(slot, pcm, false);
                    Free(slot);
                }
                else
                {
                    _next++;
                }
            }
        }

        private void Grow()
        {
            _calm = 0;
            if (_wait < MaxWait) _wait++;
        }

        private void Clear()
        {
            Array.Fill(_size, -1);
            _count = 0;
            _started = false;
        }

        private void Free(int slot)
        {
            _size[slot] = -1;
            _count--;
            _next++;
        }

        /// <summary>Slot -1 lets Opus guess the missing sound; spare uses the copy inside the packet after it.</summary>
        private void Decode(int slot, float* pcm, bool spare)
        {
            int done;
            if (slot < 0)
            {
                done = VoiceNative.Decode(_decoder, null, 0, pcm, VoiceFormat.Frame, 0);
            }
            else
            {
                fixed (byte* data = &_data[slot * VoiceFormat.MaxSound])
                    done = _size[slot] < 2 ? 0 : VoiceNative.Decode(_decoder, data + 1, _size[slot] - 1, pcm, VoiceFormat.Frame, spare ? 1 : 0);
            }
            if (done < 0) done = 0; // a damaged packet is silence
            new Span<float>(pcm + done, VoiceFormat.Frame - done).Clear();
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_decoder != IntPtr.Zero) VoiceNative.DecoderDestroy(_decoder);
                _decoder = IntPtr.Zero;
                Clear();
            }
        }
    }
}
