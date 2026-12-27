using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader;
using ModKeybinds;
using UnityEngine;
using UnityEngine.InputSystem;
using Key = UnityEngine.InputSystem.Key;

namespace CustomCassettes
{
    /// <summary>
    /// Volume of the tape player for this player only: comma is quieter, period is louder. Custom songs are evened out,
    /// so they all sound equally loud. At the default 100% the game's own tapes keep their normal volume.
    /// Also shows the mod's short messages, such as the name of the song that starts.
    /// </summary>
    public sealed class TapeVolume
    {
        private const string ModId = "CustomCassettes";
        private const int Step = 10, Default = 100, Max = 400;
        private const float TargetLoudness = 0.1f; // average level (RMS, -20 dB) of a custom song at 100%
        private const float TypicalLoudness = 0.28f; // of a modern song, for files that can't be measured
        private const float RepeatDelay = 0.4f, RepeatInterval = 0.08f, LabelTime = 2f, MessageTime = 6f;

        private static readonly Dictionary<IntPtr, float> Loudness = new();
        private readonly HashSet<IntPtr> _missing = new(); // silent clips, for songs this player doesn't have

        private readonly MelonPreferences_Entry<int> _percent;
        private sealed class Machine { public AudioSource Source; public float Usual; public IntPtr Playing; }
        private readonly List<Machine> _machines = new();
        private float _nextRepeat, _labelUntil;
        private bool _changed;
        private string _label;

        public TapeVolume(MelonPreferences_Category category)
        {
            _percent = category.CreateEntry("Volume", Default, "Tape volume (0-400, normal is 100)");
            KeybindHelper.RegisterKeybind(ModId, "Custom Cassettes", "VolumeDown", "Tapes Quieter", Key.Comma);
            KeybindHelper.RegisterKeybind(ModId, "Custom Cassettes", "VolumeUp", "Tapes Louder", Key.Period);
        }

        public Dictionary<string, object> MenuRow() => ModShared.MenuRow.Choice("Tape volume", _percent.Value + "%",
            Core.Steps(new[] { 0, 25, 50, 75, 100, 150, 200, 300, 400 }, _percent.Value, "%"), v =>
            {
                _percent.Value = int.Parse(v.TrimEnd('%'));
                MelonPreferences.Save();
            }, "How loud the tapes are. Only for you; 100% is normal");

        /// <summary>The cassette players of this level.</summary>
        public void Use(List<CassettePlayer> players)
        {
            _machines.Clear();
            foreach (CassettePlayer player in players)
                if (player.cassetteAudioSource is { } source && source != null) _machines.Add(new Machine { Source = source, Usual = source.volume });
        }

        public void Forget() => _machines.Clear();

        public void Update()
        {
            if (_machines.Count == 0) return;
            int direction = Held("VolumeUp", Key.Period) - Held("VolumeDown", Key.Comma);
            bool pressed = KeybindHelper.WasPressed(ModId, "VolumeUp", Key.Period) || KeybindHelper.WasPressed(ModId, "VolumeDown", Key.Comma);
            if (direction != 0 && (pressed || Time.unscaledTime >= _nextRepeat))
            {
                _nextRepeat = Time.unscaledTime + (pressed ? RepeatDelay : RepeatInterval);
                _percent.Value = Math.Clamp(_percent.Value + direction * Step, 0, Max);
                Show($"Tape volume: {_percent.Value}%", LabelTime);
                _changed = true;
            }
            else if (_changed && direction == 0)
            {
                _changed = false;
                MelonPreferences.Save();
            }

            foreach (Machine machine in _machines)
            {
                AudioSource source = machine.Source;
                if (source == null) continue;
                AudioClip clip = source.clip;
                ShowSong(machine, clip);
                float volume = Math.Min(1f, machine.Usual * Evenness(clip) * Math.Clamp(_percent.Value, 0, Max) / 100f);
                if (Math.Abs(source.volume - volume) > 0.001f) source.volume = volume;
            }
        }

        public void Draw()
        {
            if (Time.unscaledTime > _labelUntil) return;
            ThemedMessage.Draw(_label, 160f, 240f);
        }

        /// <summary>Shows a message at the bottom of the screen for a few seconds.</summary>
        public void Show(string text, float seconds = MessageTime)
        {
            _label = text;
            _labelUntil = Time.unscaledTime + seconds;
        }

        public void ClearMissing() => _missing.Clear();

        public void AddMissing(AudioClip silence) => _missing.Add(silence.Pointer);

        /// <summary>All tapes have the same label, so the name of a custom song is shown when it starts.</summary>
        private void ShowSong(Machine machine, AudioClip clip)
        {
            IntPtr playing = clip == null || !machine.Source.isPlaying ? IntPtr.Zero : clip.Pointer;
            if (playing == machine.Playing) return;
            machine.Playing = playing;
            if (playing == IntPtr.Zero) return;
            if (_missing.Contains(playing)) Show($"You don't have the song '{Readable(clip.name)}', so this tape is silent for you");
            else if (Loudness.ContainsKey(playing)) Show($"Now playing: {Readable(clip.name)}");
        }

        /// <summary>The song name without what video downloaders add: "Song (Audio) [FdBqOCS8LmM]" becomes "Song".</summary>
        private static string Readable(string name)
        {
            string text = Regex.Replace(name, @"\s*\[[\w-]{11}\]$|\s*\((Official [^)]*|Audio)\)", "");
            return text == "" ? name : text;
        }

        /// <summary>What brings a custom song to the shared level. The game's own tapes are left as they are.</summary>
        private static float Evenness(AudioClip clip) =>
            clip != null && Loudness.TryGetValue(clip.Pointer, out float loudness) ? TargetLoudness / loudness : 1f;

        private static int Held(string action, Key key)
        {
            Keyboard keyboard = Keyboard.current;
            key = KeybindHelper.GetKey(ModId, action, key);
            return keyboard != null && key != Key.None && keyboard[key].isPressed ? 1 : 0;
        }

        /// <summary>Measures how loud a custom song is. Returns the average level; quiet parts don't count.</summary>
        public static float Measure(AudioClip clip)
        {
            const int frames = 4096;
            float loudness = TypicalLoudness;
            var buffer = new Il2CppStructArray<float>(frames * clip.channels);
            double sum = 0;
            int blocks = 0;
            for (int at = 0; at + frames <= clip.samples; at += Math.Max(frames, clip.frequency / 4))
            {
                if (!clip.GetData(buffer, at)) break;
                float[] samples = buffer;
                double power = 0;
                foreach (float sample in samples) power += sample * sample;
                power /= samples.Length;
                if (power < 0.0001) continue; // below -40 dB
                sum += power;
                blocks++;
            }
            if (blocks > 0) loudness = (float)Math.Sqrt(sum / blocks);
            Loudness[clip.Pointer] = loudness;
            return loudness;
        }
    }
}
