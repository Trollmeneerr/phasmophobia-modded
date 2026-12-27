using System;
using System.Linq;
using MelonLoader;
using UnityEngine.Audio;
using GhostHuntingSong.Game;
using Il2Cpp;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GhostHuntingSong
{
    /// <summary>
    /// Plays the song from where the ghost is. It goes through the sound channel of the ghost's floor, so the game
    /// muffles it on other floors, like it does with the cassette player.
    /// </summary>
    public sealed class GhostAudio
    {
        private const float BaseVolume = 0.25f;
        private const float TargetLoudness = 0.1f; // the level Custom Cassettes evens songs out to
        private const float FadeIn = 1f, FadeOut = 1.5f;
        private const float MinDistance = 2f, MaxDistance = 45f;

        /// <summary>
        /// The longest a hunt lasts: 60 seconds on the largest maps, 20 more for a cursed hunt, and some to spare.
        /// The song starts early enough to never end before that.
        /// </summary>
        private const float LongestHunt = 90f;

        private static readonly System.Random Random = new();

        /// <summary>How long the ghost must be on a new floor before the song follows, so stairs don't make it flap.</summary>
        private const float FloorSettle = 0.25f;
        private const float FloorCrossfade = 0.35f;

        // Two copies of the song play in step. Only the silent one ever changes sound channel, then they crossfade:
        // switching the channel of a playing sound makes a gap.
        private readonly AudioSource[] _sources = new AudioSource[2];
        private readonly AudioMixerGroup[] _groups = new AudioMixerGroup[2];
        private int _active;
        private float _mix = 1f; // how much of the active copy is heard
        private AudioMixerGroup _pending;
        private float _pendingSince;
        private Song _song;
        private float _fade;
        private bool _reportedStop;
        private static bool _reportedFloor;

        private AudioSource Source => _sources[_active];

        public float Time => Source != null ? Source.time : 0f;

        /// <summary>False when a short song ended before the hunt did.</summary>
        public bool IsPlaying => _song != null && Source != null && Source.isPlaying;

        /// <summary>Plays the song, or fades out when there is none. A song starts once per hunt and never loops.</summary>
        public void Update(Song song, HuntDetector hunt, float volume)
        {
            if (song != null && (song != _song || Source == null)) Play(song);
            if (_song == null || Source == null) return;

            float dt = UnityEngine.Time.deltaTime;
            _fade = Mathf.MoveTowards(_fade, song != null ? 1f : 0f, dt / (song != null ? FadeIn : FadeOut));
            if (song == null && _fade <= 0f)
            {
                Stop();
                return;
            }
            if (song != null && !Source.isPlaying && !_reportedStop)
            {
                _reportedStop = true;
                ModLog.Msg($"'{_song.Title}' ended before the hunt did.");
            }

            if (hunt.Ghost != null)
            {
                Vector3 at = hunt.Ghost.transform.position + new Vector3(0f, 1.2f, 0f);
                foreach (AudioSource source in _sources) source.transform.position = at;
                FollowFloor(FloorGroup(hunt), dt);
            }
            else _mix = Mathf.MoveTowards(_mix, 1f, dt / FloorCrossfade);

            float level = Math.Min(1f, BaseVolume * TargetLoudness / _song.Loudness * volume) * _fade;
            // Equal-power crossfade, so the song is as loud halfway through a floor change.
            _sources[_active].volume = level * Mathf.Sin(_mix * Mathf.PI / 2f);
            _sources[1 - _active].volume = level * Mathf.Cos(_mix * Mathf.PI / 2f);
        }

        /// <summary>The sound channel of the ghost's floor, which the game muffles when the player is on another floor.</summary>
        private static AudioMixerGroup FloorGroup(HuntDetector hunt)
        {
            try
            {
                SoundController sound = SoundController.field_Public_Static_SoundController_0;
                AudioMixerGroup group = sound != null ? sound.GetFloorAudioSnapshot(hunt.Ghost.transform.position + new Vector3(0f, 0.5f, 0f)) : null;
                if (group != null) return group;
            }
            catch (Exception ex)
            {
                if (!_reportedFloor) ModLog.Error($"Could not read the ghost's floor, so the song may not be muffled on other floors: {ex.Message}");
                _reportedFloor = true;
            }
            return hunt.GhostSound != null ? hunt.GhostSound.outputAudioMixerGroup : null;
        }

        private void FollowFloor(AudioMixerGroup group, float dt)
        {
            if (_mix < 1f)
            {
                _mix = Mathf.MoveTowards(_mix, 1f, dt / FloorCrossfade);
                return; // one change at a time
            }
            if (group == null || group == _groups[_active])
            {
                _pending = null;
                return;
            }
            if (group != _pending)
            {
                _pending = group;
                _pendingSince = UnityEngine.Time.unscaledTime;
                return;
            }
            if (UnityEngine.Time.unscaledTime - _pendingSince < FloorSettle) return;

            // The silent copy takes the new floor's channel, then becomes the one heard.
            int next = 1 - _active;
            if (_groups[next] != group)
            {
                _groups[next] = group;
                _sources[next].outputAudioMixerGroup = group;
            }
            if (_sources[next].isPlaying && Math.Abs(_sources[next].timeSamples - Source.timeSamples) > Source.clip.frequency / 50)
                _sources[next].timeSamples = Source.timeSamples; // back in step if it ever drifted
            _active = next;
            _mix = 0f;
            _pending = null;
        }

        public void Stop()
        {
            foreach (AudioSource source in _sources)
                if (source != null) source.Stop();
            _song = null;
            _fade = 0f;
        }

        private void Play(Song song)
        {
            if (_sources[0] == null)
                for (int i = 0; i < 2; i++) _sources[i] = CreateSource();
            MenuAudio menu = MenuAudio.field_Public_Static_MenuAudio_0;
            if (menu != null && menu.source != null) menu.source.Stop();

            _song = song;
            _fade = 0f;
            _mix = 1f;
            _pending = null;
            _reportedStop = false;
            float start = StartTime(song);
            int sample = Math.Clamp((int)(start * song.Clip.frequency), 0, Math.Max(0, song.Clip.samples - 1));
            // Both start on the same audio tick, so they stay sample for sample in step.
            double when = AudioSettings.dspTime + 0.1;
            foreach (AudioSource source in _sources)
            {
                source.Stop();
                source.clip = song.Clip;
                source.volume = 0f;
                source.timeSamples = sample;
                source.PlayScheduled(when);
            }
            ModLog.Msg($"'{song.Title}' starts at {start:F1}s of {song.Clip.length:F0}s.");
        }

        /// <summary>
        /// A random beat of the song, early enough that the rest is longer than any hunt, so it never ends or loops in one.
        /// A song shorter than that starts at the beginning.
        /// </summary>
        private static float StartTime(Song song)
        {
            float latest = song.Clip.length - LongestHunt - TwitchAddedHuntSeconds() - FadeOut;
            if (latest <= 0f) return 0f;
            float[] beats = song.Beats.Where(t => t <= latest).ToArray();
            return beats.Length > 0 ? beats[Random.Next(beats.Length)] : (float)(Random.NextDouble() * latest);
        }

        /// <summary>Seconds the Twitch mod added to hunts (!huntduration+), when it is there.</summary>
        private static float TwitchAddedHuntSeconds()
        {
            try
            {
                Type actions = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "TwitchIntegration")?.GetType("TwitchIntegration.GameActions");
                return actions?.GetProperty("AddedHuntDurationSeconds")?.GetValue(null) is int seconds ? seconds : 0f;
            }
            catch
            {
                return 0f;
            }
        }

        private static AudioSource CreateSource()
        {
            var host = new GameObject("GhostHuntingSong");
            Object.DontDestroyOnLoad(host);

            AudioSource source = host.AddComponent<AudioSource>();
            source.loop = false; // starts far enough from the end, see StartTime
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = MinDistance;
            source.maxDistance = MaxDistance;
            source.dopplerLevel = 0f; // the ghost's jumps and uneven frames made the pitch wobble and crackle
            source.priority = 0;
            source.reverbZoneMix = 1.1f; // the most the rooms' own echo can be turned up

            // A little extra echo on top, also where the map has none.
            AudioReverbFilter reverb = host.AddComponent<AudioReverbFilter>();
            reverb.reverbPreset = AudioReverbPreset.User;
            reverb.dryLevel = 0f;
            reverb.room = -1000f;
            reverb.roomHF = -600f;
            reverb.decayTime = 2.2f;
            reverb.decayHFRatio = 0.6f;
            reverb.reflectionsLevel = -1200f;
            reverb.reflectionsDelay = 0.02f;
            reverb.reverbLevel = -200f;
            reverb.reverbDelay = 0.03f;
            reverb.diffusion = 100f;
            reverb.density = 100f;
            return source;
        }
    }
}
