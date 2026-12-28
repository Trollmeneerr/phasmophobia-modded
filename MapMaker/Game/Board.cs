using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Pun;
using Il2CppTMPro;
using MapMaker.Data;
using MapMaker.Editor;
using MapMaker.Net;
using MapMaker.World;
using UnityEngine;
using UnityEngine.UI;
using Loading = Il2Cpp.LoadingAsyncManager.ObjectNPrivateSealedIEnumerator1ObjectIEnumeratorIDisposableInObLoMaObObUnique;
using Object = UnityEngine.Object;

namespace MapMaker.Game
{
    /// <summary>
    /// The custom maps on the board with contracts, alone and with others. For the game they are one pin that it already has on
    /// every PC, so it counts the votes by its own rules; that pin isn't seen. Which custom map it stands for is voted for on
    /// a page of the board (<see cref="MapTable"/>), behind the button "Custom maps". When it is chosen, Start waits until every player has the map. Then the game
    /// opens its own loading page as for every contract, and that page waits until the furniture is there on every PC.
    /// Without the pin (after an update of the game) the editor's Test button still works. More: Tools/HOW-BOARD.md
    /// </summary>
    internal static class Board
    {
        private const float Often = 0.1f, HalfSecond = 0.5f, LoadingLook = 0.1f, VoteTime = 2.5f, StartTime = 20f, AnswerTime = 0.5f, MostWait = 300f;
        private const float FurnitureShare = 0.8f; // of the percentage on the loading page
        private const int CardSize = 256;
        private const string Custom = "Custom maps", Back = "Back";
        private const float LoadingShape = 1.697f; // width by height of both pictures on the game's loading page

        private static GameAccess.Room _room;
        private static MapTable _table;
        private static OwnMaps _own;
#if !OFFLINE
        private static ServerMaps _online; // null without a private server
#endif
        private static readonly LobbyShelf Shelf = new();

        private static Contract _pin;
        private static Page _page;
        private static Map _map;
        private static bool _noPin, _starting, _shown, _voted;
        private static float _nextLook, _nextStep, _votedAt, _startedAt;

        private static int _seen = -1, _counted = -1;
        private static string _status = "";
        private static bool _lobby; // the first page of the lobby is on the screen
        private static readonly List<Object> Made = new(); // textures and sprites, until the menu comes back
        private static readonly HashSet<string> NoPicture = new(), Wanted = new(); // Wanted: cards on the screen without a picture
        private const int MostAsked = 20;
        private static readonly Dictionary<string, int> Asked = new(); // how often a cover wasn't there yet
        private static (Map map, Sprite large, Sprite small) _lent; // a contract of the game that shows the pictures of a test
        private static string _paints, _loadingOf;
        private static Task<MapImage> _painting, _loadingPicture;
        private static LoadingAsyncManager _loading;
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
            if (_lent.map != null) (_lent.map.loadingSpriteLarge, _lent.map.loadingSpriteSmall) = (_lent.large, _lent.small);
            _lent = default;
            _page?.Destroy();
            (_pin, _map, _page, _loading, _noPin, _shown, _lobby, _nextLook) = (null, null, null, null, false, false, false, 0f);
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
            if (_table == null) return;
            if (now >= _nextStep)
            {
                _nextStep = now + Often;
                Step(now);
            }
            _page.Update();
        }

        /// <summary>Twice a second: the pin and its page, and whether there is a room to share maps in.</summary>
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
                catch (Exception ex) { (_noPin, _pin) = (true, null); Core.Fail("CHECK BAD the pin for custom maps couldn't be made; the editor's Test button still works: " + ex); }
            if (_pin == null) return;
            if (!_shown || !_pin.gameObject.activeSelf) Show(true); // the game puts it away once more while the board gets ready
            if (_table == null) Enter();
            bool lobby = GameAccess.LobbyShown;
            if (_page.IsOpen && (!_page.OnScreen || lobby && !_lobby)) ShowPage(false); // the player went away from the board
            _lobby = lobby;
            _room.Look();
            KeepVote();
            TellNews();
        }

        private static void Show(bool on)
        {
            _shown = on;
            _pin.gameObject.SetActive(on);
            _page?.Offer(on);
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
            (_seen, _counted, _status, _voted, _votedAt, _starting) = (-1, -1, "", false, 0f, false);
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
            ShowPage(false);
            Shelf.Stop();
            TellNews();
#if !OFFLINE
            _online?.Close();
#endif
            _room?.Dispose();
            World.Pictures.ForgetMaps();
            ServerPhotos.Forget();
            (_table, _room, _painting, _loadingPicture, _loadingOf, _starting) = (null, null, null, null, null, false);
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
            {
                ServerPhotos.Want(chosen.Hash);
                (_loadingOf, _loadingPicture) = (chosen.Hash, Task.Run(() => Ready(PublishedPictures.Read(chosen.Map, EditorWorld.Published.Folder)?.Find(p => p.Floor == 0) ?? MapPicture.Draw(chosen.Map, 0))));
            }
            if (_table.Open()) { Launch(now); return; }
            Paint();
            if (_table.Version != _counted) Count();
            if (!_page.IsOpen) return; // nobody looks at it
#if !OFFLINE
            string online = _online?.State;
#else
            string online = null;
#endif
            if (_table.Version != _seen)
            {
                (_seen, _status) = (_table.Version, _table.Status);
                List<MapTable.Card> cards = _table.Cards();
                var entries = new List<BoardCards.Entry>(cards.Count);
                foreach (MapTable.Card card in cards) entries.Add(EntryOf(card));
                _page.Set(entries, online != null);
            }
            string problem = _table.Obstacle(); // this also changes by itself as time goes by
            if (_status != "") _page.Say(_status, _table.IsHost);
            else if (problem != null) _page.Say(problem, false);
            else if (_own.Damaged > 0) _page.Say(_own.Damaged == 1 ? "One of your published maps can't be read. Publish it again." : "Some of your published maps can't be read. Publish them again.", false);
            else _page.Say(online ?? "", false);
        }

        private static BoardCards.Entry EntryOf(MapTable.Card card)
        {
            MapOffer map = card.Offer;
            string hash = map.Hash;
            bool mine = card.Mine;
            string under = card.Votes > 0 ? $"{card.Votes} {(card.Votes == 1 ? "vote" : "votes")}{(mine ? ", also yours" : "")}"
                : card.Map == null ? $"Getting it: {card.Percent}%"
                : string.IsNullOrEmpty(map.Maker) ? $"{map.Rooms} {(map.Rooms == 1 ? "room" : "rooms")}" : "By " + map.Maker;
            return new BoardCards.Entry(hash, map.Name, under, () => CoverOf(hash, map.Name), mine, () => Vote(hash, !mine)) { Hover = () => ShowRooms(map) };
        }

        /// <summary>The votes changed: the rooms and floors at the top are those of the map with the most, as with the game's own.</summary>
        private static void Count()
        {
            _counted = _table.Version;
            MapTable.Card most = null;
            foreach (MapTable.Card card in _table.Cards())
            {
                if (card.Votes > 0) ServerPhotos.Want(card.Offer.Hash);
                if (most == null || card.Votes > most.Votes) most = card;
            }
            if (most != null && (_page.IsOpen || most.Votes > 0)) ShowRooms(most.Offer);
        }

        /// <summary>The game writes them itself, from the map that our pin has.</summary>
        private static void ShowRooms(MapOffer map)
        {
            (_map.totalRooms, _map.totalFloors) = (map.Rooms, map.Floors);
            if (_page.IsOpen) GameAccess.PointAt(_pin);
        }

        private static void Vote(string hash, bool on)
        {
            if (_table == null || _starting || _table.Status != "") return;
            _table.Vote(hash, on);
            KeepVote();
            _nextStep = 0f;
        }

        /// <summary>The player's own cover, only for a map that this player published; else a drawn one, which is made when it isn't there yet.</summary>
        private static Texture2D CoverOf(string hash, string name)
        {
            if (_own.Get(hash) != null)
            {
                Texture2D cover = Photos.Get(name, MapPhoto.Cover);
                if (cover != null) return cover;
                // They are read one at a time, so it may only be waiting for its turn; not for ever, as it may be damaged.
                if (MapPhotos.Has(EditorWorld.Maps, name, MapPhoto.Cover) && (Asked[hash] = Asked.GetValueOrDefault(hash) + 1) < MostAsked) return null;
            }
            else if (ServerPhotos.Has(hash, MapPhoto.Cover))
            {
                Texture2D cover = ServerPhotos.Get(hash, MapPhoto.Cover);
                if (cover != null || (Asked[hash] = Asked.GetValueOrDefault(hash) + 1) < MostAsked) return cover;
            }
            if (World.Pictures.HasMap(hash)) return World.Pictures.Get(hash);
            if (!NoPicture.Contains(hash)) Wanted.Add(hash);
            return null;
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
            if (!_page.IsOpen || Wanted.Count == 0) return;
            foreach (MapTable.Card card in _table.Cards())
            {
                string hash = card.Offer.Hash;
                if (card.Map == null || !Wanted.Remove(hash) || World.Pictures.HasMap(hash)) continue;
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

            // The pin itself isn't seen or clicked, but it stays switched on: the game counts the votes for it.
            Page page = new(pin, () => ShowPage(!_page.IsOpen), () => _table?.Cancel("The host stopped the start of the custom map"));
            pin.voteButton.onClick.RemoveAllListeners(); // the game's own is a vote
            (_pin, _page) = (pin, page);
            page.Offer(_shown);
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

        /// <summary>The contracts of the game, or the custom maps in their place.</summary>
        private static void ShowPage(bool maps)
        {
            if (maps && _table == null || _page == null || _page.IsOpen == maps) return;
            _page.Open(maps);
            Wanted.Clear();
            Asked.Clear();
            (_seen, _counted, _nextStep) = (-1, -1, 0f); // what it shows is made in the next step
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
            // Also when the player presses Start: a test of the editor never costs items.
            if (Core.Playing != null && Core.Together == null && GameAccess.IsSolo) TestRules.KeepItems(); else TestRules.Back();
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
            ShowPage(false);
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
                if (!own && contract != null && Core.Playing is { } tested) Lend(GameAccess.MapOf(contract), tested.Name);
                return;
            }
            MapData map = pack.Map;
            MapOffer offer = OwnMaps.OfferOf(pack);
            (_map.mapName, _map.totalRooms, _map.totalFloors) = (map.Name, offer.Rooms, offer.Floors);
            _about = $"{offer.Rooms} rooms, {offer.Floors} floor(s){(offer.Maker == "" ? "" : ", made by " + offer.Maker)}. A house made with the Map Maker.";
            _loading = Resources.FindObjectsOfTypeAll<LoadingAsyncManager>().FirstOrDefault(p => p.gameObject.scene.IsValid());
            try
            {
                if (_loadingOf != pack.Hash || !_loadingPicture.Wait(2000)) throw new TimeoutException("it isn't ready");
                Sprite photo = Photo(Build.TruckMap.Texture(_loadingPicture.Result));
                (_map.loadingSpriteLarge, _map.loadingSpriteSmall) = (photo, photo);
            }
            catch (Exception ex) { Core.Fail("The loading screen shows another house: " + (ex.InnerException ?? ex).Message); }
            string mine = _own.Get(pack.Hash) != null ? map.Name : null;
            LoadingPictures(_map, kind => (mine != null ? OwnFile(mine, kind) : null) ?? ServerPhotos.Bytes(pack.Hash, kind));
            ShowPage(false);
#if !OFFLINE
            _online?.Stop(); // everybody has the map
#endif
            _starting = false;
            _done = _table.Percent;
            _share = _done >= 100f ? 0f : FurnitureShare; // nothing to get: the page only counts the level
            (_gate, _heldSince, _agreedAt, _nextLook, _nextRoom) = (Gate.Waiting, Time.realtimeSinceStartup, 0f, 0f, 0f);
        }

        /// <summary>A test of the editor is loaded as one of the game's own contracts, which gets its pictures back in the menu.</summary>
        private static void Lend(Map map, string name)
        {
            if (map == null) return;
            if (_lent.map == null) _lent = (map, map.loadingSpriteLarge, map.loadingSpriteSmall);
            LoadingPictures(map, kind => OwnFile(name, kind));
        }

        private static byte[] OwnFile(string name, MapPhoto kind) =>
            !string.IsNullOrEmpty(name) && MapPhotos.Has(EditorWorld.Maps, name, kind) ? File.ReadAllBytes(MapPhotos.PathOf(EditorWorld.Maps, name, kind)) : null;

        /// <summary>The pictures that the maker took for the loading page; without one that place stays as it is.</summary>
        private static void LoadingPictures(Map map, Func<MapPhoto, byte[]> file)
        {
            Sprite large = LoadingPicture(file, MapPhoto.Loading), small = LoadingPicture(file, MapPhoto.Support);
            if (large != null) map.loadingSpriteLarge = large;
            if (small != null) map.loadingSpriteSmall = small;
            if (large != null || small != null) Core.Log($"CHECK OK  the loading page has the maker's own {(large == null ? "small picture" : small == null ? "large picture" : "pictures")}");
        }

        /// <summary>Read for the loading page alone, so nothing else takes it away while it is shown.</summary>
        private static Sprite LoadingPicture(Func<MapPhoto, byte[]> file, MapPhoto kind)
        {
            try
            {
                if (file(kind) is not { } jpg) return null;
                Texture2D texture = Keep(new Texture2D(2, 2, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp });
                if (!ImageConversion.LoadImage(texture, new Il2CppStructArray<byte>(jpg), true)) throw new InvalidDataException("the engine can't read it");
                // The page stretches a picture to its place, so what is too much is cut off.
                float wide = Mathf.Min(texture.width, texture.height * LoadingShape), high = Mathf.Min(texture.height, texture.width / LoadingShape);
                return Keep(Sprite.Create(texture, new Rect((texture.width - wide) / 2f, (texture.height - high) / 2f, wide, high), new Vector2(0.5f, 0.5f), 100f));
            }
            catch (Exception ex) { Core.Fail($"CHECK BAD the maker's picture {kind} isn't on the loading page: {ex.Message}"); return null; }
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
            if (_loading == null || _loading.mapNameText == null || _loading.mapDescriptionText == null || _loading.mapNameText.text != _map.mapName) return;
            _loading.mapDescriptionText.text = _about;
            _loading = null;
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
            EditorWindow.Tell("Not everybody has the same house.");
        }

        // ── The page ────────────────────────────────────────────────────────────

        /// <summary>The button beside the event selector, and the custom maps that hang on the same board in the place of the game's own.</summary>
        private sealed class Page
        {
            // Between the event selector's row and the edge of the board; measured in the game's scene.
            private const float Row = 0.0527f, RowHigh = 0.0086f;
            private static readonly Vector2 Centre = new(0f, -0.0157f), Size = new(0.218f, 0.1246f);

            private readonly Transform _canvas;
            private readonly Canvas _screen;
            private readonly CanvasGroup _whole;
            private readonly GameObject _button, _strip, _stop;
            private readonly Action<string> _name;
            private readonly Action<string> _tell;
            private readonly BoardCards _cards;
            private readonly List<(CanvasGroup group, float alpha, bool clicks, bool works)> _away = new();
            private readonly List<Renderer> _pins = new(); // the 3D pins aren't hidden by a CanvasGroup
            private string _said = "";

            public bool IsOpen { get; private set; }
            public bool OnScreen => _screen != null && _screen.isActiveAndEnabled && (_whole == null || _whole.alpha > 0.01f);

            public Page(Contract pin, Action turn, Action stop)
            {
                _canvas = pin.transform.parent.parent;
                (_screen, _whole) = (_canvas.GetComponent<Canvas>(), _canvas.GetComponent<CanvasGroup>());
                Hide(Group(pin.gameObject));
                foreach (Renderer part in pin.GetComponentsInChildren<Renderer>(true)) part.forceRenderingOff = true;

                BoardCards.Tapes tapes = BoardCards.Tapes.Find();
                TMP_FontAsset font = tapes.Font ?? pin.levelNameText?.font;
                _cards = new BoardCards(_canvas, "MapMaker maps", Centre, Size, 6, 3, font, null);
                // In one row with the event selector, white on black like the title.
                (_button, _name) = BoardCards.TextButton(_canvas, "MapMaker button", new Vector2(-0.058f, Row), new Vector2(0.040f, RowHigh), Custom, font, tapes.Black, turn, true);
                (_strip, _tell) = BoardCards.TextButton(_canvas, "MapMaker line", new Vector2(0.029f, Row), new Vector2(0.124f, RowHigh), "", font, tapes.Black, null, true);
                _strip.GetComponent<Button>().enabled = false; // only a text
                (_stop, _) = BoardCards.TextButton(_canvas, "MapMaker stop", new Vector2(0.102f, Row), new Vector2(0.018f, RowHigh), "Stop", font, tapes.Black, stop, true);
                foreach (GameObject part in new[] { _button, _strip, _stop }) part.SetActive(false);
                CursorOnTop();
            }

            /// <summary>The button is there only when custom maps can be played.</summary>
            public void Offer(bool on) { if (_button != null) _button.SetActive(on); }

            public void Open(bool on)
            {
                IsOpen = on;
                if (_button == null) return; // the level is gone
                PutBack();
                if (on) { PutAway("Map Selection"); PutAway("Quick Map Selection"); }
                _cards.Shown = on;
                _name(on ? Back : Custom);
                if (!on) Say("", false);
            }

            private void CursorOnTop()
            {
                Transform cursor = _canvas.Find("Gamepad Cursor");
                if (cursor != null) cursor.SetAsLastSibling();
            }

            /// <summary>It stays switched on, because the game's scripts go on with it.</summary>
            private void PutAway(string name)
            {
                Transform part = _canvas.Find(name);
                if (part == null) { Core.Warn($"CHECK BAD \"{name}\" isn't on the board"); return; }
                CanvasGroup group = Group(part.gameObject);
                _away.Add((group, group.alpha, group.blocksRaycasts, group.interactable));
                Hide(group);
                foreach (Renderer pin in part.GetComponentsInChildren<Renderer>(true))
                    if (!pin.forceRenderingOff) { pin.forceRenderingOff = true; _pins.Add(pin); }
            }

            private void PutBack()
            {
                foreach (var (group, alpha, clicks, works) in _away)
                    if (group != null) (group.alpha, group.blocksRaycasts, group.interactable) = (alpha, clicks, works);
                foreach (Renderer pin in _pins) if (pin != null) pin.forceRenderingOff = false;
                _away.Clear();
                _pins.Clear();
            }

            public void Set(List<BoardCards.Entry> entries, bool server)
            {
#if OFFLINE
                _cards.Empty = "There are no published maps yet. Open one of yours in the Map Editor on the main menu and choose Publish.";
#else
                _cards.Empty = (server ? "There are no maps here or on the server yet." : "There are no published maps yet.") + " Open one of yours in the Map Editor on the main menu and choose Publish.";
#endif
                _cards.Set(entries);
            }

            /// <summary>The line beside the button; empty: it isn't there.</summary>
            public void Say(string text, bool stop)
            {
                if (_stop.activeSelf != stop) _stop.SetActive(stop);
                if (_said == text) return;
                _said = text;
                _tell(text);
                _strip.SetActive(text != "");
            }

            /// <summary>Every frame.</summary>
            public void Update() { if (IsOpen) _cards.Update(); }

            public void Destroy()
            {
                IsOpen = false;
                _cards.Destroy();
                foreach (GameObject made in new[] { _button, _strip, _stop }) if (made != null) Object.Destroy(made);
            }

            private static CanvasGroup Group(GameObject on)
            {
                CanvasGroup group = on.GetComponent<CanvasGroup>();
                return group != null ? group : on.AddComponent<CanvasGroup>();
            }

            private static void Hide(CanvasGroup group) => (group.alpha, group.blocksRaycasts, group.interactable) = (0f, false, false);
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
                ShowPage(true);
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
                Lobby.Loads();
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
