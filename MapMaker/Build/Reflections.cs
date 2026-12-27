using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using MapMaker.Data;
using MapMaker.Game;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// The shine of floors, glass and metal. Without its own reflection probe a room mirrors the sky. Real rooms have a baked
    /// one that the light switch fades; here it is a picture taken in the match itself: once dark, and once more when the
    /// player is in the room with its lamp on, for then everything in it is drawn.
    /// </summary>
    internal static class Reflections
    {
        // As in Edgefield.
        private const int Seen = 1072951315, Pixels = 128;
        private const float Near = 0.3f, Far = 10f, Blend = 0.1f, Off = 0.1f;
        private const int FramesBetween = 16; // one picture is spread over fourteen frames
        private const float Steady = 0.5f;

        private sealed class Room { public RoomData Data; public ReflectionProbe Probe; public (Light light, float full, Color colour)[] Lamps; public float OnSince = -1f; public bool Dark, Lit; }

        private static readonly List<Room> Rooms = new();
        private static int _nextFrame;
        private static Room _look;
        private static float _lookAt;

        public static int Count => Rooms.Count;

        public static void Forget() { Rooms.Clear(); _look = null; }

        /// <summary>Before the second scene of the map is loaded: at that moment the game looks up which switch has which probe.</summary>
        /// <returns>The probe for the switches of the room, or null.</returns>
        public static ReflectionProbe Add(RoomData data, Transform house, IEnumerable<LightSource> all)
        {
            var lamps = all.Where(l => l != null && l.lightSource != null).Select(l => (l.lightSource, l.lightSource.intensity, l.lightSource.color)).ToArray();
            if (!LightFix.LikeTheHouses) return null;
            var holder = new GameObject("Reflection Probe");
            holder.transform.SetParent(house, false);
            holder.transform.position = new Vector3(data.MiddleX, Layout.Height / 2f + Layout.BaseOf(data.Floor), data.MiddleZ);
            ReflectionProbe probe = holder.AddComponent<ReflectionProbe>();
            // Without all of this it would show nothing, or black.
            try { SetUp(probe, data); }
            catch { Object.Destroy(holder); throw; }
            Rooms.Add(new Room { Data = data, Probe = probe, Lamps = lamps });
            return probe;
        }

        private static void SetUp(ReflectionProbe probe, RoomData data)
        {
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            probe.resolution = Pixels;
            probe.size = new Vector3(data.Width, Layout.Height + 0.1f, data.Depth);
            probe.boxProjection = true;
            probe.blendDistance = Blend;
            probe.importance = 1;
            probe.cullingMask = Seen;
            probe.nearClipPlane = Near;
            probe.farClipPlane = Mathf.Max(Far, Mathf.Max(data.Width, data.Depth));
            probe.clearFlags = ReflectionProbeClearFlags.SolidColor;
            probe.backgroundColor = Color.clear;
            probe.intensity = Off;
        }

        /// <summary>Each frame of a match. Never more than one picture at a time.</summary>
        public static void Follow()
        {
            if (Rooms.Count == 0 || LightFix.PlayerAt is not { } player) return;
            foreach (Room room in Rooms)
            {
                if (room.Probe == null || room.Lamps.Any(l => l.light == null)) { Forget(); return; } // the match is over
                // Not while it flickers or is red.
                bool on = room.Lamps.Any(l => l.light.enabled && l.light.gameObject.activeInHierarchy && l.light.intensity > l.full * 0.9f && l.light.color == l.colour);
                room.OnSince = !on ? -1f : room.OnSince < 0f ? Time.time : room.OnSince;
            }
            if (_look != null && Time.time >= _lookAt)
            {
                bool picture = _look.Probe.texture != null, on = _look.OnSince >= 0f;
                float strength = _look.Probe.intensity;
                Core.Log($"CHECK {(picture && (!on || strength > Off) ? "OK " : "BAD")} reflections: {_look.Data.Name} has {(picture ? "a picture" : "no picture")}, strength {strength:0.000} with the lamp {(on ? "on" : "off")}");
                _look = null;
            }
            if (Time.frameCount < _nextFrame) return;
            int floor = Floors.At(player.y);
            Room lit = Rooms.FirstOrDefault(r => !r.Lit && r.OnSince >= 0f && Time.time - r.OnSince > Steady && r.Data.Floor == floor && r.Data.Contains(player.x, player.z));
            Room next = lit ?? Rooms.FirstOrDefault(r => !r.Dark && !r.Lit);
            if (next == null) return;
            _nextFrame = Time.frameCount + FramesBetween;
            if (lit != null && Rooms.All(r => !r.Lit)) (_look, _lookAt) = (lit, Time.time + 3f);
            next.Dark = true;
            next.Lit |= lit != null;
            next.Probe.RenderProbe();
        }
    }
}
