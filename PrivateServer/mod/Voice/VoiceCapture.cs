using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace PrivateServer.Voice
{
    /// <summary>
    /// Reads the microphone through Windows, on its own thread. Not through Unity: that allows one recording per microphone,
    /// and the game's speech recognition (Spirit Box, Ouija Board) already uses it. Windows lets both listen at once.
    /// </summary>
    public sealed unsafe class VoiceCapture : IDisposable
    {
        public delegate void Recorded(Span<short> frame);

        private const int Buffers = 8, FrameBytes = VoiceFormat.Frame * 2, NameLength = 31; // Windows cuts longer names off
        private const int Done = 1, EventCallback = 0x50000, NoData = 3000, Retry = 5000;
        private const uint Mapper = uint.MaxValue;

        private readonly Recorded _recorded;
        private readonly Action<string> _say;
        private readonly AutoResetEvent _filled = new(false);
        private readonly ManualResetEvent _stop = new(false);
        private volatile string _device;
        private volatile bool _reopen;

        /// <param name="device">The name of the microphone in Windows; null or an unknown name is the default microphone.</param>
        /// <param name="recorded">Called on the microphone thread, 50 times per second. The frame may be changed.</param>
        public VoiceCapture(string device, Recorded recorded, Action<string> say)
        {
            (_device, _recorded, _say) = (device, recorded, say);
            new Thread(Run) { IsBackground = true, Name = "Voice microphone", Priority = ThreadPriority.AboveNormal }.Start();
        }

        /// <summary>Switches to another microphone.</summary>
        public void Use(string device)
        {
            if (device == _device) return;
            _device = device;
            _reopen = true;
            _filled.Set();
        }

        private void Run()
        {
            string told = null;
            var wait = new WaitHandle[] { _stop, _filled };
            while (!_stop.WaitOne(0))
            {
                _reopen = false;
                string problem;
                try
                {
                    problem = Record(wait, name =>
                    {
                        if (name != told) _say($"microphone: {name}");
                        told = name;
                    });
                }
                catch (Exception ex)
                {
                    _say($"microphone stopped: {ex}");
                    return;
                }
                if (problem == null) continue;
                if (problem != told) _say($"microphone: {problem}; trying again every {Retry / 1000} seconds");
                told = problem;
                _stop.WaitOne(Retry);
            }
        }

        /// <summary>Records until it must stop or switch (null), or returns what went wrong.</summary>
        private string Record(WaitHandle[] wait, Action<string> opened)
        {
            uint id = Find(_device, out string name);
            var format = new WaveFormat
            {
                Tag = 1, Channels = 1, Rate = VoiceFormat.Rate, BytesPerSecond = VoiceFormat.Rate * 2, Align = 2, Bits = 16
            };
            int error = waveInOpen(out IntPtr input, id, ref format, _filled.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, EventCallback);
            if (error != 0) return $"can't be opened (Windows error {error}, {name})";

            // Windows writes to this memory, so it must not move.
            byte* memory = (byte*)NativeMemory.AllocZeroed((nuint)(Buffers * (sizeof(WaveHeader) + FrameBytes)));
            var headers = (WaveHeader*)memory;
            try
            {
                for (int i = 0; i < Buffers; i++)
                {
                    headers[i].Data = memory + Buffers * sizeof(WaveHeader) + i * FrameBytes;
                    headers[i].Length = FrameBytes;
                    if ((error = waveInPrepareHeader(input, headers + i, sizeof(WaveHeader))) != 0 ||
                        (error = waveInAddBuffer(input, headers + i, sizeof(WaveHeader))) != 0) return $"gave Windows error {error} ({name})";
                }
                if ((error = waveInStart(input)) != 0) return $"can't start (Windows error {error}, {name})";
                opened(name);

                for (int next = 0;;)
                {
                    int signal = WaitHandle.WaitAny(wait, NoData);
                    if (signal == 0 || _reopen) return null;
                    if (signal == WaitHandle.WaitTimeout) return $"gives no sound ({name})"; // for example unplugged
                    while ((Volatile.Read(ref headers[next].Flags) & Done) != 0)
                    {
                        if (headers[next].Recorded == FrameBytes) _recorded(new Span<short>(headers[next].Data, VoiceFormat.Frame));
                        if ((error = waveInAddBuffer(input, headers + next, sizeof(WaveHeader))) != 0) return $"gave Windows error {error} ({name})";
                        next = (next + 1) % Buffers;
                    }
                }
            }
            finally
            {
                waveInReset(input);
                for (int i = 0; i < Buffers; i++) waveInUnprepareHeader(input, headers + i, sizeof(WaveHeader));
                // Windows still owns the memory when closing fails; a little lost memory is better than a crash.
                if (waveInClose(input) == 0) NativeMemory.Free(memory);
            }
        }

        private static uint Find(string device, out string name)
        {
            if (!string.IsNullOrEmpty(device))
            {
                uint count = waveInGetNumDevs();
                for (uint i = 0; i < count; i++)
                {
                    if (waveInGetDevCapsW((UIntPtr)i, out WaveInCaps caps, Marshal.SizeOf<WaveInCaps>()) != 0) continue;
                    string found = caps.Name ?? "";
                    if (found != device && !(found.Length >= NameLength && device.StartsWith(found, StringComparison.Ordinal))) continue;
                    name = device;
                    return i;
                }
            }
            name = "the default one of Windows";
            return Mapper;
        }

        public void Dispose() => _stop.Set();

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct WaveFormat
        {
            public ushort Tag, Channels;
            public int Rate, BytesPerSecond;
            public ushort Align, Bits, Extra;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WaveHeader
        {
            public byte* Data;
            public int Length, Recorded;
            public IntPtr User;
            public int Flags, Loops;
            public IntPtr Next, Reserved;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Unicode)]
        private struct WaveInCaps
        {
            public ushort Manufacturer, Product;
            public uint Driver;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            public uint Formats;
            public ushort Channels, Reserved;
        }

        [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int waveInGetDevCapsW(UIntPtr id, out WaveInCaps caps, int size);
        [DllImport("winmm.dll")] private static extern int waveInOpen(out IntPtr input, uint id, ref WaveFormat format, IntPtr callback, IntPtr instance, int flags);
        [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(IntPtr input, WaveHeader* header, int size);
        [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(IntPtr input, WaveHeader* header, int size);
        [DllImport("winmm.dll")] private static extern int waveInAddBuffer(IntPtr input, WaveHeader* header, int size);
        [DllImport("winmm.dll")] private static extern int waveInStart(IntPtr input);
        [DllImport("winmm.dll")] private static extern int waveInReset(IntPtr input);
        [DllImport("winmm.dll")] private static extern int waveInClose(IntPtr input);
    }
}
