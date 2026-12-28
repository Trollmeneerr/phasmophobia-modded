global using ModShared;

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using MelonLoader;
using MelonLoader.Utils;

namespace ModShared
{
    /// <summary>
    /// How every mod writes to MelonLoader's log. "Developer logging" in Mod Manager (General, Expert) decides for all mods
    /// at once: off, nothing is written, also no errors (the user's choice); on, everything. Use <see cref="Error"/> for what
    /// stopped working, also when the mod goes on without it. May be used from any thread.
    /// </summary>
    internal static class ModLog
    {
        private static readonly HashSet<string> Told = new();
        private static MelonLogger.Instance _log;
        private static Func<bool> _manager;
        private static bool _saved;

        /// <summary>First thing in a mod's OnInitializeMelon.</summary>
        public static void Start(MelonLogger.Instance log)
        {
            _log = log;
            // Without Mod Manager nothing can change the choice while the game runs, so reading it once is enough.
            _saved = ReadSaved(Path.Combine(MelonEnvironment.UserDataDirectory, "ModManager.json"));
            try
            {
                MethodInfo getter = ManagerLink.Find("DevOptions")?.GetProperty("LoggingOn", BindingFlags.Public | BindingFlags.Static)?.GetGetMethod();
                if (getter != null) _manager = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), getter);
            }
            catch (Exception ex)
            {
                Error($"Mod Manager's logging switch can't be read, so the saved choice is used: {ex.Message}");
            }
        }

        /// <summary>Only needed before work that is done just for the log.</summary>
        public static bool On => _manager?.Invoke() ?? _saved;

        public static void Msg(string text)
        {
            if (On) _log?.Msg(text);
        }

        /// <summary>For what is unusual but not broken.</summary>
        public static void Warning(string text)
        {
            if (On) _log?.Warning(text);
        }

        public static void Error(string text)
        {
            if (On) _log?.Error(text);
        }

        /// <summary>For problems that can come back every frame.</summary>
        public static void ErrorOnce(string text)
        {
            if (!On) return; // it can still be told when logging goes on
            lock (Told)
                if (!Told.Add(text)) return;
            Error(text);
        }

        internal static bool ReadSaved(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                using JsonDocument saved = JsonDocument.Parse(File.ReadAllText(path));
                return saved.RootElement.TryGetProperty("Logging", out JsonElement logging) && logging.ValueKind == JsonValueKind.True;
            }
            catch (Exception)
            {
                return false; // Mod Manager itself tells the player about a broken file
            }
        }
    }
}
