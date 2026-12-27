using System;
using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GhostHuntingSong.Lighting
{
    /// <summary>
    /// Changes the house lights during a hunt: a colour cycle for rainbow songs; for all others the lights are off, and
    /// every beat switches them on in the next colour, after which they fade back to off. Only lights within the ghost's
    /// electronics range take part, like the lights a hunting ghost makes flicker; the rest of the house stays as it was,
    /// which keeps the frame rate steady. Puts the lights back afterwards.
    /// </summary>
    public sealed class LightShow
    {
        /// <summary>The choices on the settings page.</summary>
        public const string Flash = "Flash on the beat", Steady = "Calm, no flashing", Off = "Off";

        private const float SteadyRainbowSpeed = 0.06f, SteadyColorTime = 5f;
        private const float RangeMargin = 1f; // a light at the edge doesn't switch back and forth while the ghost stands there
        private const float Intensity = 2f, RainbowSpeed = 0.4f;
        private const float FlashHold = 0.06f, FlashFade = 0.12f, OffBelow = 0.03f;
        /// <summary>A hunting ghost disturbs electronics within 10 metres.</summary>
        private const float ElectronicsRange = 10f;
        private const float MinFlashGap = 0.35f; // never three flashes or more per second, see SongAnalyzer.MinGap

        private readonly List<ManagedLight> _lights = new();
        private readonly List<Vector3> _positions = new(); // the house lights don't move
        private Song _song;
        private Color _flashColor;
        private float _hue, _flashTime = -10f;
        private int _beat = -1;
        private bool _running;
        private static bool _reportedLamps;

        /// <summary>Lights near the ghost follow the song; lights it moved away from get their own light back.</summary>
        public void Update(Song song, float time, Vector3? ghost, bool steady)
        {
            if (!_running) Start();
            bool rainbow = song.Colors.Rainbow;
            Color rainbowColor = default;
            if (steady) _flashColor = SteadyColor(song.Colors);
            else if (rainbow)
            {
                _hue = (_hue + RainbowSpeed * Time.deltaTime) % 1f;
                rainbowColor = Color.HSVToRGB(_hue, 1f, 1f);
            }
            else UpdateFlash(song, time);

            float flash = steady ? 1f : FlashLevel;
            for (int i = 0; i < _lights.Count; i++)
            {
                ManagedLight light = _lights[i];
                float range = light.HasCapturedState ? ElectronicsRange + RangeMargin : ElectronicsRange;
                if (ghost == null || (_positions[i] - ghost.Value).sqrMagnitude > range * range)
                {
                    if (light.HasCapturedState) light.ResetToOriginal();
                    continue;
                }
                if (!light.HasCapturedState) light.CaptureState();
                if (rainbow && !steady) light.UpdateRainbow(Time.deltaTime, rainbowColor, Intensity);
                else if (flash < OffBelow) light.Off();
                else light.Set(_flashColor, Intensity * flash);
            }
        }

        /// <summary>The song's colours without any flashing: they slowly fade into each other.</summary>
        private Color SteadyColor(SongColors colors)
        {
            if (colors.Rainbow)
            {
                _hue = (_hue + SteadyRainbowSpeed * Time.deltaTime) % 1f;
                return Color.HSVToRGB(_hue, 1f, 1f);
            }
            float at = Time.unscaledTime / SteadyColorTime;
            int index = (int)at;
            return Color.Lerp(colors.Colors[index % colors.Colors.Length], colors.Colors[(index + 1) % colors.Colors.Length], at - index);
        }

        /// <summary>Full colour for a moment on the beat, then down to off.</summary>
        private float FlashLevel
        {
            get
            {
                float since = Time.unscaledTime - _flashTime;
                return since <= FlashHold ? 1f : Mathf.Exp(-(since - FlashHold) / FlashFade);
            }
        }

        private void UpdateFlash(Song song, float time)
        {

            int beat = Array.BinarySearch(song.Beats, time);
            if (beat < 0) beat = ~beat - 1; // the last beat before now
            if (beat != _beat || song != _song)
            {
                _beat = beat;
                _song = song;
                // Also limited here, because switching songs or a loop can bring two beats close together.
                if (beat >= 0 && Time.unscaledTime - _flashTime >= MinFlashGap)
                {
                    _flashTime = Time.unscaledTime;
                    _flashColor = song.Colors.Colors[beat % song.Colors.Colors.Length];
                }
            }
        }

        public void Stop()
        {
            if (!_running) return;
            _running = false;
            foreach (ManagedLight light in _lights) light.ResetToOriginal();
        }

        public void Clear()
        {
            Stop();
            _lights.Clear();
            _positions.Clear();
        }

        public void ApplyWarmLight()
        {
            FindLights();
            Color warm = Color.HSVToRGB(60f / 360f, 0.15f, 1f);
            foreach (ManagedLight light in _lights)
            {
                if (light.LightComponent == null || !light.LightComponent.gameObject.activeInHierarchy) continue;
                light.LightComponent.enabled = true;
                light.LightComponent.color = warm;
            }
        }

        private void Start()
        {
            FindLights();
            _flashColor = Color.black;
            _song = null;
            _running = true;
        }

        private void FindLights()
        {
            if (_running) return;
            _lights.Clear();
            _positions.Clear();
            Dictionary<IntPtr, LightSource> lamps = FindLamps();
            foreach (Light light in Object.FindObjectsOfType<Light>(true))
                if (!ShouldSkip(light))
                {
                    _lights.Add(new ManagedLight(light, lamps.GetValueOrDefault(light.Pointer)));
                    _positions.Add(light.transform.position);
                }
        }

        /// <summary>The game's lamps by their light, to give lights back the way the game wants them.</summary>
        private static Dictionary<IntPtr, LightSource> FindLamps()
        {
            var lamps = new Dictionary<IntPtr, LightSource>();
            try
            {
                foreach (LightSource lamp in Object.FindObjectsOfType<LightSource>(true))
                    if (lamp.lightSource != null) lamps[lamp.lightSource.Pointer] = lamp;
            }
            catch (Exception ex)
            {
                if (!_reportedLamps) ModLog.Error($"Could not read the house's lamps. After a hunt, a light may not match its switch until you use it: {ex.Message}");
                _reportedLamps = true;
            }
            return lamps;
        }

        /// <summary>Player lights, equipment such as flashlights, the truck and the moon keep their own light.</summary>
        private static bool ShouldSkip(Light light)
        {
            if (light.name is "PCHeadLight" or "PCAreaLight" or "Directional Light" or "DirectionalLight" or "Headlight") return true;
            if (light.GetComponentInParent<Equipment>(true) != null) return true;
            for (Transform t = light.transform; t != null; t = t.parent)
                if (t.name is "MediumTruck01_Anim" or "AREA_Truck") return true;
            return false;
        }
    }
}
