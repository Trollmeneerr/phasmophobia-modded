using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ModManager
{
    /// <summary>Problems with the files Mod Manager saves in UserData: logged, and shown under its page.</summary>
    internal static class SettingsFiles
    {
        private static readonly Dictionary<string, string> Problems = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>What is wrong right now, in plain words; null when all is fine.</summary>
        public static string Problem => Problems.Values.FirstOrDefault();

        /// <summary>The next save overwrites an unreadable file, so a copy is kept for the player to repair.</summary>
        public static void CouldNotRead(string path, Exception ex)
        {
            string name = Path.GetFileName(path);
            if (Problems.ContainsKey(name)) return;
            string kept = "";
            try
            {
                File.Copy(path, path + ".broken", true);
                kept = $" The old file is kept as {name}.broken";
            }
            catch (Exception copyError)
            {
                ModLog.Error($"Could not keep a copy of {name}: {copyError.Message}");
            }
            Problems[name] = $"{What(name)} could not be read, so the usual ones are used.{kept}";
            ModLog.Error($"{Problems[name]} ({ex.Message})");
        }

        public static void CouldNotSave(string path, Exception ex)
        {
            string name = Path.GetFileName(path);
            string problem = $"{What(name)} could not be saved, so your changes are gone after a restart";
            if (Problems.TryGetValue(name, out string known) && known == problem) return;
            Problems[name] = problem;
            ModLog.Error($"{problem} ({name}: {ex.Message})");
        }

        public static void Saved(string path) => Problems.Remove(Path.GetFileName(path));

        private static string What(string name) => name switch
        {
            "ModToggles.json" => "Your on/off choices",
            "ModKeybinds.json" => "Your keys",
            _ => "Your menu choices"
        };
    }
}
