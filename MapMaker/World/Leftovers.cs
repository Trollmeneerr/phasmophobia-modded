using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MapMaker.Game;
using UnityEngine;
using UnityEngine.Profiling;
using Object = UnityEngine.Object;

namespace MapMaker.World
{
    /// <summary>
    /// What stays in memory when a map of the game is unloaded. First everything that still knows the map lets go of it, or
    /// the engine keeps its things and needs longer to clean up after every map; then what is left is counted for the log.
    /// Tools/HOW-MEMORY.md
    /// </summary>
    internal static class Leftovers
    {
        private const double PerFrame = 1d; // milliseconds
        private static readonly string[] Names = { "textures", "meshes", "materials", "sounds" };
        private static readonly (int count, long bytes)[] Last = new (int, long)[Names.Length], Now = new (int, long)[Names.Length];
        private static readonly Stopwatch Watch = new();

        private static Task _letGo;
        private static string _map;
        private static (long engine, long game, long mods, long all) _before;
        private static int _waiting, _listeners, _asleep, _kept;
        private static bool _counted;
        // While counting: which kind (-1: not counting), its things, and how far.
        private static int _kind = -1, _next;
        private static Il2CppReferenceArray<Object> _things;

        /// <summary>A map is about to be unloaded.</summary>
        public static void Before(string map)
        {
            (_map, _before) = (map, Totals());
            StopCounting(); // a list of all textures would keep them in memory
        }

        /// <summary>The map is gone, and the engine hasn't cleaned up yet.</summary>
        public static void LetGo()
        {
            (_waiting, _listeners) = GameAccess.ForgetListeners();
            // Not on the game's own thread, which would have to wait. Only when the last step is done, the game's objects are free.
            _letGo = Task.Run(() =>
            {
                long before = Cleanings();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, false);
                for (int n = 0; n < 200 && Cleanings() == before; n++) Thread.Sleep(5);
                GC.WaitForPendingFinalizers();
            });
        }

        public static bool AreGone => _letGo == null || _letGo.IsCompleted;

        /// <summary>Only the whole ones; one that runs next to the game counts when it is ready.</summary>
        private static long Cleanings() => GC.GetGCMemoryInfo(GCKind.Background).Index + GC.GetGCMemoryInfo(GCKind.FullBlocking).Index;

        /// <summary>The engine has cleaned up: count, a little in every picture.</summary>
        public static void Count(int asleep, int kept) => (_kind, _things, _asleep, _kept) = (0, null, asleep, kept);

        public static void StopCounting() => (_kind, _things) = (-1, null);

        /// <summary>Every frame while the editor is open; does something only just after a map was unloaded.</summary>
        public static void Update(bool leaving)
        {
            if (_kind < 0) return;
            if (leaving) { StopCounting(); return; }
            try { Step(); }
            catch (Exception ex)
            {
                StopCounting();
                Core.Fail("CHECK BAD what is in memory can't be counted: " + ex.Message);
            }
        }

        private static void Step()
        {
            if (_things == null)
            {
                _things = Resources.FindObjectsOfTypeAll(_kind switch { 0 => Il2CppType.Of<Texture>(), 1 => Il2CppType.Of<Mesh>(), 2 => Il2CppType.Of<Material>(), _ => Il2CppType.Of<AudioClip>() });
                (_next, Now[_kind]) = (0, (_things.Length, 0L));
                return;
            }
            Watch.Restart();
            int count = Now[_kind].count;
            while (_next < count && Watch.Elapsed.TotalMilliseconds < PerFrame)
            {
                Object one = _things[_next++];
                if (one != null) Now[_kind].bytes += Profiler.GetRuntimeMemorySizeLong(one);
            }
            if (_next < count) return;
            _things = null;
            if (++_kind < Names.Length) return;
            _kind = -1;
            Tell();
        }

        private static void Tell()
        {
            var text = new StringBuilder();
            for (int n = 0; n < Names.Length; n++)
            {
                var (count, bytes) = Now[n];
                text.Append(n == 0 ? "" : ", ").Append($"{count} {Names[n]} of {bytes >> 20} MB");
                if (_counted) text.Append($" ({count - Last[n].count:+0;-0;0}, {(bytes - Last[n].bytes) / 1048576:+0;-0;0} MB)");
                Last[n] = Now[n];
            }
            var now = Totals();
            Core.Log($"CHECK      memory without {_map}, {_asleep} map(s) asleep, {_kept} piece(s) kept: {text}{(_counted ? "; between brackets: since the last unloading" : "")}. " +
                $"MB before and after: engine {_before.engine} > {now.engine}, the game's scripts {_before.game} > {now.game}, mods {_before.mods} > {now.mods}, everything {_before.all} > {now.all}. Network listeners: {_waiting} changes were waiting, {_listeners} listen");
            _counted = true;
        }

        private static (long engine, long game, long mods, long all) Totals()
        {
            using var me = Process.GetCurrentProcess();
            return (Profiler.GetTotalAllocatedMemoryLong() >> 20, Il2CppSystem.GC.GetTotalMemory(false) >> 20, GC.GetTotalMemory(false) >> 20, me.PrivateMemorySize64 >> 20);
        }
    }
}
