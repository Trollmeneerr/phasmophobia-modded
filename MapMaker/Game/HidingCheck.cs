using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Build;
using MapMaker.Data;
using UnityEngine;
using UnityEngine.AI;

namespace MapMaker.Game
{
    /// <summary>Writes to the log how many hiding places the difficulty blocked, and whether the ghost can get to them.</summary>
    internal static class HidingCheck
    {
        private static readonly string[] Settings = { "none", "low", "medium", "high", "very high" };
        private static string _said;
        private static bool _closed;

        public static HidingPlaces.Place[] Places { get; set; } = Array.Empty<HidingPlaces.Place>();

        public static void Reset() => (_said, _closed) = (null, false);

        /// <summary>
        /// Without hiding places every one has to be blocked, for everybody. The game does that itself, but stops when one of them goes wrong.
        /// Only once: a wish may open one again later.
        /// </summary>
        private static void CloseAll(int setting)
        {
            if (_closed || setting < 0) return;
            _closed = true;
            foreach (HidingPlaces.Place place in Places)
            {
                if (place.Zone == null) continue;
                if (!GameAccess.IsWhole(place.Zone)) Core.Fail($"CHECK BAD {place.Kind}: its blocked version is lost");
                else if (setting == 0 && !GameAccess.IsBlocked(place.Zone))
                {
                    Core.Warn($"CHECK BAD {place.Kind}: the game left it open, so it is blocked now");
                    GameAccess.Block(place.Zone);
                }
            }
        }

        /// <summary>A few times in a match; says only what is new.</summary>
        public static void Run()
        {
            // The game blocks them when the ghost has come.
            if (Places.Length == 0 || GameAccess.Ghost == null) return;
            int setting = GameAccess.HidingSetting;
            CloseAll(setting);
            var far = new List<string>();
            foreach (HidingPlaces.Place place in Places)
                if ((place.Zone == null || !GameAccess.IsBlocked(place.Zone)) && !NavMesh.SamplePosition(place.Inside, out NavMeshHit _, Hiding.GhostLooks, 1)) far.Add($"{place.Kind} at ({place.Inside.x:0.0}, {place.Inside.z:0.0})");
            int blocked = Places.Count(p => p.Zone != null && GameAccess.IsBlocked(p.Zone)), zones = Places.Count(p => p.Zone != null);
            var (high, medium, low) = Hiding.Blocked(zones);
            // The game may pick the same place more than once, so it can be fewer, but not none.
            int most = setting switch { 0 => zones, 1 => low, 2 => medium, 3 => high, 4 => 0, _ => zones };
            bool good = blocked <= most && (blocked > 0 || most == 0) && (setting != 0 || blocked == Places.Length);
            string text = $"CHECK {(good ? "OK  " : "BAD ")} blocked hiding places: {blocked} of {Places.Length}; the difficulty's amount of hiding places is \"{(setting >= 0 && setting < Settings.Length ? Settings[setting] : "?")}\", so at most {most}\n"
                + $"CHECK {(far.Count == 0 ? "OK  " : "BAD ")} ghost can get to every open hiding place{(far.Count == 0 ? "" : ": not " + string.Join(", ", far))}";
            if (text == _said) return;
            _said = text;
            foreach (string line in text.Split('\n')) if (line.StartsWith("CHECK BAD")) Core.Warn(line); else Core.Log(line);
        }
    }
}
