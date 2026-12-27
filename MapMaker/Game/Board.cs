using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using Il2Cpp;
using Il2CppPhoton.Pun;
using Il2CppTMPro;
using MapMaker.Data;
using MapMaker.Editor;
using MapMaker.Net;
using MapMaker.World;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Loading = Il2Cpp.LoadingAsyncManager.ObjectNPrivateSealedIEnumerator1ObjectIEnumeratorIDisposableInObLoMaObObUnique;
using Object = UnityEngine.Object;

namespace MapMaker.Game
{
    /// <summary>
    /// The pin "Custom maps" on the board with contracts, alone and with others. The pin is one the game already has on
    /// every PC, so the game counts the votes for it by its own rules; which custom map it stands for is voted for in the
    /// list behind it (<see cref="MapTable"/>). When it is chosen, Start waits until every player has the map. Then the game
    /// opens its own loading page as for every contract, and that page waits until the furniture is there on every PC.
    /// Without the pin (after an update of the game) the editor's Play button still works. More: Tools/HOW-BOARD.md
    /// </summary>
    internal static class Board
    {
        private const float Often = 0.1f, HalfSecond = 0.5f, LoadingLook = 0.1f, VoteTime = 2.5f, StartTime = 20f, AnswerTime = 0.5f, MostWait = 300f;
        private const float FurnitureShare = 0.8f; // of the percentage on the loading page
        private const int CardSize = 256;
        private const string Custom = "Custom maps", PictureName = "MapMaker picture";
        private static readonly Vector2 Spot = new(-0.0134f, -0.0025f); // chosen by the user: under Ridgeview, a little over its edge
        private const float Smaller = 0.9f; // to fit above Asylum

        private static GameAccess.Room _room;
        private static MapTable _table;
        private static OwnMaps _own;
#if !OFFLINE
        private static ServerMaps _online; // null without a private server
#endif
        private static readonly LobbyShelf Shelf = new();
        private static readonly MapBoard List = new();

        private static Contract _pin;
        private static GameObject _shadow, _blocker;
        private static Map _map;
        private static bool _noPin, _starting, _shown, _voted;
        private static float _nextLook, _nextStep, _votedAt, _startedAt;

        private static MapBoard.View _view;
        private static int _seen = -1;
        private static readonly DrawList Screenful = new(); // used again for every picture
        private static DrawList _screen;
        private static readonly List<Object> Made = new(); // textures and sprites, until the menu comes back
        private static readonly HashSet<string> NoPicture = new();
        private static string _paints, _loadingOf;
        private static Task<MapImage> _painting, _loadingPicture;
        private static LoadingAsyncManager _page;
        private static string _about;

        private enum Gate { Open, Waiting, GivenUp }
        private static Gate _gate; // between the game's loading page and the match
        private static float _heldSince, _agreedAt, _share, _done, _nextRoom;

        // ── In the menu ─────────────────────────────────────────────────────────

        /// <summary>The main menu has loaded, for the first time or after a match.</summary>
        public static void MenuOpened()
        {
            Leave();
            foreach (Object old in Made) if (old != null) Object.Destroy(old);
            Made.Clear();
            (_pin, _map, _shadow, _page, _noPin, _shown, _nextLook) = (null, null, null, null, false, false, 0f);
            (_gate, _share) = (Gate.Open, 0f);
        }

        /// <summary>Every frame in the main menu and lobby.</summary>
        public static void Update()
        {
            Shelf.Frame();
            float now = Time.realtimeSinceStartup;
            if (_gate != Gate.Open)
            {
                if (_gate == Gate.Waiting && now >= _nextLook)
                {
                    _nextLook = now + LoadingLook;
                    Wait(now);
                }
                return;
            }
            if (Core.Together != null)
            {
                // The match is loading; the table stays, to compare the houses.
                if (now < _nextLook) return;
                _nextLook = now + LoadingLook;
                Describe();
                return;
            }
            if (now >= _nextLook)
            {
                _nextLook = now + HalfSecond;
                Look();
            }
            _screen = null;
            if (_table == null) return;
            if (now >= _nextStep)
            {
                _nextStep = now + Often;
                Step(now);
            }
            if (_blocker != null && _blocker.activeSelf != List.IsOpen) _blocker.SetActive(List.IsOpen);
            if (_view == null || _starting || !List.IsOpen) return;
            float scale = Screen.height / 1080f;
            _screen = Screenful;
            _screen.Ops.Clear();
            List.Frame(_screen, EditorWindow.ReadInput(scale, false), Screen.width / scale, _view);
        }

        public static void Draw() { if (_screen != null) EditorWindow.Paint(_screen); }

        /// <summary>Twice a second: the pin, and whether there is a room to share maps in.</summary>
        private static void Look()
        {
            bool on = Core.Playing == null && GameAccess.MayPlayTogether && ModToggles.ModToggleHelper.IsEnabled(Core.ModId, true);
            if (!on)
            {
                if (_table != null) Leave();
                if (_pin != null && _shown) Show(false);
                return;
            }
            if (_pin == null && !_noPin)
                try { Place(); }
                catch (Exception ex) { (_noPin, _pin) = (true, null); Core.Fail("CHECK BAD the pin for custom maps couldn't be made; the editor's Play button still works: " + ex); }
            if (_pin == null) return;
            if (!_shown || !_pin.gameObject.activeSelf) Show(true); // the game puts it away once more while the board gets ready
            if (_table == null) Enter();
            _room.Look();
            KeepVote();
            TellNews();
        }

        private static void Show(bool on)
        {
            _shown = on;
            _pin.gameObject.SetActive(on);
            if (_shadow != null) _shadow.SetActive(on);
        }

        private static void Enter()
        {
            _own ??= new OwnMaps(EditorWorld.Published) { Warn = Core.Fail };
            _room = new GameAccess.Room();
#if !OFFLINE
            FindServer();
#endif
#if !OFFLINE
            _table = new MapTable(_room, Shelf, Core.Version, new System.Random(), _online != null ? new IMapSource[] { _own, _online } : new IMapSource[] { _own }) { Tell = Say, Compared = Compared };
#else
            _table = new MapTable(_room, Shelf, Core.Version, new System.Random(), new IMapSource[] { _own }) { Tell = Say, Compared = Compared };
#endif
            _room.Received = (from, message) => _table?.Receive(Time.realtimeSinceStartup, from, message);
            List.PictureOf = id => World.Pictures.HasMap(id) ? id : null;
            List.Vote = (hash, on) => { _table.Vote(hash, on); KeepVote(); };
            List.Stop = () => _table.Cancel("The host stopped the start of the custom map");
            (_view, _seen, _voted, _votedAt, _starting) = (null, -1, false, 0f, false);
#if !OFFLINE
            _online?.Open();
#endif
#if OFFLINE
            Core.Log($"CHECK OK  the board has the pin for custom maps (alone)");
#else
            Core.Log($"CHECK OK  the board has the pin for custom maps ({(PhotonNetwork.OfflineMode ? "alone" : _room.Players.Count + " player(s) on the private server")})");
#endif
        }

#if !OFFLINE
        /// <summary>Also for singleplayer, as a map of the server can be played alone too. Whatever is wrong with the server, the board works without it.</summary>
        private static void FindServer()
        {
            try
            {
                IMapServer server = ServerAccess.Current;
                if (server == null) _online = null;
                else if (_online?.Server != server) _online = new ServerMaps(server, System.IO.Path.Combine(EditorWorld.Folder, "from server"));
            }
            catch (Exception ex) { _online = null; Core.Fail("CHECK BAD the maps of the server aren't on the board: " + ex); }
        }
#endif

        private static void TellNews()
        {
#if !OFFLINE
            while (_online != null && _online.News(out bool bad, out string text)) if (bad) Core.Warn(text); else Core.Log(text);
#endif
        }

        /// <summary>The room is gone, or a match without a custom map begins.</summary>
        private static void Leave()
        {
            List.Close();
            if (_blocker != null) Object.Destroy(_blocker);
            Shelf.Stop();
            TellNews();
#if !OFFLINE
            _online?.Close();
#endif
            _room?.Dispose();
            World.Pictures.ForgetMaps();
            (_table, _room, _view, _screen, _blocker, _painting, _loadingPicture, _loadingOf, _starting) = (null, null, null, null, null, null, null, null, false);
        }

        private static void Say(string text)
        {
            Core.Log("Custom maps: " + text);
            EditorWindow.Tell(text);
        }

        /// <summary>Ten times a second.</summary>
        private static void Step(float now)
        {
            _table.Update(now);
            // The game answers with LoadScene on all PCs; without that nobody should keep waiting.
            if (_starting && now > _startedAt + StartTime) { _starting = false; _table.Cancel("The game didn't start the match"); }
            if (_table.Chosen is { } chosen && chosen.Hash != _loadingOf)
                (_loadingOf, _loadingPicture) = (chosen.Hash, Task.Run(() => Ready(PublishedPictures.Read(chosen.Map, EditorWorld.Published.Folder)?.Find(p => p.Floor == 0) ?? MapPicture.Draw(chosen.Map, 0))));
            if (_table.Open()) { Launch(now); return; }
            Paint();
            if (!List.IsOpen) { _view = null; return; } // nobody looks at it
#if !OFFLINE
            string online = _online?.State;
#else
            string online = null;
#endif
            if (_view == null || _table.Version != _seen)
            {
                _seen = _table.Version;
                _view = new MapBoard.View(_table.Cards(), _table.Status, _table.Obstacle(), _table.IsHost, _room.Players.Count, _own.Damaged) { Server = online };
                return;
            }
            string problem = _table.Obstacle(); // this also changes by itself as time goes by
            if (problem != _view.Problem || _own.Damaged != _view.Damaged || online != _view.Server) _view = _view with { Problem = problem, Damaged = _own.Damaged, Server = online };
        }

        /// <summary>Pictures for the cards, one after the other on another thread: read when this player published the map, drawn once when it came from somebody else.</summary>
        private static void Paint()
        {
            if (_painting != null)
            {
                if (!_painting.IsCompleted) return;
                try { World.Pictures.AddMap(_paints, _painting.Result); }
                catch (Exception ex) { NoPicture.Add(_paints); Core.Fail("A picture of a map couldn't be made: " + (ex.InnerException ?? ex).Message); }
                _painting = null;
            }
            if (!List.IsOpen || _view == null) return;
            foreach (MapTable.Card card in List.Near)
            {
                string hash = card.Offer.Hash;
                if (card.Map == null || World.Pictures.HasMap(hash) || NoPicture.Contains(hash)) continue;
                MapData map = card.Map;
                bool mine = _own.Get(hash) != null;
                (_paints, _painting) = (hash, Task.Run(() => Ready(mine ? PublishedPictures.ReadCard(map, EditorWorld.Published.Folder) ?? throw new InvalidOperationException($"publish \"{map.Name}\" again to get one")
                    : MapPicture.Card(map, CardSize))));
                return;
            }
        }

        /// <summary>The slow part of making a texture, on the thread that drew it.</summary>
        private static MapImage Ready(MapImage image) { image.Levels(); return image; }

        // ── The pin ─────────────────────────────────────────────────────────────

        private static void Place()
        {
            LevelSelectionManager board = GameAccess.Board;
            if (board == null || !GameAccess.LobbyShown) return; // not yet
            var (pin, example) = GameAccess.FindPins(board);
            if (pin == null || example == null) throw new InvalidOperationException($"{(pin == null ? "the hidden pin" : "Tanglewood's pin")} isn't there");
            Map hidden = GameAccess.MapOf(pin), like = GameAccess.MapOf(example);

            // Its own map says that it is the developers' test level, which the game may treat in another way; so a copy of a normal one.
            _map = Keep(Object.Instantiate((Object)like).Cast<Map>());
            _map.name = "MapMaker map";
            string scene = MapSwitch.SceneOf(like);
            _map.sceneName = scene[..(scene.LastIndexOf('/') + 1)] + Build.MapBuilder.BaseScene;
            _map.eventOverrides = new Il2CppSystem.Collections.Generic.List<Map.EventOverride>();
            _map.mapName = Custom;
            (_map.uniqueMapID, _map.activityID, _map.mapFlags) = (hidden.uniqueMapID, hidden.activityID, hidden.mapFlags); // the button "all maps" leaves it out
            (_map.totalRooms, _map.totalFloors) = (0, 0);
            GameAccess.SetMap(pin, _map);
            GameAccess.Unlock(pin);

            RectTransform at = pin.GetComponent<RectTransform>(), other = example.GetComponent<RectTransform>();
            at.localScale = other.localScale * Smaller;
            at.anchoredPosition3D = new Vector3(Spot.x, Spot.y, 0f);
            at.localRotation = Quaternion.Euler(0f, 0f, 2f);
            Transform shadow = at.parent.Find("UI Shadow");
            if (shadow != null)
            {
                _shadow = Object.Instantiate(shadow.gameObject, at.parent);
                _shadow.name = "MapMaker shadow";
                RectTransform dark = _shadow.GetComponent<RectTransform>();
                dark.anchoredPosition3D = new Vector3(Spot.x + 0.0002f, Spot.y - 0.0004f, 0f);
                dark.localRotation = at.localRotation;
                dark.localScale *= Smaller;
                _shadow.transform.SetAsLastSibling();
            }
            at.SetAsLastSibling(); // over the other pins, on its own shadow; the game finds pins by its list, not by this order

            // A photo with a white edge, as the other pins.
            Image paper = pin.GetComponent<Image>();
            (paper.sprite, paper.color) = (null, Color.white);
            if (pin.levelNameText != null) pin.levelNameText.text = Custom;

            Button button = pin.voteButton;
            button.onClick.RemoveAllListeners(); // the game's own is a vote
            button.onClick.AddListener((UnityAction)Open);
            button.interactable = true;
            _pin = pin;
            PutPicture();
        }

        private static void PutPicture()
        {
            try
            {
                Texture2D house = World.Pictures.Lasting("house." + Presets.First) ?? throw new InvalidOperationException("no picture of a house");
                Sprite photo = Photo(house);
                var inner = new GameObject(PictureName) { layer = _pin.gameObject.layer };
                RectTransform area = inner.AddComponent<RectTransform>();
                area.SetParent(_pin.transform, false);
                area.SetAsFirstSibling();
                area.sizeDelta = new Vector2(0.0298f, 0.0290f);
                area.anchoredPosition = new Vector2(0f, 0.0038f);
                Image image = inner.AddComponent<Image>();
                (image.sprite, image.raycastTarget, image.preserveAspect) = (photo, false, false);
            }
            catch (Exception ex) { Core.Fail("The pin for custom maps has no picture: " + (ex.InnerException ?? ex).Message); }
        }

        private static Sprite Photo(Texture2D texture)
        {
            Keep(texture);
            return Keep(Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f));
        }

        /// <summary>Kept out of the scenes, or the next one to load takes it away.</summary>
        private static T Keep<T>(T made) where T : Object
        {
            made.hideFlags = HideFlags.HideAndDontSave;
            Made.Add(made);
            return made;
        }

        /// <summary>The pin was clicked.</summary>
        private static void Open()
        {
            if (_table == null) return;
            if (_blocker == null)
            {
                // Takes the clicks away from what is behind the list.
                _blocker = new GameObject("MapMaker blocker") { layer = 5 };
                Canvas canvas = _blocker.AddComponent<Canvas>();
                (canvas.renderMode, canvas.sortingOrder) = (RenderMode.ScreenSpaceOverlay, 30000);
                _blocker.AddComponent<GraphicRaycaster>();
                var area = new GameObject("Area") { layer = 5 };
                RectTransform all = area.AddComponent<RectTransform>();
                all.SetParent(_blocker.transform, false);
                (all.anchorMin, all.anchorMax, all.sizeDelta) = (Vector2.zero, Vector2.one, Vector2.zero);
                area.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.01f); // what can't be seen at all isn't clicked
            }
            List.Open();
            _nextStep = 0f; // what it shows is made in the next step
        }

        // ── Votes ───────────────────────────────────────────────────────────────

        /// <summary>The game's own vote for the pin follows the votes in the list, so the game counts it like every other contract.</summary>
        private static void KeepVote()
        {
            float now = Time.realtimeSinceStartup;
            if (_table.Busy || _starting || now < _votedAt + VoteTime || GameAccess.VotedFor(_pin) is not { } there) return; // a vote takes a moment to come round
            bool wanted = _table.MyVotes > 0;
            if (there == wanted) { _voted = there; return; }
            if (wanted && _voted) { _voted = false; _table.ForgetVotes(); return; } // taken away with one of the game's buttons
            (_votedAt, _voted) = (now, false);
            if (wanted) _pin.Vote(); else _pin.Unvote();
        }

        // ── Start ───────────────────────────────────────────────────────────────

        /// <summary>The host pressed Start.</summary>
        /// <returns>False when the game has to wait: the custom map isn't ready everywhere.</returns>
        private static bool StartPressed()
        {
            if (_starting) return true;
            var chosen = GameAccess.Chosen;
            if (_pin == null || Core.Playing != null || chosen == null || !chosen.Contains(_pin)) return true;
#if OFFLINE
            if (_table == null) { Say("Custom maps can only be played alone."); return false; }
#else
            if (_table == null) { Say("Custom maps can only be played alone or on the private server."); return false; }
#endif
            if (_table.Busy) return false;
            // The game would take one of them by chance; that has to be done now, to know whether there is something to wait for.
            Contract one = chosen[UnityEngine.Random.Range(0, chosen.Count)];
            Only(chosen, one);
            if (one.Pointer != _pin.Pointer) return true;
            if (_table.Begin() is { } why) Say(why);
            return false;
        }

        private static void Only(Il2CppSystem.Collections.Generic.List<Contract> chosen, Contract one)
        {
            chosen.Clear();
            chosen.Add(one);
        }

        private static void Launch(float now)
        {
            (_starting, _startedAt) = (true, now);
            List.Close();
            Only(GameAccess.Chosen, _pin);
            Core.Log($"Everybody has \"{_table.Chosen.Map.Name}\"; starting");
            GameAccess.Server.StartGame();
        }

        /// <summary>On every PC, as the game opens its loading page.</summary>
        private static void MatchLoads(int index)
        {
            Contract contract = GameAccess.ContractAt(index);
            MapPack pack = _table?.Chosen;
            bool own = _pin != null && contract != null && contract.Pointer == _pin.Pointer;
            if (!own || pack == null)
            {
                if (own) Core.Fail("CHECK BAD the host starts a custom map that this PC hasn't agreed to; the game's own test level is loaded");
                Leave();
                return;
            }
            MapData map = pack.Map;
            MapOffer offer = OwnMaps.OfferOf(pack);
            (_map.mapName, _map.totalRooms, _map.totalFloors) = (map.Name, offer.Rooms, offer.Floors);
            _about = $"{offer.Rooms} rooms, {offer.Floors} floor(s){(offer.Maker == "" ? "" : ", made by " + offer.Maker)}. A house made with the Map Maker.";
            _page = Resources.FindObjectsOfTypeAll<LoadingAsyncManager>().FirstOrDefault(p => p.gameObject.scene.IsValid());
            try
            {
                if (_loadingOf != pack.Hash || !_loadingPicture.Wait(2000)) throw new TimeoutException("it isn't ready");
                Sprite photo = Photo(Build.TruckMap.Texture(_loadingPicture.Result));
                (_map.loadingSpriteLarge, _map.loadingSpriteSmall) = (photo, photo);
            }
            catch (Exception ex) { Core.Fail("The loading screen shows another house: " + (ex.InnerException ?? ex).Message); }
            List.Close();
#if !OFFLINE
            _online?.Stop(); // everybody has the map
#endif
            if (_blocker != null) _blocker.SetActive(false);
            (_view, _screen, _starting) = (null, null, false);
            _done = _table.Percent;
            _share = _done >= 100f ? 0f : FurnitureShare; // nothing to get: the page only counts the level
            (_gate, _heldSince, _agreedAt, _nextLook, _nextRoom) = (Gate.Waiting, Time.realtimeSinceStartup, 0f, 0f, 0f);
        }

        /// <summary>Ten times a second while the game's loading page waits for the furniture.</summary>
        private static void Wait(float now)
        {
            Describe();
            if (now >= _nextRoom)
            {
                _nextRoom = now + HalfSecond;
                if (!GameAccess.MayPlayTogether) { GiveUp("the room is gone"); return; }
                _room.Look();
            }
            _table.Update(now);
            _done = Mathf.Max(_done, _table.Percent);
            if (_table.Agreed is not { } agreed)
            {
                if (!_table.Busy) GiveUp("the start was stopped");
                else if (now > _heldSince + MostWait) GiveUp("it takes too long");
                return;
            }
            if (_agreedAt == 0f) _agreedAt = now;
            if (now < _agreedAt + AnswerTime) return; // the host still has to hear that this PC knows
            _table.MatchBegins();
            Core.PlayTogether(agreed);
            _gate = Gate.Open;
            Core.Log($"CHECK OK  custom map \"{agreed.Pack.Map.Name}\" for {_room.Players.Count} player(s), {agreed.Pack.Hash[..16]}, {agreed.LeaveOut.Count} thing(s) left out by all; the loading page waited {now - _heldSince:0.0} s for it");
        }

        /// <summary>There is no way back from the loading page to the lobby, so to the main menu.</summary>
        private static void GiveUp(string why)
        {
            _gate = Gate.GivenUp;
            Core.Fail("CHECK BAD the custom map isn't started: " + why);
            GameAccess.LeaveRoom();
        }

        /// <summary>What the loading page counts: first the furniture, then the level.</summary>
        private static float Progress(float level) => _share == 0f ? level : _gate != Gate.Open ? _share * _done / 100f : Core.Together == null ? level : _share + (1f - _share) * level;

        /// <summary>The loading screen takes its text from the game's own list, so it is put there afterwards.</summary>
        private static void Describe()
        {
            if (_page == null || _page.mapNameText == null || _page.mapDescriptionText == null || _page.mapNameText.text != _map.mapName) return;
            _page.mapDescriptionText.text = _about;
            _page = null;
        }

        // ── In the match ────────────────────────────────────────────────────────

        /// <summary>The house stands; the others hear what this PC made of it.</summary>
        public static void HouseBuilt(Agreement agreed, (ulong ids, ulong things) made)
        {
            Core.Log($"CHECK      map {agreed.Pack.Hash[..16]}, network IDs {made.ids:X16}, house {made.things:X16}: the same for every player");
            _share = 0f;
            _table?.Built(Time.realtimeSinceStartup, agreed.Number, made.ids, made.things);
        }

        /// <summary>Once a second in a match with a custom map.</summary>
        /// <returns>False when everybody has been heard.</returns>
        public static bool Compare()
        {
            if (_table == null || !PhotonNetwork.InRoom) return false;
            _room.Look();
            if (_table.Compare(Time.realtimeSinceStartup)) return true;
            Leave();
            return false;
        }

        private static void Compared(bool same, string text)
        {
            if (same) { Core.Log("CHECK OK  " + text); return; }
            Core.Fail("CHECK BAD " + text);
            EditorWindow.Tell("Not everybody has the same house. The log says more.");
        }

        // ── The game's own steps ────────────────────────────────────────────────

        [HarmonyPatch]
        private static class Steps
        {
            private const int ReadyToLoad = 3; // where the page's routine is after it has saved the game

            [HarmonyPatch(typeof(Contract), nameof(Contract.ToggleVote)), HarmonyPrefix]
            private static bool Toggle(Contract __instance)
            {
                if (_pin == null || __instance.Pointer != _pin.Pointer) return true;
                Open();
                return false;
            }

            [HarmonyPatch(typeof(ServerManager), nameof(ServerManager.StartGame)), HarmonyPrefix]
            private static bool Start(ref Il2CppSystem.Threading.Tasks.Task __result)
            {
                try { if (StartPressed()) return true; }
                catch (Exception ex) { Core.Fail("Starting a custom map went wrong: " + ex); Say("The custom map can't be started. Vote for one of the game's own maps."); }
                __result = Il2CppSystem.Threading.Tasks.Task.CompletedTask;
                return false;
            }

            [HarmonyPatch(typeof(ServerManager), nameof(ServerManager.LoadScene)), HarmonyPrefix]
            private static void Load(int __0)
            {
                try { MatchLoads(__0); }
                catch (Exception ex) { Core.Fail("CHECK BAD the custom map for the match: " + ex); }
            }

            /// <summary>The page is open and filled in; its next step is to clean up and load the level. It asks again every picture.</summary>
            [HarmonyPatch(typeof(Loading), nameof(Loading.MoveNext)), HarmonyPrefix]
            private static bool Next(Loading __instance, ref bool __result)
            {
                if (_gate == Gate.Open || __instance.__1__state != ReadyToLoad) return true;
                if (_gate == Gate.Waiting && Time.realtimeSinceStartup > _heldSince + MostWait + StartTime) GiveUp("nothing happens any more");
                __instance.__2__current = null;
                __result = true;
                return false;
            }

            [HarmonyPatch(typeof(PhotonNetwork), nameof(PhotonNetwork.LevelLoadingProgress), MethodType.Getter), HarmonyPostfix]
            private static void Percentage(ref float __result) => __result = Progress(__result);
        }
    }
}
