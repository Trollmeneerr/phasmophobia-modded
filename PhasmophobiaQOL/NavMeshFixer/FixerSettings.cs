using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MelonLoader;
using MelonLoader.Utils;

namespace NavMeshFixer
{
    /// <summary>
    /// Which event maps get the normal map's navmesh. Saved in UserData/NavMeshFixer.json. All of them by default, except
    /// those the game updated itself: it doesn't keep most event versions' navmeshes up to date.
    /// </summary>
    public sealed class FixerSettings
    {
        private static readonly string FilePath = Path.Combine(MelonEnvironment.UserDataDirectory, "NavMeshFixer.json");

        public const string EveryMap = "Every event map", OutdatedOnly = "Outdated or missing", MissingOnly = "Missing only";
        public static readonly string[] Modes = { EveryMap, OutdatedOnly, MissingOnly };

        public const string ModeNote = "The ghost walks the normal map's paths on event maps, except on maps the game fixed itself";

        /// <summary>Which event maps get the normal map's navmesh, one of <see cref="Modes"/>.</summary>
        public string Mode { get; set; } = EveryMap;

        public static FixerSettings Current { get; private set; } = new();

        public static void Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    Current = JsonSerializer.Deserialize<FixerSettings>(File.ReadAllText(FilePath)) ?? new FixerSettings();
                    if (!Modes.Contains(Current.Mode)) Current.Mode = EveryMap;
                }
            }
            catch (Exception ex)
            {
                ModLog.Error($"Could not read {FilePath}, so the default is used (every event map): {ex.Message}");
                Current = new FixerSettings();
            }
        }

        public static void Edit(Action<FixerSettings> change)
        {
            change(Current);
            try
            {
                File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                ModLog.Error($"Could not save {FilePath}, so this choice is lost when the game closes: {ex.Message}");
            }
        }

        /// <summary>Whether this event scene should use the normal map's navmesh. One without any navmesh always does.</summary>
        public bool ShouldFix(string eventScene, bool hasNoNavMesh)
        {
            if (hasNoNavMesh) return true;
            KnownMaps.Variant known = KnownMaps.Find(eventScene);
            if (known?.UpToDate == true) return false;
            return Mode switch
            {
                // Not measured in this game version: fix it to be safe.
                OutdatedOnly => !KnownMaps.IsMeasuredVersion || (known?.Outdated ?? true),
                MissingOnly => false,
                _ => true
            };
        }
    }
}
