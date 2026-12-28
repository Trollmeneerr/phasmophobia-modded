using System;
using System.IO;
using System.Linq;
using Il2Cpp;
using MapMaker.Build;
using MapMaker.Data;
using MapMaker.Editor;
using MapMaker.Game;
using MapMaker.Net;
using MelonLoader.Utils;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace MapMaker.World
{
    /// <summary>
    /// The map editor in the game. It is the same Test_Level as in a match, opened without a match and put to sleep before
    /// it starts. <see cref="EditorSession"/> decides everything; this gives it the mouse and keyboard, and shows its map
    /// with the game's own things.
    /// </summary>
    internal static class EditorWorld
    {
        public const string Menu = "Main_Menu";
        private static EditorSession _session; // kept, so a map is still there after playing it
        private static LiveHouse _house;
        private static Outside _outside;
        private static Truck _truck;
        private static string _outsideAs;
        private static int _outsideArrived; // what had come from other maps when the outside was made
        private static ((object, WallView, int), int) _prepared; // for which building the walls of all sides were made
        private static float _changedAt;
        private static Outline _outline;
        private static Camera _camera;
        private static DrawList _screen = new();
        private static MapData _play;
        private static float _openedAt, _checkAt, _leaveAt;
        private static int _shown, _arrived, _measured, _lamps;
        private static MapData _waits; // Play was clicked, and not all furniture is there yet
        private static bool _leaving;
        private static (int, int, int, int) _groupIs;
        private static (Renderer look, int parts)[] _group;
        private static bool? _nightShown;
        private static float? _nightLeft;
        private static Light _sun;
        private static Palette _skyOf;

        /// <summary>From the click until the main menu is back.</summary>
        public static bool IsOpen { get; private set; }

        public static string Folder { get; } = Path.Combine(MelonEnvironment.UserDataDirectory, "MapMaker");
        /// <summary>The player's own maps, the folder for files from and for others, and what is on the board in the lobby.</summary>
        public static readonly MapStore Maps = new(Path.Combine(Folder, "maps"), folders: true) { Warn = Core.Warn };
        public static readonly MapShare Share = new(Maps, Path.Combine(Folder, "shared"));
        public static readonly PublishedMaps Published = new(Path.Combine(Folder, "published"), Core.Version, () => Share.Maker);
        /// <summary>What of it this player put on a private server.</summary>
#if !OFFLINE
        public static readonly Uploads Uploads = new(Path.Combine(Folder, "online.json")) { Warn = Core.Fail, Tell = Core.Log, Photos = Maps };
#endif
        private static float _serverAt;

        private static EditorSession Session
        {
            get
            {
                if (_session != null) return _session;
#if !OFFLINE
                return _session = new EditorSession(Maps, new MapStore(Path.Combine(Folder, "rooms"))) { HasPicture = Pictures.Has, Share = Share, Published = Published, Uploads = Uploads };
#else
                return _session = new EditorSession(Maps, new MapStore(Path.Combine(Folder, "rooms"))) { HasPicture = Pictures.Has, Share = Share, Published = Published };
#endif
            }
        }

        public static void Open()
        {
            if (IsOpen) return;
            Lobby.Stop();
            Core.SetPlaying(null);
            // In a room the sleeping level would send messages, and the game would think that a match begins.
            try { GameAccess.LeaveRoom(true); }
            catch (Exception ex) { Core.Fail("The room of the lobby couldn't be left: " + ex.Message); }
            Packs.Reset();
            (_waits, _leaving) = (null, false);
            (IsOpen, _play, _openedAt) = (true, null, Time.realtimeSinceStartup);
            Core.Log($"Opening the map editor; {Memory()}");
            ErrorWatch.Start();
            SceneManager.LoadScene(Level.Base, LoadSceneMode.Single);
        }

        /// <param name="problem">What went wrong, to show on the main menu. The map itself is kept.</param>
        public static void Close(string problem = null)
        {
            if (!IsOpen) return;
            Core.Log($"Closing the map editor: {ErrorWatch.Count} game error(s); {Memory()}");
            if (problem != null) EditorWindow.Tell(problem + " Your map is still in the editor.");
            Leave();
            SceneManager.LoadScene(Menu, LoadSceneMode.Single);
        }

        private static void Leave()
        {
            DropShot();
            _session?.EndPhoto();
            Photos.Forget();
            TruckMap.Show(null);
            _outline?.Dispose();
            _house?.Dispose();
            (_outline, _house, _outside, _truck, _camera) = (null, null, null, null, null);
            Typing.Stop();
            EditorWindow.HoldMouse(false, false);
            Editor.Theme.Use(0); // the list in the lobby has its own colours
        }

        /// <returns>The map to play, once, after Play was clicked and the menu is back.</returns>
        public static MapData TakePlay() { MapData map = _play; _play = null; return map; }

        /// <returns>True when the scene belongs to the editor, so that nobody else has to do anything with it.</returns>
        public static bool SceneLoaded(string name)
        {
            if (!IsOpen) return false;
            if (Packs.SceneLoaded(name)) return true;
            if (name.StartsWith("Main", StringComparison.OrdinalIgnoreCase))
            {
                Leave();
                Packs.Reset();
                IsOpen = false;
                return false;
            }
            if (name != Level.Base)
            {
                // NavMeshFixer adds the level's own navmesh when it sees a map without one; nothing of it may show here.
                foreach (GameObject root in SceneManager.GetSceneByName(name).GetRootGameObjects()) root.SetActive(false);
                OwnAir();
                return true;
            }
            try { Enter(); }
            catch (Exception ex)
            {
                Core.Fail("CHECK BAD the 3D world couldn't be made: " + ex);
                Close("The map editor couldn't open its 3D world.");
            }
            return true;
        }

        /// <summary>For the shadows: more than any map has at once, as all lamps are on here and more can come.</summary>
        private const int ShadowSides = 300;

        private static void Enter()
        {
            var level = new Level(Level.Base);
            int ids = Sleep.FreeIds(level.Scene);
            var loose = new LooseThings(level.Scene, level.Inside, Level.Need(level.Inside, "ROOM_Props_Building/Props"));
            FuseBox breaker = level.Systems.GetComponentInChildren<FuseBox>(true);

            // Everything goes to sleep except the truck with its ground, and the light of the sky.
            int off = 0;
            Transform sky = null;
            foreach (GameObject root in level.Scene.GetRootGameObjects())
            {
                if (root.transform == level.Zones) continue;
                if (root.name == "---LIGHTING & EFFECTS---") { sky = root.transform; continue; }
                if (root.activeSelf) off++;
                root.SetActive(false);
            }
            level.Inside.gameObject.SetActive(false);
            level.Zones.Find("ZONE_Exterior_Playable")?.gameObject.SetActive(false);
            foreach (Transform t in level.OldBitsByTruck().ToList()) t.gameObject.SetActive(false);
            sky?.Find("SkyboxBlockers")?.gameObject.SetActive(false);
            int scripts = Sleep.Scripts(level.Zones) + (sky == null ? 0 : Sleep.Scripts(sky));

            Transform outside = level.NewRoot("MapMaker Outside"), house = level.NewRoot("MapMaker House");
            _truck = new Truck(level);
            var parts = new HouseParts(level, loose, new Cloner(house, level.Inside, true), breaker == null ? null : GameAccess.HolderOf(breaker));
            _outside = new Outside(level, outside, parts, false);
            _outsideAs = null;
            Light(outside);
            _house = new LiveHouse(house, parts);
            (_prepared, _groupIs) = (default, default);
            _outline = new Outline();
            _measured = 0;
#if !OFFLINE
            FindServer();
#endif
            Session.Opened();
            Show();
            _camera = NewCamera(outside);
            ShadowPictures.Begin(ShadowSides);
            _screen = new DrawList();
            _checkAt = Time.realtimeSinceStartup + 15f;
            Core.Log($"CHECK {(_house.Failed == 0 ? "OK " : "BAD")} map editor open after {Time.realtimeSinceStartup - _openedAt:0.0} s: {off} roots and {scripts} scripts asleep, {ids} network IDs given back, {_house.Count} things shown, {_house.Failed} failed; {Memory()}");
        }

#if !OFFLINE
        /// <summary>It can be there some time after the start; once it is, it stays the same one.</summary>
        private static void FindServer()
        {
            _serverAt = Time.realtimeSinceStartup + 2f;
            try { Session.Server = ServerAccess.Current; }
            catch (Exception ex) { Core.Fail("The private server for maps couldn't be found: " + ex.Message); _serverAt = float.MaxValue; }
        }
#endif

        private static void Show()
        {
            _truck.Put(TruckPlace.Of(Session.Map)); // only does something when it has another place now
            (_shown, _arrived, _changedAt) = (Session.Version, Packs.Arrived, Time.realtimeSinceStartup);
            _house.Sync(Session.Blocks, Session.Things, Session.ShowsLamp);
            _lamps = Session.LampsVersion;
            var (askew, measured) = _house.Measured;
            if (measured == _measured || Packs.Status != "") return;
            _measured = measured;
            if (measured > 0) Core.Log($"CHECK {(askew.Count == 0 ? "OK " : "BAD")} angles and places of other maps' furniture: {measured} kinds measured, {askew.Count} not as in the catalogue{(askew.Count == 0 ? "" : ": " + Packs.Some(askew))}");
        }

        /// <summary>A moment after the last change, so that dragging a wall stays smooth.</summary>
        private static void ShowOutside()
        {
            bool shell = Session.ShowsCeiling;
            _outside.Show(Session.Floor >= 0 || Session.Walking, shell && Session.OnTop, shell && (Session.Walking || Session.OnTop && Session.Eye.Place.Y < Layout.Height), shell || Session.InGarden);
            if (_changedAt <= 0f || Time.realtimeSinceStartup < _changedAt + 0.25f) return;
            _changedAt = 0f;
            // Furniture that arrives changes no wall: only when a look was missing is it worth another try.
            var building = (Session.Building, Packs.Arrived);
            if (!building.Item1.Equals(_prepared.Item1) || _house.LooksMissed && building.Arrived != _prepared.Item2) { _prepared = building; _house.Prepare(Session.FromAllSides()); }
            MapData map = Session.Map;
            Tints.Tidy(map);
            _outside.Refinish(map); // windows have frames too, and change nothing else outside
            string now = $"{map.Bright}|{map.Surroundings}|{map.Outlook}|{map.Truck}|{map.Around}|{map.Plants}|{(map.Without == null ? "" : string.Join(";", map.Without))}|{string.Join(";", map.Items.Where(i => Layout.RoomAt(map, i) == null).Select(i => $"{i.Asset} {i.X} {i.Z} {i.Angle} {i.Size}"))}|{string.Join(";", Stairs.HolesIn(map, 0))}|{map.Shell}|{map.ShellSize}|{map.Roof}|{string.Join(";", map.Rooms.Select(r => $"{r.X} {r.Z} {r.Width} {r.Depth} {r.Floor}"))}|{string.Join(";", map.WallParts.Where(p => p.Kind is WallKind.Door or WallKind.Closet).Select(p => $"{p.Kind} {p.Floor} {p.X} {p.Z} {p.AlongZ}"))}";
            if (now == _outsideAs && !(_outside.Waits && _outsideArrived != Packs.Arrived)) return;
            (_outsideAs, _outsideArrived) = (now, Packs.Arrived);
            _outside.Sync(map);
        }

        private static Color Rgba(uint c) => new((c >> 24) / 255f, (c >> 16 & 255) / 255f, (c >> 8 & 255) / 255f);

        private static Camera NewCamera(Transform parent)
        {
            var eye = new GameObject("MapMaker Camera");
            eye.transform.SetParent(parent, false);
            Camera camera = eye.AddComponent<Camera>();
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 500f; // the mountains of Willow
            camera.fieldOfView = Cameras.Fov;
            camera.clearFlags = CameraClearFlags.SolidColor;
            _skyOf = null; // gets its colour in the first picture
            camera.useOcclusionCulling = false; // baked for the old houses
            camera.depth = 50f;
            eye.AddComponent<AudioListener>();
            return camera;
        }

        /// <summary>Brighter than a match, or there would be nothing to see of what you build.</summary>
        private static void Light(Transform parent)
        {
            (_nightShown, _nightLeft) = (null, null); // set in the first picture
            Air();
            var sun = new GameObject("MapMaker Light");
            sun.transform.SetParent(parent, false);
            sun.transform.rotation = Quaternion.Euler(55f, 30f, 0f);
            Light light = sun.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 0.6f;
            _sun = light;
        }

        private static void Air()
        {
            bool night = _nightShown == true;
            if (_sun != null) _sun.enabled = !night;
            var (r, g, b) = RoomLight.NightColour(0f, 0f, 0f, RoomLight.NightLeft(Session.Map));
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = night ? new Color(r, g, b) : new Color(0.42f, 0.43f, 0.46f);
            RenderSettings.fog = false;
        }

        /// <summary>Another map that is loaded next to the editor changes the light and the fog of the whole game as it wakes up.</summary>
        public static void OwnAir()
        {
            if (!IsOpen) { LobbyShelf.OwnAir(); return; }
            try
            {
                if (SceneManager.GetActiveScene().name != Level.Base) SceneManager.SetActiveScene(SceneManager.GetSceneByName(Level.Base));
                Air();
            }
            catch (Exception ex) { Core.Fail("The light of the editor couldn't be set back: " + ex.Message); }
        }

        /// <returns>True when the editor was closed.</returns>
        private static bool Leaving()
        {
            if (Session.WantsPlay) (Session.WantsPlay, _waits) = (false, MapFile.Copy(Session.Map));
            if (Session.WantsClose) (Session.WantsClose, _waits, _leaving, _leaveAt) = (false, null, true, Time.realtimeSinceStartup);
            if (_waits != null && !_leaving && Packs.Ready(_waits)) (_leaving, _leaveAt) = (true, Time.realtimeSinceStartup);
            // The engine first finishes with the other map it is loading; it mustn't be able to keep the player here.
            if (!_leaving || Packs.Busy && Time.realtimeSinceStartup < _leaveAt + 20f) return false;
            _play = _waits;
            Close();
            return true;
        }

        public static void Update()
        {
            if (_camera == null || Screen.height < 1) return;
            if (_shot != null)
            {
                if (Time.frameCount < _shotAt) return; // the camera draws in the picture now
                TakeShot();
            }
            Packs.Update(_leaving, _waits ?? Session.Map);
            string loading = Packs.Status;
            Session.Loading = _leaving ? "Closing the editor..." : _waits != null ? "The test starts when all furniture is here. " + loading : loading;
            Session.Aspect = (float)Screen.width / Screen.height;
            float high = Session.High, scale = Screen.height / high, width = Screen.width / scale;
            EditorWindow.Scale = scale;
            Cameras eye = Session.Eye;
            Session.RealOutlines = _outline.Works;
#if !OFFLINE
            if (Session.Server == null && Time.realtimeSinceStartup > _serverAt) FindServer();
#endif
            _screen.Ops.Clear(); // the same list again: thousands of things in every picture
            using (Smooth.Measure(Smooth.Part.Editor)) Session.Frame(_screen, EditorWindow.ReadInput(scale, Session.IsTyping, Session.TakesNumbers), width);
            if (Session.Clipboard is { } copied) (GUIUtility.systemCopyBuffer, Session.Clipboard) = (copied, null);
            TruckMap.Show(Session.TruckMap);
            if (Leaving()) return;
            using (Smooth.Measure(Smooth.Part.House))
            {
                if (Session.Version != _shown || Packs.Arrived != _arrived) Show();
                else if (Session.LampsVersion != _lamps) { _lamps = Session.LampsVersion; _house.ShowLamps(Session.ShowsLamp); }
                ShowOutside();
            }
            _house.MakeSome();
            Tints.Follow();
            float left = RoomLight.NightLeft(Session.Map);
            if (_nightShown != Session.NightView || _nightLeft != left) { (_nightShown, _nightLeft) = (Session.NightView, left); Air(); }

            // Only the part of the screen between the panels.
            _camera.rect = new Rect(eye.ViewX / width, 1f - (eye.ViewY + eye.ViewH) / high, eye.ViewW / width, eye.ViewH / high);
            if (_skyOf != Editor.Theme.Now) { _skyOf = Editor.Theme.Now; _camera.backgroundColor = Rgba(_skyOf.Sky); }
            _camera.transform.SetPositionAndRotation(new Vector3(eye.Place.X, eye.Place.Y + Session.Base, eye.Place.Z), Quaternion.Euler(eye.Pitch, eye.Yaw, 0f));
            if (Session.InPhoto)
            {
                EditorWindow.HoldMouse(Session.HoldsMouse, !Session.Walking);
                if (Session.TakesPhoto) StartShot();
                return;
            }
            int hover = Session.HoverId, chosen = Session.Walking ? 0 : Session.SelectedId;
            using (Smooth.Measure(Smooth.Part.Outline)) _outline.Render(_camera, (Session.HoverSpot >= 0 ? _house.ModelsOfSpot(Session.HoverSpot) : _house.ModelsOf(hover == chosen ? 0 : hover), Color.white, 1.2f * scale), (Session.ChosenSpot >= 0 ? _house.ModelsOfSpot(Session.ChosenSpot) : ModelsOf(chosen), Session.Wrong ? new Color(1f, 0.3f, 0.25f) : Session.Doubtful ? new Color(1f, 0.45f, 0.1f) : Rgba(Editor.Theme.Ice), 3f * scale));
            EditorWindow.HoldMouse(Session.HoldsMouse, !Session.Walking);

            if (_checkAt <= 0f || Time.realtimeSinceStartup < _checkAt) return;
            _checkAt = 0f;
            Core.Log($"CHECK {(ErrorWatch.Count == 0 ? "OK " : "BAD")} map editor after 15 s: {ErrorWatch.Count} game error(s), {ErrorWatch.Known} known harmless ones and {ErrorWatch.Others} in other maps, {1f / Mathf.Max(0.001f, Time.smoothDeltaTime):0} pictures per second, {_house.Count} things; {Memory()}");
        }

        public static void Draw()
        {
            if (_camera == null || Event.current.type != EventType.Repaint) return;
            Cameras eye = Session.Eye;
            float scale = EditorWindow.Scale;
            if (!Session.InPhoto) _outline.Draw(new Rect(eye.ViewX * scale, eye.ViewY * scale, eye.ViewW * scale, eye.ViewH * scale));
            EditorWindow.Paint(_screen, scale);
        }

        // ── Pictures of the map ──
        private static RenderTexture _shot;
        private static int _shotAt;

        /// <summary>The player's own picture of the open map, for the dialog about them.</summary>
        public static Texture2D PhotoOf(string id)
        {
            foreach (MapPhoto kind in MapPhotos.All) if (id == EditorSession.IdOf(kind)) return Photos.Get(Session.PhotoMap, kind);
            return null;
        }

        /// <summary>The camera draws in a picture instead of on the screen, like in every other frame: so it works with the game's way of drawing.</summary>
        private static void StartShot()
        {
            try
            {
                var (w, h) = MapPhotos.SizeOf(Session.PhotoKind);
                _shot = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
                _shot.Create();
                (_camera.rect, _camera.fieldOfView, _camera.targetTexture, _shotAt) = (new Rect(0f, 0f, 1f, 1f), Session.PhotoFov, _shot, Time.frameCount + 2);
            }
            catch (Exception ex) { DropShot(); FailShot(ex); }
        }

        private static void TakeShot()
        {
            RenderTexture before = RenderTexture.active;
            Texture2D copy = null;
            byte[] jpg = null;
            Exception wrong = null;
            try
            {
                RenderTexture.active = _shot;
                copy = new Texture2D(_shot.width, _shot.height, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };
                copy.ReadPixels(new Rect(0f, 0f, copy.width, copy.height), 0, 0);
                copy.Apply();
                jpg = ImageConversion.EncodeToJPG(copy, 88);
                if (jpg == null || jpg.Length < 100) throw new InvalidDataException("the picture is empty");
            }
            catch (Exception ex) { wrong = ex; }
            finally
            {
                RenderTexture.active = before;
                if (copy != null) UnityEngine.Object.Destroy(copy);
                DropShot();
            }
            if (wrong != null) { FailShot(wrong); return; }
            MapPhoto kind = Session.PhotoKind;
            bool saved = Session.PhotoTaken(jpg);
            Photos.Changed(Session.PhotoMap, kind);
            if (saved) Core.Log($"CHECK OK  picture {kind} of the map \"{Session.PhotoMap}\": {jpg.Length / 1024} kB");
            else Core.Fail($"CHECK BAD the picture {kind} of the map \"{Session.PhotoMap}\" couldn't be saved");
        }

        private static void FailShot(Exception ex)
        {
            Core.Fail("CHECK BAD the picture of the map couldn't be taken: " + ex.Message);
            Session.PhotoTaken(null);
        }

        /// <summary>The camera draws on the screen again.</summary>
        private static void DropShot()
        {
            if (_shot == null) return;
            if (_camera != null)
            {
                _camera.targetTexture = null; // its shape follows by itself; ResetAspect isn't in the game
                _camera.fieldOfView = Cameras.Fov;
            }
            _shot.Release();
            UnityEngine.Object.Destroy(_shot);
            _shot = null;
        }

        /// <summary>Of everything that is chosen; of a big group only the first ones, as every line is drawn thirteen times.</summary>
        private static (Renderer look, int parts)[] ModelsOf(int chosen)
        {
            if (chosen == 0 || Session.Also.Count == 0) return _house.ModelsOf(chosen);
            var now = (chosen, Session.Also.Count, Session.Version, Packs.Arrived);
            if (now != _groupIs) (_groupIs, _group) = (now, Session.Also.Take(15).Append(chosen).SelectMany(_house.ModelsOf).ToArray());
            return _group;
        }

        public static string Memory()
        {
            using var me = System.Diagnostics.Process.GetCurrentProcess();
            return $"{me.PrivateMemorySize64 / 1048576} MB used";
        }
    }
}
