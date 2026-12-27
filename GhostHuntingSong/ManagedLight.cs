using System;
using Il2Cpp;
using UnityEngine;

namespace GhostHuntingSong.Lighting
{
    /// <summary>
    /// Wraps a Unity Light component, caching its pre-hunt state and flicker timing
    /// to eliminate per-frame allocations and dictionary lookups.
    /// </summary>
    public class ManagedLight
    {
        public Light LightComponent { get; }
        public bool OriginalEnabled { get; private set; }
        public Color OriginalColor { get; private set; }
        public float OriginalIntensity { get; private set; }
        public float OriginalRange { get; private set; }
        public bool HasCapturedState { get; private set; }

        public float FlickerTimer { get; set; }
        public float FlickerDuration { get; set; }

        private readonly LightSource _lamp; // the game's own lamp that this light belongs to, or null
        private bool _followedLamp;

        public ManagedLight(Light light, LightSource lamp = null)
        {
            LightComponent = light;
            _lamp = lamp;
            FlickerTimer = 0f;
            FlickerDuration = UnityEngine.Random.Range(1.2f, 3.0f);
            HasCapturedState = false;
        }

        /// <summary>
        /// Captures the light's current state right before rainbow animation begins.
        /// </summary>
        public void CaptureState()
        {
            if (LightComponent == null) return;
            try
            {
                OriginalEnabled = LightComponent.enabled;
                OriginalColor = LightComponent.color;
                OriginalIntensity = LightComponent.intensity;
                OriginalRange = LightComponent.range;
                _followedLamp = _lamp != null && OriginalEnabled == LampShines;
                HasCapturedState = true;
            }
            catch
            {
                // Light may have been destroyed
            }
        }

        /// <summary>
        /// Whether the game itself wants this light on now. The lamp keeps track of that also while the light show
        /// uses its light: Boolean_1 is the lamp being on, Boolean_2 that it's hidden because it is far away.
        /// </summary>
        private bool LampShines => _lamp.field_Private_Boolean_1 && !_lamp.field_Private_Boolean_2;

        /// <summary>
        /// Gives the light back: its own color, intensity and range, and on or off as the game wants it now. Someone
        /// may have used the switch or the breaker since, and it may have been captured halfway through a flicker.
        /// </summary>
        public void ResetToOriginal()
        {
            if (LightComponent == null || !HasCapturedState) return;
            try
            {
                LightComponent.enabled = OriginalEnabled;
                LightComponent.color = OriginalColor;
                LightComponent.intensity = OriginalIntensity;
                LightComponent.range = OriginalRange;
                if (_followedLamp && _lamp != null)
                {
                    LightComponent.enabled = LampShines;
                    // Boolean_3 is the game still flickering it; a lamp that pulses sets its own brightness.
                    if (!_lamp.field_Private_Boolean_3 && _lamp.lightPulse == null && _lamp.field_Private_Single_0 > 0f) LightComponent.intensity = _lamp.field_Private_Single_0;
                }
            }
            catch
            {
                // Light may have been destroyed or unloaded
            }
            finally
            {
                HasCapturedState = false;
            }
        }

        /// <summary>Switches the light off, between two beats.</summary>
        public void Off()
        {
            if (LightComponent != null && LightComponent.enabled) LightComponent.enabled = false;
        }

        /// <summary>Turns the light on with this color and intensity.</summary>
        public void Set(Color color, float intensity)
        {
            if (LightComponent == null || !LightComponent.gameObject.activeInHierarchy) return;
            LightComponent.enabled = true;
            LightComponent.color = color;
            LightComponent.intensity = intensity;
        }

        /// <summary>
        /// Updates the light's flicker animation and applies the rainbow color.
        /// </summary>
        public void UpdateRainbow(float deltaTime, Color rainbowColor, float targetIntensity)
        {
            if (LightComponent == null) return;

            try
            {
                if (!LightComponent.gameObject.activeInHierarchy) return;

                FlickerTimer += deltaTime;
                if (FlickerTimer >= FlickerDuration)
                {
                    FlickerTimer = 0f;
                    FlickerDuration = UnityEngine.Random.Range(1.2f, 3.0f);
                }

                bool shouldBeOn = FlickerTimer < (FlickerDuration * 0.85f);

                LightComponent.enabled = shouldBeOn;
                LightComponent.color = rainbowColor;
                LightComponent.intensity = targetIntensity;
            }
            catch
            {
                // Ignore transient errors on individual lights
            }
        }
    }
}
