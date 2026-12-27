using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using MelonLoader.Utils;

namespace ModToggles
{
    /// <summary>
    /// A mod's on/off switch: Mod Manager's when that mod is there, otherwise the choice saved in UserData/ModToggles.json.
    /// Mod Manager finds this class by its name, so keep that.
    /// </summary>
    internal static class ModToggleHelper
    {
        private const long ReadAgainMs = 2000;
        private static readonly string ConfigPath = Path.Combine(MelonEnvironment.UserDataDirectory, "ModToggles.json");
        private static readonly Dictionary<string, Action<bool>> Callbacks = new(StringComparer.OrdinalIgnoreCase);

        private static Func<string, bool, bool> _isEnabled;
        private static Action<string, bool, bool> _setEnabled;
        private static Action<string, string, bool, Action<bool>> _register;

        private static Dictionary<string, bool> _saved = new(StringComparer.OrdinalIgnoreCase);
        private static DateTime _savedAt;
        private static long _nextRead;

        public static bool IsEnabled(string modId, bool defaultState = true)
        {
            if (Connect(false)) return _isEnabled(modId, defaultState);
            Read(false);
            return _saved.TryGetValue(modId, out bool on) ? on : defaultState;
        }

        public static void SetEnabled(string modId, bool enabled)
        {
            if (Connect(true))
            {
                _setEnabled(modId, enabled, true); // tells the mod itself
                return;
            }
            NotifyLocalStateChanged(modId, enabled);
            Read(true);
            _saved[modId] = enabled;
            try
            {
                File.WriteAllText(ConfigPath, JsonSerializer.Serialize(_saved, new JsonSerializerOptions { WriteIndented = true }));
                _savedAt = File.GetLastWriteTimeUtc(ConfigPath);
            }
            catch (Exception ex)
            {
                ModLog.ErrorOnce($"The on/off choice can't be saved, so it is gone after a restart: {ex.Message}");
            }
        }

        /// <param name="onStateChanged">Called when the player switches the mod, not at the start.</param>
        public static void Register(string modId, string displayName, bool defaultState, Action<bool> onStateChanged)
        {
            if (onStateChanged != null) Callbacks[modId] = onStateChanged;
            if (Connect(true)) _register(modId, displayName, defaultState, onStateChanged);
        }

        public static void NotifyLocalStateChanged(string modId, bool enabled)
        {
            if (!Callbacks.TryGetValue(modId, out Action<bool> callback)) return;
            try
            {
                callback(enabled);
            }
            catch (Exception ex)
            {
                ModLog.Error($"Switching {(enabled ? "on" : "off")} went wrong: {ex}");
            }
        }

        private static bool Connect(bool now)
        {
            if (_register != null) return true;
            Type manager = ManagerLink.Find("ModToggleManager", now);
            if (manager == null) return false;
            const BindingFlags open = BindingFlags.Public | BindingFlags.Static;
            MethodInfo get = manager.GetMethod("IsModEnabled", open, null, new[] { typeof(string), typeof(bool) }, null);
            MethodInfo set = manager.GetMethod("SetModEnabled", open, null, new[] { typeof(string), typeof(bool), typeof(bool) }, null);
            MethodInfo register = manager.GetMethod("RegisterMod", open, null, new[] { typeof(string), typeof(string), typeof(bool), typeof(Action<bool>) }, null);
            if (get == null || set == null || register == null) return false;
            _isEnabled = (Func<string, bool, bool>)Delegate.CreateDelegate(typeof(Func<string, bool, bool>), get);
            _setEnabled = (Action<string, bool, bool>)Delegate.CreateDelegate(typeof(Action<string, bool, bool>), set);
            _register = (Action<string, string, bool, Action<bool>>)Delegate.CreateDelegate(typeof(Action<string, string, bool, Action<bool>>), register);
            return true;
        }

        /// <summary>Looks at the file again at most every two seconds: this may be asked every frame.</summary>
        private static void Read(bool now)
        {
            if (!now && Environment.TickCount64 < _nextRead) return;
            _nextRead = Environment.TickCount64 + ReadAgainMs;
            try
            {
                if (!File.Exists(ConfigPath)) return;
                DateTime written = File.GetLastWriteTimeUtc(ConfigPath);
                if (written == _savedAt) return;
                _savedAt = written;
                var saved = JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(ConfigPath));
                if (saved != null) _saved = new Dictionary<string, bool>(saved, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                ModLog.ErrorOnce($"UserData/ModToggles.json can't be read, so the usual on/off choices are used: {ex.Message}");
            }
        }
    }
}
