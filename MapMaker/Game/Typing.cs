using System;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MapMaker.Game
{
    /// <summary>
    /// What is typed, as Windows sees it: capitals, Caps Lock, accents and any keyboard layout. Without those messages the keys
    /// themselves are read, as on an American keyboard.
    /// </summary>
    internal static class Typing
    {
        private const float Wait = 0.42f, Again = 0.035f;
        private static readonly StringBuilder Heard = new();
        private static readonly Action<char> Hear = c => { if (!char.IsControl(c) && Heard.Length < 200) Heard.Append(c); };
        private static Il2CppSystem.Action<char> _hear;
        private static Keyboard _from;
        private static bool _works, _failed;
        private static Key _held;
        private static float _next;

        /// <summary>Everything typed since the last call.</summary>
        public static string Take(Keyboard keys, bool shift, bool wanted)
        {
            if (!_failed && (_from == null || _from.Pointer != keys.Pointer))
                try
                {
                    Stop();
                    _hear ??= Hear;
                    keys.add_onTextInput(_hear);
                    _from = keys;
                }
                catch (Exception ex) { _failed = true; Core.Fail("CHECK BAD text comes from the keys only: " + ex.Message); }
            string typed = "";
            if (Heard.Length > 0)
            {
                if (!_works) { _works = true; Core.Log("CHECK OK  the keyboard sends text"); }
                if (wanted) typed = Heard.ToString();
                Heard.Clear();
            }
            else if (!_works && wanted && !keys.ctrlKey.isPressed) typed = FromKeys(keys, shift);
            return typed;
        }

        /// <summary>The editor closes.</summary>
        public static void Stop()
        {
            Heard.Clear();
            if (_from == null) return;
            try { _from.remove_onTextInput(_hear); } catch (Exception) { } // that keyboard is gone
            _from = null;
        }

        /// <summary>Pressed now, or held long enough to count again, as in any text field.</summary>
        public static bool Repeats(Keyboard keys, Key key)
        {
            var button = keys[key];
            if (button.wasPressedThisFrame) { (_held, _next) = (key, Time.realtimeSinceStartup + Wait); return true; }
            if (_held != key) return false;
            if (!button.isPressed) { _held = Key.None; return false; }
            if (Time.realtimeSinceStartup < _next) return false;
            _next = Time.realtimeSinceStartup + Again;
            return true;
        }

        private static string FromKeys(Keyboard keys, bool shift)
        {
            bool Down(Key key) => keys[key].wasPressedThisFrame;
            var typed = new StringBuilder();
            bool big = shift != keys.capsLockKey.isPressed;
            for (Key k = Key.A; k <= Key.Z; k++) if (Down(k)) typed.Append((char)((big ? 'A' : 'a') + (k - Key.A)));
            for (Key k = Key.Digit1; k <= Key.Digit9; k++) if (Down(k)) typed.Append(shift ? "!@#$%^&*("[k - Key.Digit1] : (char)('1' + (k - Key.Digit1)));
            if (Down(Key.Digit0)) typed.Append(shift ? ')' : '0');
            for (Key k = Key.Numpad0; k <= Key.Numpad9; k++) if (Down(k)) typed.Append((char)('0' + (k - Key.Numpad0)));
            if (Down(Key.Minus)) typed.Append(shift ? '_' : '-');
            if (Down(Key.NumpadMinus)) typed.Append('-');
            if (Down(Key.Period) || Down(Key.NumpadPeriod)) typed.Append('.');
            if (Down(Key.Comma)) typed.Append(',');
            if (Down(Key.Quote)) typed.Append(shift ? '"' : '\'');
            if (Down(Key.Slash)) typed.Append(shift ? '?' : '/');
            if (Down(Key.Space)) typed.Append(' ');
            return typed.ToString();
        }
    }
}
