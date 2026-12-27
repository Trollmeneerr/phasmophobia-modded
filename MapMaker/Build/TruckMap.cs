using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MapMaker.Data;
using MapMaker.Game;
using MelonLoader.Utils;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// The map on the truck's screen, and the same picture in the editor. The game measures where an icon belongs with a
    /// canvas that lies over the level: a floor's plan has to cover exactly the piece of the world that its picture shows.
    /// The pictures of a published map are read; for any other only the one that is played is drawn, while the house is
    /// built and on another thread, and not kept. See Tools/HOW-TRUCKMAP.md.
    /// </summary>
    internal static class TruckMap
    {
        private const float PlanWide = 572.4f; // as the plans of the game's own maps
        private static readonly string[] Plans = { "BasementFloor", "FirstFloor", "SecondFloor" };

        private static string Published => Path.Combine(MelonEnvironment.UserDataDirectory, "MapMaker", "published");

        private static Task<(List<MapImage> images, bool read)> _drawing;
        private static MapData _map;
        private static MapView _view;
        private static MapController _controller;
        private static readonly List<Object> Made = new(); // the textures and sprites of this match
        private static MapImage _shownIs;

        // ── In the editor ──

        /// <summary>The picture in the editor's window, or null.</summary>
        public static Texture2D Shown { get; private set; }

        /// <summary>Every frame while the editor is open; does something only for another picture.</summary>
        public static void Show(MapImage image)
        {
            if (image == _shownIs) return;
            _shownIs = image;
            if (Shown != null) Object.Destroy(Shown);
            Shown = image == null ? null : Texture(image);
        }

        // ── In a match ──

        /// <summary>As the level begins, before anything is built.</summary>
        public static void Begin(MapData map)
        {
            Forget();
            MapData copy = map.Clone();
            (_map, _view) = (copy, MapPicture.ViewOf(copy));
            string folder = Published;
            _drawing = Task.Run(() =>
            {
                List<MapImage> all = PublishedPictures.Read(copy, folder);
                bool read = all != null;
                all ??= MapPicture.Floors(copy).Select(f => MapPicture.Draw(copy, f)).ToList();
                foreach (MapImage image in all) image.Levels();
                return (all, read);
            });
        }

        /// <summary>After the truck is repaired, and before the game's map starts and measures its plans.</summary>
        public static void Put(Transform systems)
        {
            try
            {
                MapController map = systems.GetComponentInChildren<MapController>(true);
                Transform canvas = map.transform;
                // North is up and east is right, as seen from above.
                canvas.SetPositionAndRotation(new Vector3(_view.MiddleX, canvas.position.y, _view.MiddleZ), Quaternion.Euler(90f, 0f, 0f));
                canvas.localScale = Vector3.one * (_view.MetresWide / PlanWide);
                map.playerIconOffset = Vector3.zero;
                map.mapUIOffset = Vector2.zero;
                var size = new Vector2(PlanWide, PlanWide * _view.Height / _view.Width);
                canvas.GetComponent<RectTransform>().sizeDelta = size;

                var plans = new List<(int number, Transform plan)>();
                foreach (int floor in MapPicture.Floors(_map))
                {
                    int number = floor + 1; // for the game the basement is 0 and the ground floor 1
                    Transform plan = number < Plans.Length ? canvas.Find(Plans[number]) : null;
                    if (plan == null)
                    {
                        plan = Object.Instantiate(canvas.Find(Plans[2]).gameObject, canvas).transform;
                        plan.name = "Floor " + number;
                    }
                    var place = plan.GetComponent<RectTransform>();
                    place.anchorMin = place.anchorMax = place.pivot = new Vector2(0.5f, 0.5f);
                    place.sizeDelta = size;
                    place.localPosition = Vector3.zero;
                    place.localRotation = Quaternion.identity;
                    place.localScale = Vector3.one;
                    Image look = plan.GetComponent<Image>();
                    (look.enabled, look.preserveAspect, look.sprite, look.color) = (true, false, null, new Color(0.03f, 0.03f, 0.04f)); // dark, should there be no picture
                    plans.Add((number, plan));
                }
                GameAccess.SetFloors(map, plans);
                _controller = map;

                var time = System.Diagnostics.Stopwatch.StartNew();
                if (!_drawing.Wait(8000)) throw new TimeoutException("drawing takes too long");
                long waited = time.ElapsedMilliseconds;
                var (images, read) = _drawing.Result;
                for (int n = 0; n < images.Count; n++)
                {
                    Texture2D texture = Texture(images[n]);
                    Made.Add(texture);
                    Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
                    sprite.hideFlags = HideFlags.HideAndDontSave;
                    Made.Add(sprite);
                    Image look = plans[n].plan.GetComponent<Image>();
                    (look.sprite, look.color) = (sprite, Color.white);
                }
                Core.Log($"CHECK OK  truck map: {images.Count} floor(s) of {_view.Width} x {_view.Height}, {_view.MetresWide:0.0} x {_view.MetresHigh:0.0} m around ({_view.MiddleX:0.0}, {_view.MiddleZ:0.0}); {(read ? "saved when it was published" : "drawn now")}, waited {waited} ms for it");
            }
            catch (Exception ex) { Core.Fail("CHECK BAD the truck's map has no picture of this house: " + (ex.InnerException ?? ex)); }
            _drawing = null;
        }

        /// <summary>Once, when the match runs: whether the game puts a place of the house where the picture has it.</summary>
        public static void Check()
        {
            if (_controller == null || _map == null) return;
            MapController map = _controller;
            _controller = null;
            try
            {
                // The game itself wrote the name of the level that was borrowed.
                if (map.motionSensorData?.mapNameText is { } title) title.text = _map.Name;
                float unit = PlanWide / _view.Width, worst = 0f;
                string where = "";
                foreach (RoomData room in _map.Rooms)
                {
                    // Not the middle of the room but a corner, as the middle of a map is right at every scale.
                    Vector3 got = GameAccess.OnTruckMap(map, new Vector3(room.X, 1f, room.Z), room.Floor + 1);
                    var (x, y) = _view.At(room.X, room.Z);
                    var want = new Vector2((x - _view.Width / 2f) * unit, (_view.Height / 2f - y) * unit);
                    float off = Vector2.Distance(want, new Vector2(got.x, got.y));
                    if (off < worst && where != "") continue;
                    (worst, where) = (off, $"the south-west corner of {room.Name} is at ({got.x:0.0}, {got.y:0.0}) and must be at ({want.x:0.0}, {want.y:0.0})");
                }
                Core.Log($"CHECK {(worst < 1f ? "OK " : "BAD")} places on the truck's map: {where}, of {PlanWide:0} wide");
                RectTransform screen = map.mapUITransform;
                // The first one can be the screen's own background, which has no picture.
                Image[] seen = screen == null ? Array.Empty<Image>() : screen.GetComponentsInChildren<Image>(false).ToArray();
                Image plan = Array.Find(seen, s => s.sprite != null && Made.Exists(m => m.Pointer == s.sprite.Pointer));
                Core.Log($"CHECK {(plan != null ? "OK " : "BAD")} the truck's screen shows a plan: {(plan == null ? "none" : plan.name)} of {string.Join(", ", seen.Select(s => $"{s.name} ({(s.sprite == null ? "no picture" : s.sprite.name)})"))}; {screen?.childCount ?? 0} parts on the screen, scale {(screen == null ? 0f : screen.localScale.x):0.00} x {(screen == null ? 0f : screen.localScale.y):0.00}");
            }
            catch (Exception ex) { Core.Fail("CHECK BAD the truck's map couldn't be checked: " + ex.Message); }
        }

        /// <summary>The match is over.</summary>
        public static void Forget()
        {
            foreach (Object made in Made) if (made != null) Object.Destroy(made);
            Made.Clear();
            (_controller, _map, _drawing) = (null, null, null);
        }

        /// <summary>For the game's own thread; whoever asks for it destroys it. Quick when the image's Levels were made before.</summary>
        public static Texture2D Texture(MapImage image)
        {
            byte[] levels = image.Levels();
            // Kept out of the scenes, or the next one to load would take it away.
            var texture = new Texture2D(image.Width, image.Height, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            GCHandle held = GCHandle.Alloc(levels, GCHandleType.Pinned);
            try { texture.LoadRawTextureData(held.AddrOfPinnedObject(), levels.Length); }
            catch (Exception ex)
            {
                Core.Fail("The truck's map is loaded the slow way: " + ex.Message);
                if (!ImageConversion.LoadImage(texture, new Il2CppStructArray<byte>(image.Png()), true)) throw new InvalidOperationException("the engine can't read the picture");
                return texture;
            }
            finally { held.Free(); }
            texture.Apply(false, true);
            return texture;
        }
    }
}
