using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using Il2CppPhoton.Pun;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Cameras = Il2CppSystem.Collections.Generic.List<UnityEngine.Camera>;

namespace CameraScreens
{
    /// <summary>
    /// The pictures of all photo and video cameras: on their own screens, in the grid in the truck and on the wall of screens.
    /// They share one limit. Their size doesn't matter much: nearly all of the work is going through the house and its lamps again.
    /// </summary>
    internal static class Feeds
    {
        private const float LookAgain = 2f, TellAgain = 10f, TellSoon = 1f;

        private sealed class Feed : Turn
        {
            public RenderTexture Texture;
            public int Index; // of its camera in the list
            public float Depth;
        }

        /// <summary>Set by the settings.</summary>
        public static bool On, Shadows = true;
        public static int PerSecond = 10, Percent;

        private static readonly List<Feed> All = new();
        private static readonly Dictionary<IntPtr, bool> Known = new(); // cameras, and whether they are for a screen
        private static readonly List<int> Ours = new(); // places in the list of cameras, low to high
        private static readonly List<UniversalAdditionalCameraData> NoShadows = new();
        private static readonly TimeLimit Limit = new();
        private static bool _failed, _due, _wall;
        private static int _dueFrame = -1;
        private static float _nextLook;

        private static bool Working => On && !_failed;

        // ---- When ----

        /// <summary>The same answer in the whole frame, until there is a picture.</summary>
        private static bool Due()
        {
            int frame = Time.frameCount;
            if (frame != _dueFrame) (_dueFrame, _due) = (frame, Limit.Due(Time.unscaledTimeAsDouble));
            return _due;
        }

        private static void Drawn()
        {
            _due = false;
            _dueFrame = Time.frameCount;
            _pictures++;
            if (Working) Limit.Drawn(Time.unscaledTimeAsDouble, PerSecond, Percent);
        }

        /// <summary>
        /// The truck's screens go on to the next camera in every frame, and draw it. They have to wait too, or a camera would lose
        /// its turn while nothing is drawn.
        /// </summary>
        /// <returns>Whether the game may go on to the next one.</returns>
        public static bool MayGoOn() => !Working || Due();

        /// <summary>The wall of screens draws its cameras by itself.</summary>
        public static void Wall(bool draws) => _wall = draws;

        /// <summary>The game draws one camera by itself. Photos are left alone.</summary>
        public static void BeforeOne(Camera camera)
        {
            if (!_wall) return;
            if (ModLog.On) _seenFrame = Time.frameCount;
            Drawn();
            if (Working && !Shadows) WithoutShadows(camera);
        }

        // ---- Drawing ----

        /// <summary>Each frame, just before the game draws all cameras.</summary>
        public static void BeforeDrawing(Cameras cameras)
        {
            if (!Working && !ModLog.On) return;
            int count = cameras.Count;
            if (count < 2) return; // only the player's own view, or one camera that the game draws by itself
            Ours.Clear();
            foreach (Feed feed in All) feed.Live = false;
            for (int n = 0; n < count; n++)
            {
                Camera camera = cameras[n];
                if (camera == null || !IsOurs(camera)) continue;
                RenderTexture texture = camera.targetTexture;
                if (texture == null) continue; // it would be the player's own view
                Ours.Add(n);
                Feed feed = Find(texture);
                float depth = camera.depth;
                // Several cameras can be on for one screen. Each draws over the one before it, so only the last one is seen.
                if (feed.Live && depth < feed.Depth) continue;
                (feed.Live, feed.Index, feed.Depth, feed.Camera) = (true, n, depth, camera.Pointer.ToInt64());
            }
            if (Ours.Count == 0) return;
            if (ModLog.On) Remember(cameras);
            if (!Working || Ours.Count == count)
            {
                _pictures += Ours.Count;
                return;
            }
            int chosen = Turns.Choose(All, Time.unscaledTimeAsDouble, Due());
            int keep = chosen < 0 ? -1 : All[chosen].Index;
            if (keep >= 0)
            {
                Drawn();
                if (!Shadows) WithoutShadows(cameras[keep]);
            }
            for (int n = Ours.Count - 1; n >= 0; n--)
                if (Ours[n] != keep) cameras.RemoveAt(Ours[n]);
        }

        /// <summary>By what it is part of: the screens in the truck have no names. Looked up once in a while for each camera.</summary>
        private static bool IsOurs(Camera camera)
        {
            IntPtr pointer = camera.Pointer;
            if (Known.TryGetValue(pointer, out bool ours)) return ours;
            ours = camera.GetComponentInParent<CCTV>(true) != null || camera.GetComponentInParent<HandCamera>(true) != null || camera.GetComponentInParent<CCTVFixed>(true) != null;
            Known[pointer] = ours;
            return ours;
        }

        private static Feed Find(RenderTexture texture)
        {
            IntPtr pointer = texture.Pointer;
            foreach (Feed feed in All) if (feed.Texture.Pointer == pointer) return feed;
            var found = new Feed { Texture = texture };
            All.Add(found);
            return found;
        }

        /// <summary>Only while the game draws, so a photo has its shadows.</summary>
        private static void WithoutShadows(Camera camera)
        {
            var data = camera.GetComponent<UniversalAdditionalCameraData>();
            if (data == null || !data.renderShadows) return;
            NoShadows.Add(data);
            data.renderShadows = false;
        }

        public static void AfterDrawing()
        {
            if (NoShadows.Count == 0) return;
            foreach (UniversalAdditionalCameraData data in NoShadows) if (data != null) data.renderShadows = true;
            NoShadows.Clear();
        }

        /// <summary>Each frame, after the game's own scripts.</summary>
        public static void Follow()
        {
            AfterDrawing(); // in case the drawing broke off
            if (Working) Limit.Frame(Time.unscaledDeltaTime * 1000.0);
            float now = Time.unscaledTime;
            if (now >= _nextLook)
            {
                _nextLook = now + LookAgain;
                Clean();
            }
            if (ModLog.On) Tell(now);
        }

        private static void Clean()
        {
            Known.Clear(); // the address of a camera that is gone can get another one
            for (int n = All.Count - 1; n >= 0; n--) if (All[n].Texture == null) All.RemoveAt(n);
        }

        public static void NewScene()
        {
            _failed = _wall = false;
            Limit.Forget();
            Clean();
        }

        /// <summary>Until the next scene.</summary>
        public static void Stop(Exception ex)
        {
            if (_failed) return;
            _failed = true;
            ModLog.Error($"Faster Cameras stopped until the next map: {ex}");
        }

        public static void PutBack()
        {
            On = false;
            AfterDrawing();
        }

        // ---- The log: which cameras are on, and what they cost ----

        private static readonly List<Camera> Seen = new();
        private static int _seenFrame = -10, _toldFrame, _pictures;
        private static (bool Screens, bool Working, int PerSecond, int Percent, bool Shadows) _was;
        private static float _toldAt;

        private static void Remember(Cameras cameras)
        {
            _seenFrame = Time.frameCount;
            foreach (int n in Ours)
            {
                Camera camera = cameras[n];
                bool known = false;
                foreach (Camera seen in Seen) known |= seen != null && seen.Pointer == camera.Pointer;
                if (!known) Seen.Add(camera);
            }
        }

        /// <summary>When something changed, and now and then while a camera is on: how the last while went.</summary>
        private static void Tell(float now)
        {
            // The last drawing was in the frame before this one. The wall doesn't always have a camera to draw.
            var state = (_seenFrame >= Time.frameCount - 30, Working, PerSecond, Percent, Shadows);
            float seconds = now - _toldAt;
            bool changed = state != _was;
            if (seconds < TellSoon || !changed && (!_was.Screens || seconds < TellAgain)) return;
            string how = _was.Working ? $"on, at most {_was.PerSecond} per second and {(_was.Percent == 0 ? "no limit" : _was.Percent + " % of the time")}, shadows {(_was.Shadows ? "on" : "off")}, one picture costs {Limit.Cost:0.0} ms" : "off";
            ModLog.Msg($"Cameras: {(Time.frameCount - _toldFrame) / seconds:0.0} FPS on average for {seconds:0.0} s with "
                + (_was.Screens ? $"camera screens on, {_pictures / seconds:0.0} pictures per second ({string.Join("; ", Seen.Where(c => c != null).Select(Describe))})" : "no camera screens on") + $". Faster Cameras {how}");
            (_was, _toldAt, _toldFrame, _pictures) = (state, now, Time.frameCount, 0);
            Seen.Clear();
        }

        private static string Describe(Camera camera)
        {
            RenderTexture texture = camera.targetTexture;
            PhotonView view = camera.GetComponentInParent<PhotonView>();
            string whose = view == null ? "of the map" : view.IsMine ? "yours" : "of another player";
            return $"{(view != null ? view.name : camera.name)}, {whose}, on {(texture != null ? $"{(string.IsNullOrEmpty(texture.name) ? "a truck screen" : texture.name)} {texture.width} x {texture.height}" : "no texture")}";
        }
    }
}
