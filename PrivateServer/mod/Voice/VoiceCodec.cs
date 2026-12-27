using System;
using System.IO;
using System.Runtime.InteropServices;

namespace PrivateServer.Voice
{
    /// <summary>One frame of voice: 20 ms, one channel, 48000 samples per second.</summary>
    public static class VoiceFormat
    {
        public const int Rate = 48000, Frame = 960, FrameMs = 20;

        /// <summary>Sound in one packet: a loudness byte, then the Opus data. The server drops anything over 320 bytes.</summary>
        public const int MaxSound = 320, MaxOpus = 240;
    }

    /// <summary>The Opus codec that comes with the game. No game objects, so any thread can use it.</summary>
    public static unsafe class VoiceNative
    {
        internal static delegate* unmanaged[Cdecl]<int, int, int, int*, IntPtr> EncoderCreate;
        internal static delegate* unmanaged[Cdecl]<IntPtr, short*, int, byte*, int, int> Encode;
        internal static delegate* unmanaged[Cdecl]<IntPtr, int, int, int> EncoderSet;
        internal static delegate* unmanaged[Cdecl]<IntPtr, void> EncoderDestroy, DecoderDestroy;
        internal static delegate* unmanaged[Cdecl]<int, int, int*, IntPtr> DecoderCreate;
        internal static delegate* unmanaged[Cdecl]<IntPtr, byte*, int, float*, int, int, int> Decode;

        /// <summary>Throws when the library or a function is missing.</summary>
        public static void Load(string folder)
        {
            IntPtr opus = NativeLibrary.Load(Path.Combine(folder, "opus_egpv.dll"));
            EncoderCreate = (delegate* unmanaged[Cdecl]<int, int, int, int*, IntPtr>)NativeLibrary.GetExport(opus, "opus_encoder_create");
            Encode = (delegate* unmanaged[Cdecl]<IntPtr, short*, int, byte*, int, int>)NativeLibrary.GetExport(opus, "opus_encode");
            EncoderSet = (delegate* unmanaged[Cdecl]<IntPtr, int, int, int>)NativeLibrary.GetExport(opus, "opus_encoder_ctl_set");
            EncoderDestroy = (delegate* unmanaged[Cdecl]<IntPtr, void>)NativeLibrary.GetExport(opus, "opus_encoder_destroy");
            DecoderCreate = (delegate* unmanaged[Cdecl]<int, int, int*, IntPtr>)NativeLibrary.GetExport(opus, "opus_decoder_create");
            Decode = (delegate* unmanaged[Cdecl]<IntPtr, byte*, int, float*, int, int, int>)NativeLibrary.GetExport(opus, "opus_decode_float");
            DecoderDestroy = (delegate* unmanaged[Cdecl]<IntPtr, void>)NativeLibrary.GetExport(opus, "opus_decoder_destroy");
        }
    }

    /// <summary>
    /// Turns microphone frames into packets: filter, voice detection, automatic level, Opus. Used by one thread.
    /// Nothing is sent while nobody speaks.
    /// </summary>
    public sealed unsafe class VoiceEncoder : IDisposable
    {
        public delegate void SendFrame(ReadOnlySpan<byte> sound);

        private const int Voip = 2048, SetBitrate = 4002, SetComplexity = 4010, SetFec = 4012, SetLoss = 4014, SetSignal = 4024, VoiceSignal = 3001;
        private const int Bitrate = 24000, HoldFrames = 20, Before = 2;

        private readonly short[] _early = new short[Before * VoiceFormat.Frame]; // the start of a word, from just before it was noticed
        private readonly float[] _earlyLevel = new float[Before];
        private readonly byte[] _packet = new byte[VoiceFormat.MaxSound];
        private readonly VoiceFilter _filter = new();
        private IntPtr _encoder;
        private int _hold, _earlyCount;

        public VoiceEncoder()
        {
            int error;
            _encoder = VoiceNative.EncoderCreate(VoiceFormat.Rate, 1, Voip, &error);
            if (_encoder == IntPtr.Zero || error != 0) throw new InvalidOperationException($"Opus encoder: error {error}");
            VoiceNative.EncoderSet(_encoder, SetBitrate, Bitrate);
            VoiceNative.EncoderSet(_encoder, SetComplexity, 5);
            VoiceNative.EncoderSet(_encoder, SetSignal, VoiceSignal);
            VoiceNative.EncoderSet(_encoder, SetFec, 1); // each packet can also carry a rough copy of the one before
            VoiceNative.EncoderSet(_encoder, SetLoss, 5);
        }

        /// <summary>The loudness of a frame as the game measures it: RMS, 0 to 1.</summary>
        public static float Level(ReadOnlySpan<short> frame)
        {
            float sum = 0;
            foreach (short s in frame) sum += (float)s * s;
            return MathF.Sqrt(sum / frame.Length) / 32768f;
        }

        /// <summary>Changes the frame. Sends nothing, this frame, or this frame with the ones just before it.</summary>
        public void Add(Span<short> frame, float level, SendFrame send)
        {
            if (_filter.Run(frame))
            {
                if (_hold == 0)
                    for (int i = 0; i < _earlyCount; i++)
                        Encode(_early.AsSpan(i * VoiceFormat.Frame, VoiceFormat.Frame), _earlyLevel[i], send);
                _earlyCount = 0;
                _hold = HoldFrames;
            }

            if (_hold > 0)
            {
                Encode(frame, level, send);
                if (--_hold == 0) send(default);
                return;
            }

            if (_earlyCount == Before)
            {
                Array.Copy(_early, VoiceFormat.Frame, _early, 0, (Before - 1) * VoiceFormat.Frame);
                Array.Copy(_earlyLevel, 1, _earlyLevel, 0, Before - 1);
                _earlyCount--;
            }
            frame.CopyTo(_early.AsSpan(_earlyCount * VoiceFormat.Frame));
            _earlyLevel[_earlyCount++] = level;
        }

        /// <summary>The player stopped transmitting. An empty frame tells the others that nothing follows.</summary>
        public void Stop(SendFrame send)
        {
            _earlyCount = 0;
            if (_hold == 0) return;
            _hold = 0;
            send(default);
        }

        private void Encode(ReadOnlySpan<short> frame, float level, SendFrame send)
        {
            int size;
            fixed (short* p = frame)
            fixed (byte* packet = _packet)
                size = VoiceNative.Encode(_encoder, p, VoiceFormat.Frame, packet + 1, VoiceFormat.MaxOpus);
            if (size <= 0) return;
            _packet[0] = (byte)Math.Clamp(level * 1000f, 0f, 255f); // up to 0.255, well above where the game's scale ends
            send(_packet.AsSpan(0, 1 + size));
        }

        public void Dispose()
        {
            if (_encoder != IntPtr.Zero) VoiceNative.EncoderDestroy(_encoder);
            _encoder = IntPtr.Zero;
        }
    }

    /// <summary>
    /// Prepares microphone sound: takes out rumble, notices speech by comparing it with the noise in the room, and evens out
    /// the volume, so quiet and loud microphones sound alike.
    /// </summary>
    public sealed class VoiceFilter
    {
        // A second-order high-pass filter at 90 Hz.
        private const double B0 = 0.99170, B1 = -2 * B0, B2 = B0, A1 = -1.98334, A2 = 0.98348;
        private const int Buckets = 4, BucketFrames = 50; // the quietest frame of the last four seconds is the room's noise
        private const float Quietest = 0.0008f, LoudestNoise = 0.01f, AboveNoise = 2.5f;
        private const float WantedLevel = 0.1f, MinGain = 0.5f, MaxGain = 8f, Peak = 30000f;

        private readonly float[] _quiet = { Quietest, Quietest, Quietest, Quietest };
        private double _x1, _x2, _y1, _y2;
        private float _lowest = float.MaxValue, _speech = 0.05f, _gain = 1.5f;
        private int _frames, _bucket, _recent;

        /// <summary>Changes the frame, and returns true when there is speech in it.</summary>
        public bool Run(Span<short> frame)
        {
            float sum = 0, peak = 1;
            for (int i = 0; i < frame.Length; i++)
            {
                double x = frame[i], y = B0 * x + B1 * _x1 + B2 * _x2 - A1 * _y1 - A2 * _y2;
                (_x2, _x1, _y2, _y1) = (_x1, x, _y1, y);
                frame[i] = (short)Math.Clamp(y, short.MinValue, short.MaxValue);
                sum += (float)(y * y);
                peak = Math.Max(peak, (float)Math.Abs(y));
            }
            float level = MathF.Sqrt(sum / frame.Length) / 32768f;

            bool loud = level > Noise(level) * AboveNoise;
            _recent = (_recent << 1 | (loud ? 1 : 0)) & 7;
            bool speech = loud && (_recent & 6) != 0; // one loud frame alone is a click

            if (speech) _speech += (level - _speech) * (level > _speech ? 0.1f : 0.01f);
            float wanted = Math.Clamp(WantedLevel / _speech, MinGain, MaxGain);
            wanted = Math.Min(wanted > _gain ? Math.Min(wanted, _gain * 1.02f) : wanted, Peak / peak);
            float gain = Math.Min(_gain, Peak / peak), step = (wanted - gain) / frame.Length;
            for (int i = 0; i < frame.Length; i++, gain += step) frame[i] = (short)(frame[i] * gain);
            _gain = wanted;
            return speech;
        }

        private float Noise(float level)
        {
            _lowest = Math.Min(_lowest, level);
            if (++_frames == BucketFrames)
            {
                _quiet[_bucket] = _lowest;
                _bucket = (_bucket + 1) % Buckets;
                (_frames, _lowest) = (0, float.MaxValue);
            }
            float noise = _lowest;
            foreach (float q in _quiet) noise = Math.Min(noise, q);
            return Math.Clamp(noise, Quietest, LoudestNoise);
        }
    }
}
