using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using MelonLoader.Utils;

namespace ModManager
{
    /// <summary>The choices on the General tab, saved in UserData/ModManager.json. Other mods read <see cref="LoggingOn"/> by its name (Shared/ModLog.cs).</summary>
    public static class DevOptions
    {
        private static readonly string ConfigPath = Path.Combine(MelonEnvironment.UserDataDirectory, "ModManager.json");
        private static volatile bool _logging; // also read by other mods' background threads

        /// <summary>Whether the menu shows everything, or only the switches and main settings.</summary>
        public static bool Expert { get; private set; }

        /// <summary>Whether all mods write everything to the log, or only errors.</summary>
        public static bool LoggingOn => _logging;

        static DevOptions() => Load();

        public static void SetExpert(bool on)
        {
            Expert = on;
            Save();
        }

        public static void SetLogging(bool on)
        {
            _logging = on;
            Save();
        }

        internal static void Load()
        {
            Expert = _logging = false;
            try
            {
                if (!File.Exists(ConfigPath)) return;
                var saved = JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(ConfigPath));
                Expert = saved != null && saved.GetValueOrDefault("Expert");
                _logging = saved != null && saved.GetValueOrDefault("Logging");
            }
            catch (Exception ex)
            {
                SettingsFiles.CouldNotRead(ConfigPath, ex);
            }
        }

        private static void Save()
        {
            try
            {
                var options = new Dictionary<string, bool> { ["Expert"] = Expert, ["Logging"] = _logging };
                File.WriteAllText(ConfigPath, JsonSerializer.Serialize(options, new JsonSerializerOptions { WriteIndented = true }));
                SettingsFiles.Saved(ConfigPath);
            }
            catch (Exception ex)
            {
                SettingsFiles.CouldNotSave(ConfigPath, ex);
            }
        }
    }
}
