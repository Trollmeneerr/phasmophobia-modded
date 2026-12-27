using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace MapMaker.Game
{
    /// <summary>Copies the game's own errors to the mod log while a custom map is played, each one once.</summary>
    internal static class ErrorWatch
    {
        private const int MostShown = 40;
        // Meshes the navmesh skips because they have a simple collider too, and baked light that Test_Level never had (see LightFix).
        private static readonly string[] Harmless = { "it does not allow read access", "Failed to load lighting data from MapVariants/Test_Level" };
        // These happen every time Test_Level or another map is opened by itself, and nothing depends on them.
        private static readonly string[] Expected = { "TruckMapSwitch.Awake", "TarotCard.OnEnable", "Secondary SaveFileController", "ParticleSystemEvents.OnDisable" };
        private static readonly HashSet<string> Seen = new();
        private static Application.LogCallback _callback;
        private static bool _on;

        public static int Count { get; private set; }
        /// <summary>Not in Count: known errors that do no harm, and those of another map that is loaded only for its furniture.</summary>
        public static int Known { get; private set; }
        public static int Others { get; private set; }
        /// <summary>True while another map is being loaded or removed.</summary>
        public static bool OtherMap { get; set; }

        public static void Start()
        {
            Seen.Clear();
            Count = Known = Others = 0;
            if (_on) return;
            _callback ??= DelegateSupport.ConvertDelegate<Application.LogCallback>((Action<string, string, LogType>)OnLog);
            Application.add_logMessageReceived(_callback);
            _on = true;
        }

        public static void Stop()
        {
            if (!_on) return;
            Application.remove_logMessageReceived(_callback);
            _on = false;
        }

        private static void OnLog(string text, string stack, LogType type)
        {
            if (type != LogType.Exception && type != LogType.Error) return;
            if (Array.Exists(Harmless, h => text.Contains(h))) return;
            string about = text + stack;
            if (Array.Exists(Expected, about.Contains)) { Known++; return; }
            if (OtherMap) Others++; else Count++;
            string first = (stack ?? "").Split('\n')[0].Trim();
            if (Seen.Count < MostShown && Seen.Add(text + first)) Core.Warn($"GAME {type}{(OtherMap ? " in another map" : "")}: {text} | {(stack ?? "").Trim().Replace("\n", " < ")}");
        }
    }
}
