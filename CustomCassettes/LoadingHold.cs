using System;
using HarmonyLib;
using Il2CppMapVariants;
using UnityEngine;

namespace CustomCassettes
{
    /// <summary>
    /// Keeps the game's loading screen up while the songs are read, because unpacking an .mp3 stops the picture for up to a
    /// second. The last thing the game loads is the map's event version ("Holiday", or "None"), and only after that it says
    /// that this player is ready. That step waits here until the songs are there.
    /// </summary>
    internal static class LoadingHold
    {
        /// <summary>Longer than one song ever takes. The match must start, also when something goes wrong with a song.</summary>
        private const float LongestSong = 15f;
        private const int FewestFrames = 30; // a slow song is one long frame, and that isn't a problem

        /// <summary>Asked when the level is there and only the event version is left. True: call <see cref="Release"/> when the songs are read.</summary>
        public static Func<bool> Wanted;

        private static MapVariantController _controller;
        private static string _variant;
        private static float _until;
        private static int _untilFrame, _count;
        private static bool _releasing;

        public static bool IsHeld => _variant != null;

        /// <summary>Which wait this is, so that what was started for an earlier map doesn't mix with it. 0 when nothing waits.</summary>
        public static int Number => IsHeld ? _count : 0;

        /// <summary>One more song is done.</summary>
        public static void Progress() => (_until, _untilFrame) = (Time.realtimeSinceStartup + LongestSong, Time.frameCount + FewestFrames);

        /// <summary>Every frame.</summary>
        public static void Update()
        {
            if (_variant == null || Time.realtimeSinceStartup < _until || Time.frameCount < _untilFrame) return;
            ModLog.Error("Reading the songs takes too long, so the map starts without waiting for them.");
            Release();
        }

        /// <summary>Only when the level is gone: otherwise the loading screen would stay for ever.</summary>
        public static void Forget() => (_controller, _variant) = (null, null);

        /// <summary>The game goes on loading.</summary>
        public static void Release()
        {
            if (_variant == null) return;
            (MapVariantController controller, string variant) = (_controller, _variant);
            Forget();
            if (controller == null) return;
            _releasing = true;
            try { controller.LoadMapVariant(variant); }
            finally { _releasing = false; }
        }

        [HarmonyPatch(typeof(MapVariantController), nameof(MapVariantController.LoadMapVariant))]
        private static class LastStep
        {
            /// <returns>False: not now, but in <see cref="Release"/>.</returns>
            private static bool Prefix(MapVariantController __instance, string __0)
            {
                if (_releasing || __0 == null) return true;
                try
                {
                    if (IsHeld)
                    {
                        (_controller, _variant) = (__instance, __0); // asked again while it waits: the newest one counts
                        return false;
                    }
                    if (Wanted == null) return true;
                    // First, because the reading that this starts asks for the number.
                    (_controller, _variant) = (__instance, __0);
                    _count++;
                    Progress();
                    if (Wanted()) return false;
                    Forget();
                    return true;
                }
                catch (Exception ex)
                {
                    ModLog.Error($"The songs can't be read behind the loading screen, so the start of the map may stutter: {ex}");
                    Forget();
                    return true;
                }
            }
        }
    }
}
