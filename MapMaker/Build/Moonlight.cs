using System.Collections.Generic;
using System.Linq;
using MapMaker.Data;
using MapMaker.Game;
using UnityEngine;

namespace MapMaker.Build
{
    /// <summary>
    /// The sky by the windows. The moon itself shines through the glass with its own shadows, but the soft light around a window
    /// is baked in the game's own houses. Here it is a weak lamp in each window, which also shows the lightning.
    /// </summary>
    internal static class Moonlight
    {
        private const float Night = 0.25f, Flash = 2.5f, Down = 35f, Wide = 95f;
        private const int Most = 24;

        private static readonly List<Light> Lights = new();

        public static void Add(MapData map, Transform house)
        {
            Lights.Clear();
            if (!LightFix.LikeTheHouses) return;
            List<WindowLight> all = WindowLight.Of(map);
            int stopped = 0;
            foreach (WindowLight w in all.Take(Most))
            {
                var holder = new GameObject("Window light");
                holder.transform.SetParent(house, false);
                holder.transform.SetPositionAndRotation(new Vector3(w.X, w.Y, w.Z), Quaternion.Euler(Down, w.Way, 0f));
                Light light = holder.AddComponent<Light>();
                light.type = LightType.Spot;
                (light.spotAngle, light.range, light.intensity, light.shadows) = (Wide, w.Range, 0f, LightShadows.None);
                // It would light up the room beside or under this one, most of all in a flash. A cone has one picture.
                if (Spill.Leaves(map, w, Down, Wide)) { Shadows.Give(light, false, true); stopped++; }
                Lights.Add(light);
            }
            if (all.Count > 0) Core.Log($"CHECK OK  light by {Lights.Count} of {all.Count} window(s) to the outside, {stopped} with shadows as another room is near");
        }

        public static void Forget() => Lights.Clear();

        /// <summary>Each frame of a match, after the light of the night is known.</summary>
        public static void Follow()
        {
            if (Lights.Count == 0) return;
            Color night = LightFix.Night;
            float most = Mathf.Max(0.001f, Mathf.Max(night.r, Mathf.Max(night.g, night.b)));
            float bolt = LightFix.Flash, still = Night * LightFix.Left;
            bool flash = bolt > 0f;
            Color colour = flash ? Color.white : new Color(night.r / most, night.g / most, night.b / most);
            float strength = flash ? Mathf.Max(still, Flash * bolt * LightFix.Whole) : still;
            foreach (Light light in Lights)
            {
                if (light == null) { Forget(); return; } // the match is over
                if (light.intensity != strength) light.intensity = strength;
                if (light.color != colour) light.color = colour;
            }
        }
    }
}
