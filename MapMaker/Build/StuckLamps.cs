using System.Collections.Generic;
using Il2Cpp;
using MapMaker.Game;
using UnityEngine;

namespace MapMaker.Build
{
    /// <summary>
    /// Lamps that still shine a while after their switch went off or the fuse blew, such as at the end of a hunt, are put out.
    /// The game's own fading of a lamp can be broken off halfway, and then nothing turns it off any more.
    /// </summary>
    internal static class StuckLamps
    {
        // Longer than the game takes to fade one out.
        private const float Every = 0.5f, Patience = 1.5f;

        private sealed class Lamp { public LightSource Source; public Light Light; public LightSwitch Switch; public float Since = -1f; public bool Told; }

        private static readonly List<Lamp> Lamps = new();
        private static float _next;

        public static void Forget() => Lamps.Clear();

        public static void Add(List<LightSource> sources, LightSwitch main)
        {
            foreach (LightSource source in sources)
                if (source != null && source.lightSource != null) Lamps.Add(new Lamp { Source = source, Light = source.lightSource, Switch = main });
        }

        /// <summary>Each frame of a match; it looks twice a second.</summary>
        public static void Follow()
        {
            if (Lamps.Count == 0 || Time.time < _next && _next - Time.time <= Every) return;
            _next = Time.time + Every;
            foreach (Lamp lamp in Lamps)
            {
                if (lamp.Light == null || lamp.Switch == null) { Forget(); return; } // the match is over
                if (!lamp.Light.enabled || GameAccess.IsOn(lamp.Switch)) { lamp.Since = -1f; continue; }
                if (lamp.Since < 0f) { lamp.Since = Time.time; continue; }
                if (Time.time - lamp.Since < Patience) continue;
                lamp.Since = -1f;
                lamp.Source.TurnOff(false);
                if (lamp.Told) continue;
                lamp.Told = true;
                Vector3 at = lamp.Light.transform.position;
                Core.Log($"CHECK      a lamp at ({at.x:0.0}, {at.z:0.0}) still shone with its switch off, and was put out: {(lamp.Light.enabled ? "BAD, it still does" : "OK")}");
            }
        }
    }
}
