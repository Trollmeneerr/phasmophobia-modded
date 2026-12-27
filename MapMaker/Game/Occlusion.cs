using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using Il2CppPhoton.Pun;
using MapMaker.Data;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Game
{
    /// <summary>
    /// Doesn't draw the furniture in rooms that no camera can see, as the game's own maps do. Only decoration: what can
    /// be picked up or used, and everything of the building itself, is always drawn.
    /// </summary>
    internal static class Occlusion
    {
        private const float Ajar = 1f; // degrees
        private const int Fingerprints = 7, Stickers = 21, Transparent = 2500;

        private sealed class Piece { public int[] Rooms; public Renderer[] Looks; public bool Shown = true; }

        private static readonly List<Piece> _pieces = new();
        private static readonly Dictionary<WallPart, (Transform hinge, Quaternion closed)[]> _doors = new();
        private static readonly HashSet<int> _seen = new(), _before = new();
        private static Sight _sight;
        private static Camera[] _cameras = Array.Empty<Camera>();
        private static float _lookAgain, _since;
        private static int _frames, _reports;
        private static double _took;

        public static void Begin(MapData map)
        {
            Stop();
            _sight = new Sight(map);
        }

        /// <summary>A door as it is in the level's file, which is closed. One with two leaves is added twice.</summary>
        public static void Add(WallPart part, Door door)
        {
            var leaf = (door.transform, door.transform.rotation);
            _doors[part] = _doors.TryGetValue(part, out var other) ? other.Append(leaf).ToArray() : new[] { leaf };
            if (HasGlass(door)) _sight.Glass.Add(part);
        }

        /// <summary>The leaf that really hangs there: when another map's door couldn't be had, that is a usual one without glass.</summary>
        private static bool HasGlass(Door door)
        {
            foreach (MeshRenderer look in door.GetComponentsInChildren<MeshRenderer>())
            {
                // Fingerprints and stickers are see-through too, but have the door behind them.
                if (!look.enabled || look.gameObject.layer is Fingerprints or Stickers) continue;
                foreach (Material material in look.sharedMaterials) if (material != null && material.renderQueue > Transparent) return true;
            }
            return false;
        }

        /// <summary>After all doors were added.</summary>
        public static void ReportDoors() => Core.Log($"CHECK      {_sight.Glass.Count} of {_doors.Count} doors have glass, so the furniture behind them is drawn also when they are closed");

        public static void Add(MapData map, GameObject copy, ItemData item)
        {
            if (copy.GetComponentInChildren<Prop>(true) != null) return; // may be carried away
            var (w, d) = Layout.Footprint(item);
            // Something in a doorway belongs to both rooms.
            var rooms = new[] { (0f, 0f), (-1f, -1f), (-1f, 1f), (1f, -1f), (1f, 1f) }.Select(p => _sight.RoomAt(item.X + p.Item1 * w / 2f, item.Z + p.Item2 * d / 2f, item.Floor)).Distinct().ToArray();
            if (rooms.Contains(Sight.Outside)) return;
            Renderer[] looks = copy.GetComponentsInChildren<Renderer>().ToArray();
            if (looks.Length > 0) _pieces.Add(new Piece { Rooms = rooms, Looks = looks });
        }

        /// <summary>Something that hangs on the wall of a room and never moves.</summary>
        /// <param name="x">A place in that room.</param>
        public static void Add(GameObject look, float x, float z, int floor)
        {
            Renderer[] looks = look.GetComponentsInChildren<Renderer>().ToArray();
            if (looks.Length > 0 && _sight.RoomAt(x, z, floor) is var room && room != Sight.Outside) _pieces.Add(new Piece { Rooms = new[] { room }, Looks = looks });
        }

        public static void Stop()
        {
            _sight = null;
            _pieces.Clear();
            _doors.Clear();
            _before.Clear();
            _cameras = Array.Empty<Camera>();
            (_lookAgain, _since, _frames, _reports, _took) = (0f, 0f, 0, 0, 0d);
        }

        /// <summary>When something goes wrong: draws everything again.</summary>
        public static void GiveUp()
        {
            foreach (Piece piece in _pieces) try { Show(piece, true); } catch { /* it is gone */ }
            Stop();
        }

        private static bool IsOpen(WallPart part)
        {
            if (!_doors.TryGetValue(part, out var leaves)) return true;
            foreach (var (hinge, closed) in leaves) if (hinge == null || Quaternion.Angle(hinge.rotation, closed) > Ajar) return true;
            return false;
        }

        /// <summary>After everything has moved, and before it is drawn.</summary>
        public static void Follow()
        {
            if (_sight == null || _pieces.Count == 0) return;
            long begin = System.Diagnostics.Stopwatch.GetTimestamp();
            float now = Time.realtimeSinceStartup;
            if (now >= _lookAgain)
            {
                // Also those that are switched off: a photo camera draws only when it takes a picture.
                _lookAgain = now + 1f;
                _cameras = Object.FindObjectsOfType<Camera>();
                foreach (Camera one in _cameras) if (one.useOcclusionCulling) one.useOcclusionCulling = false; // it was worked out for the old houses
            }
            _seen.Clear();
            foreach (Camera one in _cameras)
            {
                if (one == null) continue;
                Vector3 at = one.transform.position;
                int floor = Floors.At(at.y);
                // Of one that doesn't draw now only its own room; or the switched-off ones in the truck would see the whole house by its windows.
                if (one.isActiveAndEnabled) _sight.Look(at.x, at.z, floor, IsOpen, _seen); else _seen.Add(_sight.RoomAt(at.x, at.z, floor));
            }
            if (_seen.Count == 0) return;
            _sight.AddNeighbours(_seen, IsOpen);
            if (!_seen.SetEquals(_before))
            {
                foreach (Piece piece in _pieces) Show(piece, piece.Rooms.Any(_seen.Contains));
                _before.Clear();
                _before.UnionWith(_seen);
            }
            _took += (System.Diagnostics.Stopwatch.GetTimestamp() - begin) * 1000d / System.Diagnostics.Stopwatch.Frequency;
            Report(now);
        }

        private static void Show(Piece piece, bool on)
        {
            if (piece.Shown == on) return;
            piece.Shown = on;
            foreach (Renderer look in piece.Looks) if (look != null) look.forceRenderingOff = !on; // its own scripts may switch "enabled"
        }

        private static void Report(float now)
        {
            if (_since == 0f) _since = now;
            _frames++;
            float passed = now - _since;
            if (passed < 30f || _reports >= 20) return;
            _reports++;
            Core.Log($"CHECK      {_frames / passed:0} pictures per second; {_pieces.Count(p => !p.Shown)} of {_pieces.Count} pieces of furniture not drawn, as no camera sees their room ({_cameras.Length} cameras, {_took / _frames:0.00} ms per picture)");
            (_since, _frames, _took) = (now, 0, 0d);
        }
    }
}
