using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppPhoton.Pun;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using Cameras = Il2CppSystem.Collections.Generic.List<UnityEngine.Camera>;

namespace CameraScreens
{
    /// <summary>
    /// The pictures on camera screens. All photo cameras share one texture, and nearly all video cameras another one. The
    /// grid in the truck and the wall of screens have their own textures and pace; those are left alone.
    /// </summary>
    internal static class Feeds
    {
        private const string Photo = "DigiCam";
        private static readonly string[] Names = { Photo, "CCTV", "CCTV Alternative" };
        private const float LookAgain = 2f, TellAgain = 1f;

        private sealed class Feed : Turn
        {
            public RenderTexture Texture;
            public string Name;
            public int Width, Height, Percent = Turns.Whole; // its own size, and how much of that it has now
            public bool Fixed; // its size can't be changed
            public int Index; // of its camera in the list
            public float Depth;
            public int Drawn; // for the log
        }

        /// <summary>Set by the settings; the sizes follow at the end of the frame.</summary>
        public static bool On, CanResize, Shadows = true;
        public static int Percent = Turns.Whole, PerSecond;

        /// <summary>Whether a texture is smaller than the game made it.</summary>
        public static bool AnySmall { get; private set; }

        private static readonly List<Feed> All = new();
        private static readonly HashSet<IntPtr> Others = new(); // textures that aren't camera screens
        private static readonly List<int> Ours = new(); // places in the list of cameras, low to high
        private static readonly List<UniversalAdditionalCameraData> NoShadows = new();
        private static bool _failed;
        private static float _nextLook;

        private static bool Working => On && !_failed;

        // ---- Drawing ----

        /// <summary>Each frame, just before the game draws all cameras.</summary>
        public static void BeforeDrawing(Cameras cameras)
        {
            bool log = ModLog.On;
            if (!Working && !log) return;
            int count = cameras.Count;
            if (count < 2) return; // only the player's own view, or one camera that the game draws by itself
            Ours.Clear();
            foreach (Feed feed in All) feed.Live = false;
            for (int n = 0; n < count; n++)
            {
                Camera camera = cameras[n];
                if (camera == null) continue;
                RenderTexture texture = camera.targetTexture;
                if (texture == null || Find(texture) is not { } feed) continue;
                Ours.Add(n);
                float depth = camera.depth;
                // Several cameras can be on for one screen. Each draws over the one before it, so only the last one is seen.
                if (feed.Live && depth < feed.Depth) continue;
                (feed.Live, feed.Index, feed.Depth, feed.Camera) = (true, n, depth, camera.Pointer.ToInt64());
            }
            if (log) Remember(cameras, count);
            if (!Working || Ours.Count == 0) return;
            if (PerSecond > 0 && Ours.Count < count)
            {
                int chosen = Turns.Choose(All, Time.unscaledTimeAsDouble, 1.0 / PerSecond);
                int keep = chosen < 0 ? -1 : All[chosen].Index;
                if (chosen >= 0) All[chosen].Drawn++;
                if (!Shadows && keep >= 0) WithoutShadows(cameras[keep]);
                for (int n = Ours.Count - 1; n >= 0; n--)
                    if (Ours[n] != keep) cameras.RemoveAt(Ours[n]);
                return;
            }
            foreach (Feed feed in All) if (feed.Live) feed.Drawn++;
            if (!Shadows) foreach (int n in Ours) WithoutShadows(cameras[n]);
        }

        /// <summary>Only while the game draws this frame, so a photo has its shadows.</summary>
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

        /// <returns>Null when this isn't a camera screen.</returns>
        private static Feed Find(RenderTexture texture)
        {
            IntPtr pointer = texture.Pointer;
            foreach (Feed feed in All) if (feed.Texture.Pointer == pointer) return feed;
            if (Others.Contains(pointer)) return null;
            string name = texture.name;
            if (Array.IndexOf(Names, name) < 0)
            {
                Others.Add(pointer);
                return null;
            }
            var found = new Feed { Texture = texture, Name = name, Width = texture.width, Height = texture.height };
            All.Add(found);
            return found;
        }

        // ---- Size ----

        /// <summary>Each frame, after the game's own scripts.</summary>
        public static void Follow()
        {
            AfterDrawing(); // in case the drawing broke off
            float now = Time.unscaledTime;
            if (now >= _nextLook)
            {
                _nextLook = now + LookAgain;
                Clean();
            }
            if (ModLog.On) Tell(now);
            if (All.Count == 0) return;
            int percent = Working && CanResize ? Percent : Turns.Whole;
            foreach (Feed feed in All)
                if (feed.Percent != percent && !feed.Fixed && feed.Texture != null) SetSize(feed, percent);
        }

        /// <summary>A photo is saved in the size of the texture, so that is whole until the next frame.</summary>
        public static void BeforePhoto(Camera camera)
        {
            if (Small(camera) is { Name: Photo } feed) SetSize(feed, Turns.Whole);
        }

        /// <summary>The owner's picture has its own texture. For the others: a new picture in full size, instead of what is on the screen.</summary>
        public static void BeforeStill(Camera camera, bool own)
        {
            if (own || Small(camera) is not { } feed) return;
            SetSize(feed, Turns.Whole);
            if (camera.isActiveAndEnabled) camera.Render();
        }

        private static Feed Small(Camera camera)
        {
            RenderTexture texture = camera != null ? camera.targetTexture : null;
            if (texture == null) return null;
            IntPtr pointer = texture.Pointer;
            foreach (Feed feed in All) if (feed.Percent < Turns.Whole && feed.Texture.Pointer == pointer) return feed;
            return null;
        }

        /// <summary>The same texture in another size, with the picture that is on it.</summary>
        private static void SetSize(Feed feed, int percent)
        {
            RenderTexture texture = feed.Texture, active = RenderTexture.active, kept = null;
            var (width, height) = Turns.Smaller(feed.Width, feed.Height, percent);
            try
            {
                if (texture.IsCreated())
                {
                    kept = RenderTexture.GetTemporary(texture.width, texture.height, 0, texture.format, texture.sRGB ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
                    Graphics.Blit(texture, kept);
                }
                Make(texture, width, height);
                feed.Percent = percent;
                if (kept != null) Graphics.Blit(kept, texture);
            }
            catch (Exception ex)
            {
                feed.Fixed = true;
                ModLog.Error($"The camera screen \"{feed.Name}\" can't get another size, so it keeps the game's own: {ex}");
                Make(texture, feed.Width, feed.Height);
                feed.Percent = Turns.Whole;
            }
            finally
            {
                RenderTexture.active = active;
                if (kept != null) RenderTexture.ReleaseTemporary(kept);
                AnySmall = false;
                foreach (Feed other in All) AnySmall |= other.Percent < Turns.Whole;
            }
        }

        private static void Make(RenderTexture texture, int width, int height)
        {
            RenderTexture.active = null;
            // Unity doesn't want a texture released while a camera that is on draws on it. This is rare, so looking at all cameras is fine.
            var drawing = new List<Camera>();
            foreach (Camera camera in Camera.allCameras) if (camera != null && camera.targetTexture == texture) drawing.Add(camera);
            foreach (Camera camera in drawing) camera.targetTexture = null;
            try
            {
                texture.Release();
                texture.width = width;
                texture.height = height;
                if (!texture.Create()) throw new InvalidOperationException($"no texture of {width} x {height}");
            }
            finally
            {
                // Without it a camera would draw over the player's own view.
                foreach (Camera camera in drawing) camera.targetTexture = texture;
            }
        }

        private static void Clean()
        {
            Others.Clear(); // the address of a texture that is gone can get another one
            for (int n = All.Count - 1; n >= 0; n--) if (All[n].Texture == null) All.RemoveAt(n);
        }

        public static void NewScene()
        {
            _failed = false;
            Clean();
        }

        /// <summary>Until the next scene; the sizes go back at the end of the frame.</summary>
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
            foreach (Feed feed in All) if (feed.Percent < Turns.Whole && feed.Texture != null) SetSize(feed, Turns.Whole);
        }

        // ---- The log: which cameras are on, and what they cost ----

        private static readonly List<Camera> Seen = new();
        private static int _state, _told, _seenFrame, _toldFrame, _cameras;
        private static float _toldAt;
        private static string _before;

        private static void Remember(Cameras cameras, int count)
        {
            var state = new HashCode();
            state.Add(Working);
            state.Add(Percent);
            state.Add(PerSecond);
            state.Add(Shadows);
            foreach (int n in Ours) state.Add(cameras[n].Pointer);
            int now = Ours.Count == 0 ? 0 : state.ToHashCode();
            _seenFrame = Time.frameCount;
            _cameras = count;
            if (now == _state) return;
            _state = now;
            Seen.Clear();
            foreach (int n in Ours) Seen.Add(cameras[n]);
        }

        /// <summary>When something changed, at most once per second: how the last while went, and what is on now.</summary>
        private static void Tell(float now)
        {
            // The last drawing was in the frame before this one, and with one camera nothing is remembered.
            if (_seenFrame < Time.frameCount - 1) _state = 0;
            if (_state == _told || now < _toldAt + TellAgain) return;
            float seconds = now - _toldAt;
            int frames = Time.frameCount - _toldFrame;
            string last = _before == null ? "" : $"; before this {frames / seconds:0.0} FPS on average for {seconds:0.0} s with {_before}, new pictures per second: "
                + (All.Count == 0 ? "none" : string.Join(", ", All.Select(f => $"{f.Name} {f.Drawn / seconds:0.0}")));
            string list = _state == 0 ? "no camera screens on"
                : $"{Seen.Count} camera(s) for a screen on ({string.Join("; ", Seen.Where(c => c != null).Select(Describe))}), {_cameras} cameras in all, Faster Cameras {(Working ? $"on, {Percent} %, {(PerSecond == 0 ? "every frame" : PerSecond + " per second")}, shadows {(Shadows ? "on" : "off")}" : "off")}";
            ModLog.Msg($"Cameras: {list}{last}");
            _before = _state == 0 ? "no camera screens on" : $"{Seen.Count} on";
            (_told, _toldAt, _toldFrame) = (_state, now, Time.frameCount);
            foreach (Feed feed in All) feed.Drawn = 0;
            if (_state == 0) Seen.Clear();
        }

        private static string Describe(Camera camera)
        {
            RenderTexture texture = camera.targetTexture;
            PhotonView view = camera.GetComponentInParent<PhotonView>();
            string whose = view == null ? "of the map" : view.IsMine ? "yours" : "of another player";
            return $"{(view != null ? view.name : camera.name)}, {whose}, on {(texture != null ? $"{texture.name} {texture.width} x {texture.height}" : "no texture")}";
        }
    }
}
