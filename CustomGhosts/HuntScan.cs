using System;
using System.Collections.Generic;
using System.Linq;

namespace CustomGhosts
{
    /// <summary>
    /// Recognises the game's functions by what their machine code does. Plain .NET on purpose: it can be tried on a
    /// GameAssembly.dll outside the game, after an update.
    /// </summary>
    public static class HuntScan
    {
        /// <summary>One function: its address and its code (or a bit more; a function ends before the next one starts).</summary>
        public sealed class Function
        {
            public long Address;
            public byte[] Code;
        }

        private const int LongestFunction = 0x1000; // the longest one looked for is 3152 bytes

        /// <summary>Cuts the code into functions: each runs until the next known address, or the filler (CC bytes) before it.</summary>
        public static Dictionary<long, Function> Cut(IEnumerable<long> addresses, Func<long, int, byte[]> read)
        {
            long[] starts = addresses.Distinct().OrderBy(a => a).ToArray();
            var found = new Dictionary<long, Function>();
            for (int i = 0; i < starts.Length; i++)
            {
                long length = i + 1 < starts.Length ? Math.Min(starts[i + 1] - starts[i], LongestFunction) : LongestFunction;
                found[starts[i]] = new Function { Address = starts[i], Code = Trim(read(starts[i], (int)length)) };
            }
            return found;
        }

        private static byte[] Trim(byte[] code)
        {
            for (int i = 0; i + 1 < code.Length; i++)
                if (code[i] == 0xCC && code[i + 1] == 0xCC) return code[..i];
            return code;
        }

        /// <summary>Whether the code uses all these field offsets (above 0x7F, where they take four bytes).</summary>
        public static bool Uses(Function function, params int[] offsets) => offsets.All(o => Contains(function.Code, o));

        private static bool Contains(byte[] code, int value)
        {
            for (int i = 0; i + 4 <= code.Length; i++)
                if (BitConverter.ToInt32(code, i) == value) return true;
            return false;
        }

        /// <summary>Whether the code calls (or jumps to) the function at this address.</summary>
        public static bool Calls(Function function, long target)
        {
            byte[] code = function.Code;
            for (int i = 0; i + 5 <= code.Length; i++)
                if ((code[i] == 0xE8 || code[i] == 0xE9) && function.Address + i + 5 + BitConverter.ToInt32(code, i + 1) == target) return true;
            return false;
        }

        // What each step of the hunt looks like. Checked on 0.21.0.1 and 0.21.1.0.

        /// <summary>Works out the speed from the base speed, the bonus for seeing a player and an added speed.</summary>
        public static bool IsSpeedStep(Function f) => Uses(f, Behaviours.BaseSpeedOffset, Behaviours.SightBonusOffset, Behaviours.AddedSpeedOffset);

        /// <summary>Looks through a player's items for electronics that are on.</summary>
        public static bool IsElectronicsCheck(Function f) => Uses(f, 0x130, 0x2A8, 0x430);

        public static bool UsesKillReach(Function f) => Uses(f, Behaviours.KillReachOffset, Behaviours.SlowKillReachOffset);
        public static bool UsesKilledList(Function f) => Uses(f, Players.KilledListOffset);
    }
}
