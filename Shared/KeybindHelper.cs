using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using MelonLoader.Utils;
using UnityEngine.InputSystem;

namespace ModKeybinds
{
    /// <summary>
    /// A mod's keys: the ones chosen in Mod Manager when that mod is there, otherwise those saved in UserData/ModKeybinds.json.
    /// </summary>
    internal static class KeybindHelper
    {
        private const long ReadAgainMs = 2000;
        private static readonly string ConfigPath = Path.Combine(MelonEnvironment.UserDataDirectory, "ModKeybinds.json");

        private static Func<string, string, Key, Key> _getKey;
        private static Action<string, string, string, string, Key> _register;
        private static Func<bool> _isTyping;

        private static readonly Dictionary<(string mod, string action), Key> Saved = new();
        private static DateTime _savedAt;
        private static long _nextRead;

        public static void RegisterKeybind(string modId, string modName, string actionId, string actionName, Key defaultKey)
        {
            if (Connect(true)) _register(modId, modName, actionId, actionName, defaultKey);
        }

        public static Key GetKey(string modId, string actionId, Key defaultKey)
        {
            if (Connect(false)) return _getKey(modId, actionId, defaultKey);
            Read();
            return Saved.TryGetValue((modId, actionId), out Key key) ? key : defaultKey;
        }

        public static bool WasPressed(string modId, string actionId, Key defaultKey)
        {
            Keyboard keyboard = Keyboard.current;
            // While a text field in Mod Manager's menu has the keyboard, letters are not hotkeys.
            if (keyboard == null || Connect(false) && _isTyping()) return false;
            Key key = GetKey(modId, actionId, defaultKey);
            if (key == Key.None) return false;
            try
            {
                return keyboard[key].wasPressedThisFrame;
            }
            catch (Exception)
            {
                return false; // a saved name can be of a key that this keyboard doesn't have
            }
        }

        public static string GetKeyLabel(string modId, string actionId, Key defaultKey)
        {
            Key key = GetKey(modId, actionId, defaultKey);
            return key switch
            {
                Key.None => "None",
                Key.Digit0 => "0",
                >= Key.Digit1 and <= Key.Digit9 => (key - Key.Digit1 + 1).ToString(),
                >= Key.Numpad0 and <= Key.Numpad9 => "Num " + (key - Key.Numpad0),
                Key.NumpadPlus => "Num +",
                Key.NumpadMinus => "Num -",
                Key.NumpadMultiply => "Num *",
                Key.NumpadDivide => "Num /",
                Key.NumpadEquals => "Num =",
                _ => key.ToString()
            };
        }

        private static bool Connect(bool now)
        {
            if (_isTyping != null) return true;
            Type manager = ManagerLink.Find("KeybindManager", now);
            if (manager == null) return false;
            const BindingFlags open = BindingFlags.Public | BindingFlags.Static;
            MethodInfo get = manager.GetMethod("GetKey", open, null, new[] { typeof(string), typeof(string), typeof(Key) }, null);
            MethodInfo register = manager.GetMethod("RegisterKeybind", open, null, new[] { typeof(string), typeof(string), typeof(string), typeof(string), typeof(Key) }, null);
            MethodInfo typing = manager.GetProperty("IsTyping", open)?.GetGetMethod();
            if (get == null || register == null || typing == null) return false;
            _getKey = (Func<string, string, Key, Key>)Delegate.CreateDelegate(typeof(Func<string, string, Key, Key>), get);
            _register = (Action<string, string, string, string, Key>)Delegate.CreateDelegate(typeof(Action<string, string, string, string, Key>), register);
            _isTyping = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), typing);
            return true;
        }

        /// <summary>Looks at the file again at most every two seconds: keys are asked every frame.</summary>
        private static void Read()
        {
            if (Environment.TickCount64 < _nextRead) return;
            _nextRead = Environment.TickCount64 + ReadAgainMs;
            try
            {
                if (!File.Exists(ConfigPath)) return;
                DateTime written = File.GetLastWriteTimeUtc(ConfigPath);
                if (written == _savedAt) return;
                _savedAt = written;
                var mods = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(ConfigPath));
                if (mods == null) return;
                Saved.Clear();
                foreach (var (mod, actions) in mods)
                    foreach (var (action, name) in actions)
                        if (Enum.TryParse(name, true, out Key key)) Saved[(mod, action)] = key;
            }
            catch (Exception ex)
            {
                ModLog.ErrorOnce($"UserData/ModKeybinds.json can't be read, so the usual keys are used: {ex.Message}");
            }
        }
    }
}
