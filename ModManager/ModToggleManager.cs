using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using MelonLoader;
using MelonLoader.Utils;

namespace ModManager
{
    public class ModToggleEntry
    {
        public string ModId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public bool DefaultEnabled { get; set; } = true;
        public bool IsEnabled { get; set; } = true;
        public Action<bool> OnToggleCallback { get; set; }
    }

    public static class ModToggleManager
    {
        private static readonly string ConfigPath = Path.Combine(MelonEnvironment.UserDataDirectory, "ModToggles.json");
        private static readonly Dictionary<string, ModToggleEntry> _registry = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, bool> _modStates = new(StringComparer.OrdinalIgnoreCase);
        private static readonly object _lock = new();

        public static event Action<string, bool> OnModToggled;

        /// <summary>What went wrong in the last <see cref="SetModEnabled"/>; null when it worked.</summary>
        internal static string LastProblem { get; private set; }

        static ModToggleManager()
        {
            RegisterBuiltInDefaults();
            Load();
        }

        public static IReadOnlyDictionary<string, ModToggleEntry> Registry => _registry;

        public static void RegisterMod(string modId, string displayName, bool defaultEnabled, Action<bool> onToggleCallback = null)
        {
            if (string.IsNullOrWhiteSpace(modId)) return;

            lock (_lock)
            {
                if (_registry.TryGetValue(modId, out var existing))
                {
                    existing.DisplayName = displayName;
                    existing.DefaultEnabled = defaultEnabled;
                    if (onToggleCallback != null)
                        existing.OnToggleCallback = onToggleCallback;

                    if (_modStates.TryGetValue(modId, out bool state))
                    {
                        existing.IsEnabled = state;
                    }
                    else
                    {
                        existing.IsEnabled = defaultEnabled;
                        _modStates[modId] = defaultEnabled;
                    }
                    return;
                }

                bool isEnabled = defaultEnabled;
                if (_modStates.TryGetValue(modId, out bool savedState))
                {
                    isEnabled = savedState;
                }
                else
                {
                    _modStates[modId] = isEnabled;
                }

                var entry = new ModToggleEntry
                {
                    ModId = modId,
                    DisplayName = displayName,
                    DefaultEnabled = defaultEnabled,
                    IsEnabled = isEnabled,
                    OnToggleCallback = onToggleCallback
                };

                _registry[modId] = entry;
            }
        }

        public static bool IsModEnabled(string modId, bool defaultState = true)
        {
            if (string.IsNullOrWhiteSpace(modId)) return defaultState;

            lock (_lock)
            {
                if (_modStates.TryGetValue(modId, out bool enabled))
                {
                    return enabled;
                }

                if (_registry.TryGetValue(modId, out var entry))
                {
                    return entry.IsEnabled;
                }

                _modStates[modId] = defaultState;
                return defaultState;
            }
        }

        public static void SetModEnabled(string modId, bool enabled, bool save = true)
        {
            if (string.IsNullOrWhiteSpace(modId)) return;

            Action<bool> callbackToInvoke = null;
            bool changed;
            LastProblem = null;

            lock (_lock)
            {
                changed = !_modStates.TryGetValue(modId, out bool before) || before != enabled;
                _modStates[modId] = enabled;

                if (_registry.TryGetValue(modId, out var entry))
                {
                    entry.IsEnabled = enabled;
                    callbackToInvoke = entry.OnToggleCallback;
                }
            }

            if (!changed)
            {
                if (save) Save();
                return;
            }

            // Invoke registered callback
            try
            {
                callbackToInvoke?.Invoke(enabled);
            }
            catch (Exception ex)
            {
                LastProblem = $"This mod had a problem while switching {(enabled ? "on" : "off")}: {ex.Message}";
                ModLog.Error($"{modId} had a problem with switching {(enabled ? "on" : "off")}: {ex}");
            }

            // Only for mods that gave no callback, so every mod hears about a change exactly once.
            if (callbackToInvoke == null) NotifyLoadedMelon(modId, enabled);

            if (save)
            {
                Save();
            }

            try
            {
                OnModToggled?.Invoke(modId, enabled);
            }
            catch (Exception ex)
            {
                ModLog.Error($"A listener for mod switches failed for {modId}: {ex.Message}");
            }
        }

        public static void ToggleMod(string modId)
        {
            bool current = IsModEnabled(modId);
            SetModEnabled(modId, !current, true);
        }

        public static bool SupportsToggle(string modId)
        {
            if (string.IsNullOrWhiteSpace(modId)) return false;
            return _registry.ContainsKey(modId) || _modStates.ContainsKey(modId);
        }

        public static string ResolveModId(string modName, string fileName = null)
        {
            if (string.IsNullOrWhiteSpace(modName) && string.IsNullOrWhiteSpace(fileName))
                return string.Empty;

            string cleanName = NormalizeString(modName);
            string cleanFile = NormalizeString(fileName != null ? Path.GetFileNameWithoutExtension(fileName) : "");

            // Check direct registry matches first
            foreach (var key in _registry.Keys)
            {
                string cleanKey = NormalizeString(key);
                if (cleanName.Equals(cleanKey, StringComparison.OrdinalIgnoreCase) ||
                    cleanFile.Equals(cleanKey, StringComparison.OrdinalIgnoreCase))
                {
                    return key;
                }
            }

            // Known alias mappings, in lower case
            string original = cleanName;
            cleanName = cleanName.ToLowerInvariant();
            cleanFile = cleanFile.ToLowerInvariant();

            if (cleanName.Contains("ghostai") || cleanFile.Contains("ghostai"))
                return "GhostAIDebug";

            if (cleanName.Contains("ghostbook") || cleanName.Contains("bookorder") || cleanFile.Contains("ghostbook"))
                return "GhostBookOrderMod";

            if (cleanName.Contains("navmesh") || cleanFile.Contains("navmesh"))
                return "NavMeshFixer";

            if (cleanName.Contains("phasmophobiahelper") || cleanName.Contains("phasmohelper") || cleanFile.Contains("phasmophobiahelper"))
                return "PhasmophobiaHelper";

            if (cleanName.Contains("prestige") || cleanFile.Contains("prestige"))
                return "PrestigeButtonHider";

            if (cleanName.Contains("modmanager") || cleanFile.Contains("modmanager"))
                return "ModManager";

            return original;
        }

        private static string NormalizeString(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            var sb = new System.Text.StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (char.IsLetterOrDigit(c))
                    sb.Append(c);
            }
            return sb.ToString();
        }

        public static void Load()
        {
            lock (_lock)
            {
                try
                {
                    if (!File.Exists(ConfigPath))
                    {
                        Save();
                        return;
                    }

                    string json = File.ReadAllText(ConfigPath);
                    var dict = JsonSerializer.Deserialize<Dictionary<string, bool>>(json);
                    if (dict == null) return;

                    foreach (var kvp in dict)
                    {
                        _modStates[kvp.Key] = kvp.Value;
                        if (_registry.TryGetValue(kvp.Key, out var entry))
                        {
                            entry.IsEnabled = kvp.Value;
                        }
                    }
                }
                catch (Exception ex)
                {
                    SettingsFiles.CouldNotRead(ConfigPath, ex);
                }
            }
        }

        public static void Save()
        {
            lock (_lock)
            {
                try
                {
                    string dir = Path.GetDirectoryName(ConfigPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);

                    foreach (var kvp in _registry)
                    {
                        if (!_modStates.ContainsKey(kvp.Key))
                        {
                            _modStates[kvp.Key] = kvp.Value.IsEnabled;
                        }
                    }

                    var options = new JsonSerializerOptions { WriteIndented = true };
                    string json = JsonSerializer.Serialize(_modStates, options);
                    File.WriteAllText(ConfigPath, json);
                    SettingsFiles.Saved(ConfigPath);
                }
                catch (Exception ex)
                {
                    SettingsFiles.CouldNotSave(ConfigPath, ex);
                }
            }
        }

        private static void NotifyLoadedMelon(string modId, bool enabled)
        {
            try
            {
                foreach (var melonAssembly in MelonAssembly.LoadedAssemblies)
                {
                    foreach (var melon in melonAssembly.LoadedMelons)
                    {
                        if (melon is not MelonMod mod) continue;

                        string candidateId = ResolveModId(mod.Info?.Name, mod.GetType().Assembly.Location);
                        if (!string.Equals(candidateId, modId, StringComparison.OrdinalIgnoreCase))
                            continue;

                        var type = mod.GetType();
                        var method = type.GetMethod("SetModEnabled", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
                                  ?? type.GetMethod("OnModToggled", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);

                        if (method != null)
                        {
                            object target = method.IsStatic ? null : mod;
                            method.Invoke(target, new object[] { enabled });
                            continue;
                        }

                        var helperType = type.Assembly.GetType("ModToggles.ModToggleHelper");
                        if (helperType != null)
                        {
                            var helperNotify = helperType.GetMethod("NotifyLocalStateChanged", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                            helperNotify?.Invoke(null, new object[] { modId, enabled });
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                ModLog.Error($"Error notifying melon for {modId}: {ex.Message}");
            }
        }

        private static void RegisterBuiltInDefaults()
        {
            RegisterMod("GhostHuntingSong", "Ghost hunting song", true);
            RegisterMod("GhostAIDebug", "Ghost AI Debug", true);
            RegisterMod("GhostBookOrderMod", "Ghost Book Order Mod", true);
            RegisterMod("NavMeshFixer", "NavMesh Fixer", true);
            RegisterMod("PhasmophobiaHelper", "Phasmophobia Helper", true);
            RegisterMod("PrestigeButtonHider", "Prestige Button Hider", true);
        }
    }
}

