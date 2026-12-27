using GhostHuntingSong.Game;
using System;
using System.Collections.Generic;
using System.Linq;
using GhostHuntingSong.Lighting;
using MelonLoader;
using ModKeybinds;
using ModToggles;
using UnityEngine;
using Key = UnityEngine.InputSystem.Key;

[assembly: MelonInfo(typeof(GhostHuntingSong.Core), "Ghost hunting song", PackVersion.Number, "TheFridge")]
[assembly: MelonGame("Kinetic Games", "Phasmophobia")]

namespace GhostHuntingSong
{
    /// <summary>
    /// The ghost plays a song while it hunts, and the house lights follow it. The songs and their light colours come
    /// from the same folder as the cassette tapes. Formerly "Caramel Dansen".
    /// </summary>
    public class Core : MelonMod
    {
        public const string ModId = "GhostHuntingSong", ModName = "Ghost hunting song";

        private static bool _armedForNextHunt;

        private readonly HuntDetector _hunt = new();
        private readonly LightShow _lights = new();
        private SongLibrary _songs;
        private SongVolume _volume;
        private GhostAudio _audio;
        private MelonPreferences_Entry<string> _lightMode;
        private bool _enabled, _playAllowed = true, _lightsFailed;
        private float _nextShare;

        /// <summary>Used by the Twitch mod: only play in hunts it asked for with <see cref="ArmForNextHunt"/>.</summary>
        public static bool SuppressNormalHunts { get; set; }

        public static void ArmForNextHunt() => _armedForNextHunt = true;

        public override void OnInitializeMelon()
        {
            ModLog.Start(LoggerInstance);
            ModTheme.Start(MelonLoader.Utils.MelonEnvironment.UserDataDirectory);
            var category = MelonPreferences.CreateCategory(ModId, ModName);
            _songs = new SongLibrary(category);
            _volume = new SongVolume(category);
            _audio = new GhostAudio();
            string[] modes = { LightShow.Flash, LightShow.Steady, LightShow.Off };
            _lightMode = category.CreateEntry("Lights", LightShow.Flash, "Lights during a hunt (" + string.Join(" / ", modes) + ")");
            if (!modes.Contains(_lightMode.Value))
            {
                // Someone who changed this setting may not be able to stand flashes, so a typing mistake doesn't mean flashing.
                ModLog.Warning($"The Lights setting '{_lightMode.Value}' isn't one of: {string.Join(", ", modes)}. Using '{LightShow.Steady}'.");
                _lightMode.Value = LightShow.Steady;
            }
            ModMenuLink.RegisterSettings(ModId, () => new List<Dictionary<string, object>>
            {
                _songs.MenuRow(),
                MenuRow.Choice("Lights during a hunt", _lightMode.Value, modes, mode =>
                {
                    _lightMode.Value = mode;
                    MelonPreferences.Save();
                }, "Sensitive to flashing lights? Choose Calm or Off. The game's own flickering stays. Only for you"),
                _volume.MenuRow()
            });

            ModToggleHelper.Register(ModId, ModName, true, SetModEnabled);
            _enabled = ModToggleHelper.IsEnabled(ModId, true);
            KeybindHelper.RegisterKeybind(ModId, ModName, "ToggleMod", "Ghost Song On/Off", Key.Numpad9);
            KeybindHelper.RegisterKeybind(ModId, ModName, "StaticLights", "Warm House Lights", Key.Numpad6);

            _hunt.OnHuntEnded += () =>
            {
                _armedForNextHunt = false;
                _songs.ClearNext();
                _lights.Stop();
                _lightsFailed = false;
            };
            TwitchCommand.Register(_songs);
        }

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            _armedForNextHunt = false;
            _songs.ClearNext();
            _hunt.Reset();
            _audio.Stop();
            _lights.Clear();
        }

        public override void OnUpdate()
        {
            if (KeybindHelper.WasPressed(ModId, "ToggleMod", Key.Numpad9))
            {
                ModToggleHelper.SetEnabled(ModId, !_enabled);
                _volume.Show(_enabled ? "Ghost song: on" : "Ghost song: off");
            }
            if (_enabled && KeybindHelper.WasPressed(ModId, "StaticLights", Key.Numpad6))
            {
                if (_hunt.OnMap) _lights.ApplyWarmLight();
                _volume.Show(_hunt.OnMap ? "All house lights are on and warm" : "Warm house lights only work on a map");
            }
            _songs.Update();
            if (Time.unscaledTime >= _nextShare)
            {
                // With friends the host decides, so a hunt a viewer asked for has music for everyone.
                _nextShare = Time.unscaledTime + 0.25f;
                // None or the Twitch mod's setting turns off normal hunts; a hunt a viewer asked for still plays.
                _playAllowed = SongLibrary.SharedPlay((!SuppressNormalHunts && !_songs.Off) || _armedForNextHunt);
            }
            if (_enabled) _volume.Update();
            _hunt.Update();
        }

        public override void OnLateUpdate()
        {
            Song song = _songs.Current;
            bool play = _enabled && _hunt.IsHunting && _playAllowed;
            _audio.Update(play ? song : null, _hunt, _volume.Level);
            // Without music, or when a short song ends before the hunt, the house gets its own lights back.
            if (!play || song == null || _lightsFailed || _lightMode.Value == LightShow.Off || !_audio.IsPlaying)
            {
                _lights.Stop();
                return;
            }
            try
            {
                GameObject ghost = _hunt.Ghost;
                _lights.Update(song, _audio.Time, ghost != null ? ghost.transform.position : null, _lightMode.Value == LightShow.Steady);
            }
            catch (Exception ex)
            {
                _lightsFailed = true;
                ModLog.Error($"The light show stopped for this hunt; the music goes on. {ex}");
                _lights.Stop();
            }
        }

        public override void OnGUI() => _volume.Draw();

        public void SetModEnabled(bool enabled)
        {
            _enabled = enabled;
            if (!enabled) _lights.Stop();
        }
    }
}
