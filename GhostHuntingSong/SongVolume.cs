using System;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;
using ModKeybinds;
using UnityEngine;
using UnityEngine.InputSystem;
using Key = UnityEngine.InputSystem.Key;

namespace GhostHuntingSong
{
    /// <summary>Volume of the ghost's song for this player only. Works like the tape volume of Custom Cassettes.</summary>
    public sealed class SongVolume
    {
        private const int Step = 10, Default = 100, Max = 400;
        private const float RepeatDelay = 0.4f, RepeatInterval = 0.08f, LabelTime = 2f;

        private readonly MelonPreferences_Entry<int> _percent;
        private float _nextRepeat, _labelUntil;
        private string _label;
        private bool _changed;

        /// <summary>1 is normal.</summary>
        public float Level => Math.Clamp(_percent.Value, 0, Max) / 100f;

        public SongVolume(MelonPreferences_Category category)
        {
            _percent = category.CreateEntry("Volume", Default, "Song volume (0-400, normal is 100)");
            KeybindHelper.RegisterKeybind(Core.ModId, Core.ModName, "VolumeDown", "Ghost Song Quieter", Key.PageDown);
            KeybindHelper.RegisterKeybind(Core.ModId, Core.ModName, "VolumeUp", "Ghost Song Louder", Key.PageUp);
        }

        public Dictionary<string, object> MenuRow() => ModShared.MenuRow.Choice("Song volume", _percent.Value + "%", Options(), value =>
        {
            if (!int.TryParse(value.TrimEnd('%'), out int percent)) return;
            _percent.Value = Math.Clamp(percent, 0, Max);
            MelonPreferences.Save();
        }, "How loud the song is. Only for you; 100% is normal");

        /// <summary>A few useful steps for the menu, and the current value when the keys set another one.</summary>
        private string[] Options() => new[] { 0, 10, 25, 50, 75, 100, 125, 150, 200, 300, 400, _percent.Value }
            .Distinct().OrderBy(p => p).Select(p => p + "%").ToArray();

        /// <summary>Shows a short message at the bottom of the screen.</summary>
        public void Show(string text)
        {
            _label = text;
            _labelUntil = Time.unscaledTime + LabelTime;
        }

        public void Update()
        {
            int direction = Held("VolumeUp", Key.PageUp) - Held("VolumeDown", Key.PageDown);
            bool pressed = KeybindHelper.WasPressed(Core.ModId, "VolumeUp", Key.PageUp) || KeybindHelper.WasPressed(Core.ModId, "VolumeDown", Key.PageDown);
            if (direction != 0 && (pressed || Time.unscaledTime >= _nextRepeat))
            {
                _nextRepeat = Time.unscaledTime + (pressed ? RepeatDelay : RepeatInterval);
                _percent.Value = Math.Clamp(_percent.Value + direction * Step, 0, Max);
                Show($"Ghost song volume: {_percent.Value}%");
                _changed = true;
            }
            else if (_changed && direction == 0)
            {
                _changed = false;
                MelonPreferences.Save();
            }
        }

        public void Draw()
        {
            if (_label == null || Time.unscaledTime > _labelUntil) return;
            ThemedMessage.Draw(_label, 210f, 460f);
        }

        private static int Held(string action, Key key)
        {
            Keyboard keyboard = Keyboard.current;
            key = KeybindHelper.GetKey(Core.ModId, action, key);
            return keyboard != null && key != Key.None && keyboard[key].isPressed ? 1 : 0;
        }
    }
}
