using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MelonLoader.Utils;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ModManager
{
    public class KeybindEntry
    {
        public string ModId { get; set; } = "";
        public string ModName { get; set; } = "";
        public string ActionId { get; set; } = "";
        public string ActionName { get; set; } = "";
        public Key DefaultKey { get; set; } = Key.None;
        public Key CurrentKey { get; set; } = Key.None;

        /// <summary>Known from this file or the saved keys, so the mod itself may not be installed.</summary>
        public bool BuiltIn { get; set; }
    }

    public static class KeybindManager
    {
        private static readonly string ConfigPath = Path.Combine(MelonEnvironment.UserDataDirectory, "ModKeybinds.json");
        private sealed class ModActionKeyComparer : IEqualityComparer<(string ModId, string ActionId)>
        {
            public static readonly ModActionKeyComparer Instance = new();

            public bool Equals((string ModId, string ActionId) x, (string ModId, string ActionId) y)
            {
                return string.Equals(x.ModId, y.ModId, StringComparison.OrdinalIgnoreCase) &&
                       string.Equals(x.ActionId, y.ActionId, StringComparison.OrdinalIgnoreCase);
            }

            public int GetHashCode((string ModId, string ActionId) obj)
            {
                return HashCode.Combine(
                    StringComparer.OrdinalIgnoreCase.GetHashCode(obj.ModId ?? string.Empty),
                    StringComparer.OrdinalIgnoreCase.GetHashCode(obj.ActionId ?? string.Empty));
            }
        }

        private static readonly List<KeybindEntry> _entries = new();
        private static readonly Dictionary<(string ModId, string ActionId), KeybindEntry> _lookup = new(ModActionKeyComparer.Instance);
        private static readonly Key[] _allKeys;

        static KeybindManager()
        {
            _allKeys = Enum.GetValues<Key>();
            RegisterBuiltInDefaults();
            Load();
            foreach (var entry in _entries) entry.BuiltIn = true;
        }

        public static IReadOnlyList<KeybindEntry> Entries => _entries;
        public static IReadOnlyList<Key> AllKeys => _allKeys;

        public static void RegisterKeybind(string modId, string modName, string actionId, string actionName, Key defaultKey)
        {
            var key = (modId, actionId);
            if (_lookup.TryGetValue(key, out var existing))
            {
                existing.ModName = modName;
                existing.ActionName = actionName;
                existing.DefaultKey = defaultKey;
                existing.BuiltIn = false;
                return;
            }

            var entry = new KeybindEntry
            {
                ModId = modId,
                ModName = modName,
                ActionId = actionId,
                ActionName = actionName,
                DefaultKey = defaultKey,
                CurrentKey = defaultKey
            };

            _entries.Add(entry);
            _lookup[key] = entry;
        }

        private static int _blockedUntil = -1;

        /// <summary>True while the player types a text or picks a new key in the menu. Other mods read this by reflection.</summary>
        public static bool IsTyping => Time.frameCount <= _blockedUntil;

        /// <summary>
        /// Called every frame while the menu listens to the keyboard: mods then see no key, so typing an "r" doesn't
        /// start a timer. One frame longer, because other mods may look after the menu did.
        /// </summary>
        internal static void CaptureKeys() => _blockedUntil = Time.frameCount + 1;

        public static Key GetKey(string modId, string actionId, Key defaultKey)
        {
            if (_lookup.TryGetValue((modId, actionId), out var entry))
            {
                return IsTyping ? Key.None : entry.CurrentKey;
            }

            // Register dynamically if not seen before
            RegisterKeybind(modId, modId, actionId, actionId, defaultKey);
            return IsTyping ? Key.None : defaultKey;
        }

        public static void SetKey(string modId, string actionId, Key newKey)
        {
            if (_lookup.TryGetValue((modId, actionId), out var entry))
            {
                entry.CurrentKey = newKey;
            }
        }

        public static bool WasPressed(string modId, string actionId, Key defaultKey)
        {
            var kb = Keyboard.current;
            if (kb == null) return false;

            Key key = GetKey(modId, actionId, defaultKey);
            if (key == Key.None) return false;

            try
            {
                var ctrl = kb[key];
                return ctrl != null && ctrl.wasPressedThisFrame;
            }
            catch
            {
                return false;
            }
        }

        public static void Load()
        {
            try
            {
                if (!File.Exists(ConfigPath))
                {
                    Save(); // Save defaults if config doesn't exist yet
                    return;
                }

                string json = File.ReadAllText(ConfigPath);
                var dict = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(json);
                if (dict == null) return;

                foreach (var modPair in dict)
                {
                    string modId = modPair.Key;
                    foreach (var actionPair in modPair.Value)
                    {
                        string actionId = actionPair.Key;
                        string keyStr = actionPair.Value;

                        if (Enum.TryParse<Key>(keyStr, true, out var key))
                        {
                            if (_lookup.TryGetValue((modId, actionId), out var entry))
                            {
                                entry.CurrentKey = key;
                            }
                            else
                            {
                                // Unknown/dynamically loaded mod entry
                                RegisterKeybind(modId, modId, actionId, actionId, key);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                SettingsFiles.CouldNotRead(ConfigPath, ex);
            }
        }

        public static void Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(ConfigPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var dict = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

                foreach (var entry in _entries)
                {
                    if (!dict.TryGetValue(entry.ModId, out var actionDict))
                    {
                        actionDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        dict[entry.ModId] = actionDict;
                    }

                    actionDict[entry.ActionId] = entry.CurrentKey.ToString();
                }

                var options = new JsonSerializerOptions { WriteIndented = true };
                string json = JsonSerializer.Serialize(dict, options);
                File.WriteAllText(ConfigPath, json);
                SettingsFiles.Saved(ConfigPath);
            }
            catch (Exception ex)
            {
                SettingsFiles.CouldNotSave(ConfigPath, ex);
            }
        }

        public static void ResetDefaults()
        {
            foreach (var entry in _entries)
            {
                entry.CurrentKey = entry.DefaultKey;
            }
            Save();
        }

        public static List<KeybindEntry> GetConflicts(KeybindEntry target)
        {
            if (target.CurrentKey == Key.None) return new List<KeybindEntry>();

            return _entries
                .Where(e => e != target && e.CurrentKey == target.CurrentKey)
                .ToList();
        }

        /// <summary>The action in plain words, also when the mod only gave its short name ("ToggleOrder").</summary>
        internal static string NameOf(KeybindEntry entry) => entry.ActionName == entry.ActionId ? ModList.Readable(entry.ActionId) : entry.ActionName;

        public static string FormatKeyName(Key key)
        {
            return key switch
            {
                Key.None => "None",
                Key.Digit0 => "0",
                Key.Digit1 => "1",
                Key.Digit2 => "2",
                Key.Digit3 => "3",
                Key.Digit4 => "4",
                Key.Digit5 => "5",
                Key.Digit6 => "6",
                Key.Digit7 => "7",
                Key.Digit8 => "8",
                Key.Digit9 => "9",
                Key.Numpad0 => "Num 0",
                Key.Numpad1 => "Num 1",
                Key.Numpad2 => "Num 2",
                Key.Numpad3 => "Num 3",
                Key.Numpad4 => "Num 4",
                Key.Numpad5 => "Num 5",
                Key.Numpad6 => "Num 6",
                Key.Numpad7 => "Num 7",
                Key.Numpad8 => "Num 8",
                Key.Numpad9 => "Num 9",
                Key.NumpadPlus => "Num +",
                Key.NumpadMinus => "Num -",
                Key.NumpadMultiply => "Num *",
                Key.NumpadDivide => "Num /",
                Key.NumpadEquals => "Num =",
                Key.NumpadPeriod => "Num .",
                Key.NumpadEnter => "Num Enter",
                Key.PageUp => "Page Up",
                Key.PageDown => "Page Down",
                Key.UpArrow => "Up Arrow",
                Key.DownArrow => "Down Arrow",
                Key.LeftArrow => "Left Arrow",
                Key.RightArrow => "Right Arrow",
                Key.LeftShift => "Left Shift",
                Key.RightShift => "Right Shift",
                Key.LeftCtrl => "Left Ctrl",
                Key.RightCtrl => "Right Ctrl",
                Key.LeftAlt => "Left Alt",
                Key.RightAlt => "Right Alt",
                Key.Equals => "=",
                Key.Minus => "-",
                Key.Backspace => "Backspace",
                Key.Space => "Space",
                Key.Tab => "Tab",
                Key.Enter => "Enter",
                _ => key.ToString()
            };
        }

        public static bool HasKeybind(string modId, string actionId)
        {
            return _lookup.ContainsKey((modId, actionId));
        }

        public static KeybindEntry GetEntry(string modId, string actionId)
        {
            _lookup.TryGetValue((modId, actionId), out var entry);
            return entry;
        }

        private static void RegisterBuiltInDefaults()
        {
            // Phasmophobia Helper
            RegisterKeybind("PhasmophobiaHelper", "Phasmophobia Helper", "ToggleGUI", "Show or hide the overlay", Key.F1);
            RegisterKeybind("PhasmophobiaHelper", "Phasmophobia Helper", "TimerControl", "Timer (Start / Pause / Reset)", Key.R);
            RegisterKeybind("PhasmophobiaHelper", "Phasmophobia Helper", "CycleSpeedMulti", "Ghost speed setting", Key.Numpad0);
            RegisterKeybind("PhasmophobiaHelper", "Phasmophobia Helper", "ToggleMode", "Full or compact view", Key.Minus);
            RegisterKeybind("PhasmophobiaHelper", "Phasmophobia Helper", "ResetBPM", "Clear footstep taps", Key.NumpadDivide);
            RegisterKeybind("PhasmophobiaHelper", "Phasmophobia Helper", "ToggleEventModifier", "Event speed (+15%)", Key.NumpadMultiply);
            RegisterKeybind("PhasmophobiaHelper", "Phasmophobia Helper", "MinionPlus", "Forest Minion (+10%)", Key.NumpadPlus);
            RegisterKeybind("PhasmophobiaHelper", "Phasmophobia Helper", "MinionMinus", "Forest Minion (-10%)", Key.NumpadMinus);

            // Ghost AI Debug
            RegisterKeybind("GhostAIDebug", "Ghost AI Debug", "MasterToggle", "Toggle All Ghost Visuals", Key.F3);

            // Ghost Book Order Mod
            RegisterKeybind("GhostBookOrderMod", "Ghost Book Order Mod", "ToggleOrder", "Ghost order: A to Z or release", Key.F4);
        }
    }
}
