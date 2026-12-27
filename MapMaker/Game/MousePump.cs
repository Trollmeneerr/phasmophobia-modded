using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MapMaker.Game
{
    /// <summary>
    /// Unity 6000.0 handles every waiting Windows message before it makes the next picture, without any limit. A mouse of 8000 reports
    /// a second makes new ones about as fast as they are handled, so the picture waits (Unity's bug UUM-147395, not fixed in 6000.0).
    /// This stands between UnityPlayer.dll and the two Windows functions it reads them with: after a millisecond of mouse movement it
    /// says that nothing is waiting, so a picture is made first. Nothing is thrown away or changes order. See Tools/HOW-MOUSE.md.
    /// </summary>
    internal static unsafe class MousePump
    {
        public const string ToggleId = "SmoothMouse", ToggleName = "Smooth mouse (8000 Hz fix)";

        private const int Input = 0xFF, NcMouseMove = 0xA0, MouseMove = 0x200, NcPointerUpdate = 0x241, PointerUpdate = 0x245;
        private const double Enough = 1d, AtMost = 8d; // milliseconds of movement in one picture; the second also when it's behind
        private const double First = 5d, Every = 30d; // seconds between lines in the log
        private const int MostReports = 60;
        private const uint ReadWrite = 0x04;
        private static readonly double Ms = 1000d / Stopwatch.Frequency;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Message { public nint Window; public uint Kind; public nuint W; public nint L; public uint Time; public int X, Y; }

        /// <summary>False: only measures, the game reads its messages as Unity made it.</summary>
        public static bool Limit = true;

        private static nint* _peekSlot, _rawSlot;
        private static delegate* unmanaged<Message*, nint, uint, uint, uint, int> _peek;
        private static delegate* unmanaged<void*, uint*, uint, uint> _raw;

        private delegate int PeekCall(Message* message, nint window, uint from, uint to, uint how);
        private delegate uint RawCall(void* data, uint* size, uint header);
        // Windows keeps only the addresses, so these have to stay: a cleaned-up one closes the game.
        private static readonly PeekCall PeekKept = Peek;
        private static readonly RawCall RawKept = Raw;
        private static readonly nint PeekAddress = Marshal.GetFunctionPointerForDelegate(PeekKept), RawAddress = Marshal.GetFunctionPointerForDelegate(RawKept);

        // The picture that is made now.
        private static bool _reading, _lastMoved, _lastFresh;
        private static long _began, _returned;
        private static double _spent;
        private static int _moves, _tick, _tickBefore;

        // Since the last line in the log.
        private static long _since, _secondFrom;
        private static int _reports, _moving, _calm, _inputs, _pointers, _mouseMoves, _others, _stops, _behind, _second;
        private static double _movingTime, _calmTime, _movingWorst, _calmWorst, _spentAll, _spentWorst, _fetchWorst, _handleWorst, _rate;

        public static bool IsOn => _peekSlot != null;

        /// <returns>Null when it stands, otherwise what is wrong. The game then works as without it.</returns>
        public static string Start(string module = "UnityPlayer.dll")
        {
            if (IsOn) return null;
            nint image = GetModuleHandleW(module);
            if (image == 0) return module + " isn't loaded";
            nint* peek = Slot(image, "PeekMessageW"), raw = Slot(image, "GetRawInputBuffer");
            if (peek == null || *peek == 0) return module + " doesn't use PeekMessageW";
            _peek = (delegate* unmanaged<Message*, nint, uint, uint, uint, int>)*peek;
            _since = _secondFrom = Stopwatch.GetTimestamp();
            _tick = _tickBefore = Environment.TickCount;
            if (!Write(peek, PeekAddress)) return "Windows doesn't allow the change";
            _peekSlot = peek;
            if (raw == null || *raw == 0) return null; // only for counting
            _raw = (delegate* unmanaged<void*, uint*, uint, uint>)*raw;
            if (Write(raw, RawAddress)) _rawSlot = raw;
            return null;
        }

        /// <summary>Puts the game's own way back, unless something else has come in between since.</summary>
        public static void Stop()
        {
            if (_peekSlot != null && *_peekSlot == PeekAddress) Write(_peekSlot, (nint)_peek);
            if (_rawSlot != null && *_rawSlot == RawAddress) Write(_rawSlot, (nint)_raw);
            _peekSlot = _rawSlot = null;
        }

        /// <summary>Only the loop between two pictures calls this, on the game's main thread. Nothing in it may throw: that closes the game.</summary>
        private static int Peek(Message* message, nint window, uint from, uint to, uint how)
        {
            long now = Stopwatch.GetTimestamp();
            if (!_reading) BeginPicture(now);
            else if (_lastMoved)
            {
                double handled = (now - _returned) * Ms;
                _spent += handled;
                if (handled > _handleWorst) _handleWorst = handled;
                if (Limit && _spent >= Enough && (_lastFresh || _spent >= AtMost))
                {
                    _stops++;
                    if (!_lastFresh) _behind++;
                    EndReading(now);
                    return 0;
                }
            }

            int found = _peek(message, window, from, to, how);
            long after = Stopwatch.GetTimestamp();
            double fetched = (after - now) * Ms;
            if (fetched > _fetchWorst) _fetchWorst = fetched;
            if (found == 0) { EndReading(after); return 0; }

            _lastMoved = Count(message->Kind);
            if (_lastMoved)
            {
                _moves++;
                _spent += fetched;
                // Older than the reading before: they come in faster than they are handled, so go on or the mouse lags behind.
                _lastFresh = (int)message->Time - _tickBefore >= 0;
            }
            _returned = after;
            return found;
        }

        /// <summary>Unity reads the mouse's other waiting reports with this one. Only counts them.</summary>
        private static uint Raw(void* data, uint* size, uint header)
        {
            uint read = _raw(data, size, header);
            int error = Marshal.GetLastSystemError(); // Unity looks at it when the room was too small
            if (data != null && read != uint.MaxValue) _second += (int)read;
            Marshal.SetLastSystemError(error);
            return read;
        }

        private static bool Count(uint kind)
        {
            switch (kind)
            {
                case Input: _inputs++; _second++; return true;
                case PointerUpdate: case NcPointerUpdate: _pointers++; return true;
                case MouseMove: case NcMouseMove: _mouseMoves++; return true;
                default: _others++; return false;
            }
        }

        private static void BeginPicture(long now)
        {
            if (_began != 0)
            {
                double took = (now - _began) * Ms;
                if (_moves > 0) { _moving++; _movingTime += took; if (took > _movingWorst) _movingWorst = took; }
                else { _calm++; _calmTime += took; if (took > _calmWorst) _calmWorst = took; }
            }
            (_reading, _lastMoved, _began, _spent, _moves) = (true, false, now, 0d, 0);
            (_tickBefore, _tick) = (_tick, Environment.TickCount);
        }

        private static void EndReading(long now)
        {
            (_reading, _lastMoved) = (false, false);
            _spentAll += _spent;
            if (_spent > _spentWorst) _spentWorst = _spent;
            double second = (now - _secondFrom) * Ms;
            if (second < 200d) return;
            _rate = Math.Max(_rate, _second * 1000d / second);
            (_secondFrom, _second) = (now, 0);
        }

        /// <returns>A line for the log, or null: not yet, or the mouse hardly moved.</returns>
        public static string Report()
        {
            if (!IsOn || _reports >= MostReports || _moving < 60) return null;
            long now = Stopwatch.GetTimestamp();
            if ((now - _since) * Ms < (_reports == 0 ? First : Every) * 1000d) return null;
            _reports++;
            string text = Describe();
            Clear(now);
            return text;
        }

        /// <summary>The limit goes on or off: numbers of both ways may not mix.</summary>
        public static void Set(bool limit)
        {
            if (limit == Limit) return;
            Limit = limit;
            Clear(Stopwatch.GetTimestamp());
            _began = 0; // the picture that is half done counts for neither
        }

        internal static string Describe() =>
            $"mouse with the limit {(Limit ? "on" : "OFF")}: at most {_rate:0} reports per second. Moving: {_moving} pictures of {_movingTime / Math.Max(1, _moving):0.0} ms (worst {_movingWorst:0})," +
            $" still: {_calm} of {_calmTime / Math.Max(1, _calm):0.0} ms (worst {_calmWorst:0}). Its messages {_spentAll / Math.Max(1, _moving):0.00} ms per picture (worst {_spentWorst:0.0});" +
            $" slowest one {_fetchWorst:0.0} ms to get, {_handleWorst:0.0} ms to handle. {_inputs} raw, {_pointers} pointer, {_mouseMoves} move, {_others} other; stopped {_stops} times, {_behind} behind";

        private static void Clear(long now)
        {
            _since = now;
            _moving = _calm = _inputs = _pointers = _mouseMoves = _others = _stops = _behind = 0;
            _movingTime = _calmTime = _movingWorst = _calmWorst = _spentAll = _spentWorst = _fetchWorst = _handleWorst = _rate = 0d;
        }

        /// <summary>Where a module in memory keeps the address of a function of another one.</summary>
        private static nint* Slot(nint image, string name)
        {
            byte* start = (byte*)image;
            byte* header = start + *(int*)(start + 0x3C);
            if (*(ushort*)start != 0x5A4D || *(uint*)header != 0x4550 || *(ushort*)(header + 24) != 0x20B) return null;
            uint imports = *(uint*)(header + 24 + 120);
            if (imports == 0) return null;
            for (uint* entry = (uint*)(start + imports); entry[3] != 0; entry += 5)
            {
                if (entry[0] == 0) continue;
                long* names = (long*)(start + entry[0]);
                for (int n = 0; names[n] != 0; n++)
                    if (names[n] > 0 && Same(start + names[n] + 2, name)) return (nint*)(start + entry[4]) + n;
            }
            return null;
        }

        private static bool Same(byte* text, string name)
        {
            for (int n = 0; n < name.Length; n++) if (text[n] != name[n]) return false;
            return text[name.Length] == 0;
        }

        private static bool Write(nint* slot, nint value)
        {
            if (!VirtualProtect(slot, (nuint)sizeof(nint), ReadWrite, out uint before)) return false;
            System.Threading.Volatile.Write(ref Unsafe.AsRef<nint>(slot), value);
            VirtualProtect(slot, (nuint)sizeof(nint), before, out _);
            return true;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandleW(string name);
        [DllImport("kernel32.dll")] private static extern bool VirtualProtect(void* address, nuint size, uint protection, out uint before);
    }
}
