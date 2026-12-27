using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using Il2CppDoozy.Runtime.UIManager.Containers;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Pun;
using MapMaker.Data;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MapMaker.Game
{
    /// <summary>
    /// The only place that uses the game's scrambled member names. What each one is was read from Bleasdale's and
    /// Test_Level's scene data in 0.21.1.0; after a game update, check them here.
    /// </summary>
    internal static partial class GameAccess
    {
        public static LevelController Level => LevelController.field_Public_Static_LevelController_0;
        public static GhostAI Ghost => Level?.field_Public_GhostAI_0;
        /// <summary>The favourite room; the level controller only has the room the ghost is in now.</summary>
        public static LevelRoom GhostRoom => Ghost?.field_Public_GhostInfo_0?.field_Public_LevelRoom_0;
        /// <summary>Also true in some ghost events.</summary>
        public static bool IsHunting(GhostAI ghost) => ghost.field_Public_Boolean_6;
        /// <summary>False when the ghost's setup was broken off; then nothing that needs evidence works.</summary>
        public static bool GhostHasEvidenceList => Ghost?.field_Public_GhostInfo_0?.field_Public_ValueTypePublicSealedObLiOb1InLi1BoStObUnique_0?.field_Public_List_1_EnumPublicSealedvaNoEMSpulGhTeGhDo9vUnique_0 != null;

        public static bool IsSolo => !PhotonNetwork.InRoom || PhotonNetwork.OfflineMode; // a room on a server isn't, also when nobody else is in it yet

        public static bool InRoom => PhotonNetwork.InRoom;

        /// <summary>A page of the game's menu that is on the screen, and not on its way in or out.</summary>
        public static bool IsShown(UIView page) => page != null && page.isActiveAndEnabled && page.field_Private_EnumPublicSealedvaViHiIs5vIsUnique_0 == EnumPublicSealedvaViHiIs5vIsUnique.Visible;

        public static bool LobbyShown => IsShown(MainManager.field_Public_Static_MainManager_0?.field_Public_ServerManager_0?.view);

        /// <summary>Some scene is being loaded in the background.</summary>
        public static bool SceneIsLoading
        {
            get
            {
                for (int n = 0; n < SceneManager.sceneCount; n++) if (!SceneManager.GetSceneAt(n).isLoaded) return true;
                return false;
            }
        }

        /// <summary>Closes the room of the lobby. The menu loads itself again when it hears of that.</summary>
        /// <param name="quietly">The menu doesn't hear of it, because another level is about to take its place.</param>
        public static void LeaveRoom(bool quietly = false)
        {
            if (!PhotonNetwork.InRoom) return;
            if (quietly)
                foreach (MonoBehaviourPunCallbacks listener in Resources.FindObjectsOfTypeAll<MonoBehaviourPunCallbacks>())
                    if (listener != null && listener.gameObject.scene.name == World.EditorWorld.Menu) PhotonNetwork.RemoveCallbackTarget(listener);
            PhotonNetwork.Disconnect(); // as the game does itself, also for a room that is only on this PC
        }

        /// <summary>
        /// Every script that listens to the network is put on a waiting list when it wakes up and when it goes, and that list is only
        /// worked off when there is news from the network. In the editor there is none: without this, the scripts of all maps that
        /// were ever loaded stay in memory, with everything they know. Tools/HOW-MEMORY.md
        /// </summary>
        /// <returns>How many were waiting, and how many listen after it; -1 when it can't be done.</returns>
        public static (int waiting, int listening) ForgetListeners()
        {
            try
            {
                var client = PhotonNetwork.NetworkingClient;
                if (client == null) return (0, 0);
                int waiting = client.callbackTargetChanges.Count;
                if (waiting > 0) client.UpdateCallbackTargets();
                return (waiting, client.callbackTargets.Count);
            }
            catch (System.Exception ex) { Core.Fail("CHECK BAD the network's listeners of old maps stay in memory: " + ex.Message); return (-1, -1); }
        }

        /// <summary>Votes for a small map, so only Ready and Start are left. Which one doesn't matter: they all load the custom map.</summary>
        /// <returns>False while the lobby isn't ready.</returns>
        public static bool PickContract()
        {
            LevelSelectionManager board = MainManager.field_Public_Static_MainManager_0?.field_Public_LevelSelectionManager_0;
            var contracts = board?.field_Public_Il2CppReferenceArray_1_Contract_0;
            if (!PhotonNetwork.InRoom || contracts == null) return false;
            if (board.field_Public_List_1_Contract_0?.Count > 0) return true; // the player was first
            Contract pick = null;
            foreach (Contract contract in contracts)
            {
                if (contract == null || !contract.field_Public_Boolean_0 || contract.field_Public_Map_0 == null) continue; // locked
                pick ??= contract;
                if (MapSwitch.SceneOf(contract.field_Public_Map_0)?.Contains("Tanglewood") == true) { pick = contract; break; }
            }
            if (pick == null) return false;
            pick.Vote();
            board.VotesChanged(true);
            Core.Log("Picked a contract for the custom map");
            return true;
        }

        private static CanvasGroup _canRecord; // kept here so it isn't cleaned up while only the game's struct uses it

        /// <summary>
        /// Test_Level is older than the game's code. Its links that are wrong or empty, but right in Bleasdale, are set here.
        /// </summary>
        public static void RepairTruck(Scene scene, Transform systems, Transform truck, Build.Cloner cloner)
        {
            RepairCctv(truck);
            RepairFloors(systems);
            Try("the objectives board", () => RepairObjectives(truck));
            Try("the truck's map buttons", () => RepairMapButtons(truck));
            Try("missing network IDs", () => GiveMissingIds(scene, cloner));
            Try("the equipment hooks", () => RepairEquipment(truck, cloner));
            MapController map = systems.GetComponentInChildren<MapController>(true);
            Transform screen = map?.motionSensorData?.transform.Find("Coloured Panel.1/Mask/MapScreen.1");
            Transform plan = map?.transform.Find("FirstFloor");
            if (screen != null && plan != null)
            {
                map.mapUITransform = screen.GetComponent<RectTransform>();
                UnityEngine.UI.Image wrong = screen.GetComponent<UnityEngine.UI.Image>(); // Bleasdale's plan, with a material that can't be used here
                if (wrong != null) wrong.enabled = false;
                // It only knew a basement and, as first floor, the second floor's plan.
                map.allFloors = GameArray.Of<MapController.Floor>(new[]
                {
                    Plan(0, map.transform.Find("BasementFloor")), Plan(1, plan), Plan(2, map.transform.Find("SecondFloor"))
                });
            }
            else Core.Fail("The truck's map screen wasn't found");

            foreach (VirtualMouse mouse in truck.GetComponentsInChildren<VirtualMouse>(true))
            {
                if (mouse.m_CursorParent != null) continue;
                var parent = new GameObject("Parent") { layer = mouse.gameObject.layer };
                parent.AddComponent<RectTransform>().SetParent(mouse.transform, false);
                parent.SetActive(false);
                mouse.m_CursorParent = parent;
                mouse.m_CursorCentreGraphic = mouse.GetComponent<UnityEngine.UI.Image>();
            }
        }

        /// <summary>
        /// Some things that have a network ID in every real map have none here: the dowsing rods that lie ready to be handed
        /// out, so they could never be hung up or held, and what the ghost can be recorded with in a hunt or event.
        /// The rods left their pool when the level woke up, so the whole level is searched.
        /// </summary>
        private static void GiveMissingIds(Scene scene, Build.Cloner cloner)
        {
            foreach (string name in new[] { "Dowsing_Rods", "RecordableLoops" })
            {
                int found = 0, given = 0;
                var views = new List<(string place, PhotonView view)>();
                foreach (PhotonView view in Resources.FindObjectsOfTypeAll<PhotonView>())
                {
                    if (view.gameObject.scene.handle != scene.handle) continue;
                    bool wanted = false;
                    string place = "";
                    for (Transform t = view.transform; t != null; t = t.parent)
                    {
                        string own = t.name;
                        wanted |= own.StartsWith(name);
                        place = $"{own}#{t.GetSiblingIndex():0000}/{place}";
                    }
                    if (wanted) views.Add((place, view));
                }
                // The engine gives them in another order on each PC, and all players must give each the same ID.
                views.Sort((a, b) => string.CompareOrdinal(a.place, b.place));
                foreach (var (_, view) in views)
                {
                    found++;
                    if (view.ViewID != 0) continue;
                    cloner.GiveId(view);
                    given++;
                }
                Core.Log($"CHECK {(found > 0 ? "OK " : "BAD")} network IDs for {name}: {found} parts found, {given} given");
            }
        }

        private static void Try(string what, System.Action repair)
        {
            try { repair(); }
            catch (System.Exception ex) { Core.Fail($"CHECK BAD {what} couldn't be repaired: {ex}"); }
        }

        /// <summary>
        /// The board shows whether the ghost is a man or a woman, but Test_Level has no picture for it. The game then breaks
        /// off in the middle of making the ghost: it gets no evidence and no room, and every fingerprint and throw fails.
        /// </summary>
        private static void RepairObjectives(Transform truck)
        {
            ObjectiveManager board = truck.GetComponentInChildren<ObjectiveManager>(true);
            if (board.genderImage == null)
            {
                var icon = new GameObject("Gender Icon") { layer = board.titleText.gameObject.layer };
                icon.AddComponent<RectTransform>().SetParent(board.titleText.transform.parent, false);
                board.genderImage = icon.AddComponent<UnityEngine.UI.Image>();
                board.genderImage.enabled = false; // there is no picture to show
            }
            Core.Log(board.genderImage != null ? "CHECK OK  objectives board repaired" : "CHECK BAD objectives board still has no picture");
        }

        /// <summary>The two buttons under the map have no arrow that lights up; without it they fail before they can work.</summary>
        private static void RepairMapButtons(Transform truck)
        {
            Material material = null;
            foreach (SpriteRenderer other in Resources.FindObjectsOfTypeAll<SpriteRenderer>())
                if (other.sharedMaterial != null && other.sharedMaterial.HasProperty("_Color")) { material = other.sharedMaterial; break; }
            foreach (TruckMapSwitch button in truck.GetComponentsInChildren<TruckMapSwitch>(true))
            {
                if (button.spriteRenderer != null) continue;
                var arrow = new GameObject("Arrow") { layer = button.gameObject.layer };
                arrow.transform.SetParent(button.transform, false);
                SpriteRenderer renderer = arrow.AddComponent<SpriteRenderer>();
                if (material != null) renderer.sharedMaterial = material;
                if (renderer.sharedMaterial == null) { Core.Fail("CHECK BAD the truck's map buttons: no material for the arrow"); return; }
                button.spriteRenderer = renderer;
                button.fadedColor = new Color(0.345f, 0.49f, 0.51f); // Bleasdale's
                button.Awake(); // the first time it failed on the missing arrow
            }
            Core.Log("CHECK OK  truck map buttons repaired");
        }

        /// <summary>
        /// The truck has no hooks for dowsing rods and one empty place among the thermometers. The game stops handing out
        /// equipment at the first thing it can't hang up.
        /// </summary>
        private static void RepairEquipment(Transform truck, Build.Cloner cloner)
        {
            const string rods = "Dowsing Rods";
            ItemSpawner spawner = truck.GetComponentInChildren<ItemSpawner>(true);
            var list = new List<ItemSpawner.TruckSockets>();
            PCSocket[] examples = null;
            bool haveRods = false;
            foreach (ItemSpawner.TruckSockets kind in spawner.field_Public_Il2CppReferenceArray_1_TruckSockets_0)
            {
                var good = new List<PCSocket>();
                foreach (PCSocket socket in kind.sockets) if (socket != null) good.Add(socket);
                if (good.Count != kind.sockets.Length) kind.sockets = GameArray.Of<PCSocket>(good.ToArray());
                if (kind.socketName == "Thermometer") examples = good.ToArray();
                haveRods |= kind.socketName == rods;
                list.Add(kind);
            }
            if (!haveRods)
            {
                StoreItem item = null;
                foreach (StoreItem one in Resources.FindObjectsOfTypeAll<StoreItem>())
                    if (one.itemName != null && one.itemName.Contains("Dowsing", System.StringComparison.OrdinalIgnoreCase) || one.name.Contains("Dowsing", System.StringComparison.OrdinalIgnoreCase))
                        if (item == null || (int)one.tier < (int)item.tier) item = one;
                if (item == null || examples == null || examples.Length < 2) throw new System.InvalidOperationException("no dowsing rods or no hooks to copy");
                var hooks = new List<PCSocket>();
                for (int i = 0; i < 2; i++)
                {
                    // A free piece of wall above the sound recorders.
                    Transform hook = examples[i].transform;
                    var to = new Vector3(-1.8f + 0.4f * i, 2.76f, hook.position.z);
                    GameObject copy = cloner.Copy(hook.gameObject, hook.position, to, 0f, hook.parent);
                    copy.name = i == 0 ? "Dowsing Rod Slot" : "Dowsing Rod Slot 2";
                    hooks.Add(copy.GetComponent<PCSocket>());
                }
                list.Add(new ItemSpawner.TruckSockets { socketName = rods, sockets = GameArray.Of<PCSocket>(hooks.ToArray()), storeItem = item });
                Core.Log($"Hooks for \"{item.name}\" added to the truck");
            }
            spawner.field_Public_Il2CppReferenceArray_1_TruckSockets_0 = GameArray.Of<ItemSpawner.TruckSockets>(list.ToArray());
            Core.Log($"CHECK OK  equipment hooks repaired: {list.Count} kinds");
        }

        private static MapController.Floor Plan(int number, Transform plan) => new()
        {
            floorType = (LevelRoom.EnumNPublicSealedvabafisethfosifieiseUnique)number,
            floor = plan
        };

        /// <summary>
        /// The "can record" sign must be a CanvasGroup, but Test_Level still links a GameObject. The game uses it as if it were
        /// one and crashes completely (no error in the log) as soon as the match starts. Don't read that link here either.
        /// </summary>
        private static void RepairCctv(Transform truck)
        {
            CCTVUI screen = truck.GetComponentInChildren<CCTVUI>(true);
            Transform sign = null;
            if (screen != null)
                foreach (Transform t in screen.GetComponentsInChildren<Transform>(true))
                    if (t.name == "Can Record Indicator") { sign = t; break; }
            if (sign == null) throw new System.InvalidOperationException("The CCTV screen's \"Can Record Indicator\" wasn't found; the game would crash");

            _canRecord = sign.GetComponent<CanvasGroup>();
            if (_canRecord == null) _canRecord = sign.gameObject.AddComponent<CanvasGroup>();
            _canRecord.alpha = 0f;
            sign.gameObject.SetActive(true); // from now on it's shown and hidden with alpha

            CCTV.VisualRecordingIndicators old = screen.visualRecordingIndicators;
            screen.visualRecordingIndicators = new CCTV.VisualRecordingIndicators(
                old.recordingIndicator, _canRecord, old.recordedIndicator, old.recordingFill, old.evidenceTextBackground, old.evidenceText);
            bool right = screen.visualRecordingIndicators.canRecordIndicator?.Pointer == _canRecord.Pointer
                && screen.visualRecordingIndicators.evidenceText?.Pointer == old.evidenceText?.Pointer;
            Core.Log(right ? "CHECK OK  CCTV screen repaired" : "CHECK BAD CCTV screen still has the wrong link");
        }

        /// <summary>
        /// Test_Level says that it is an outside map. Then every place counts as the basement, and as the rooms are on the
        /// first floor, the ghost refuses each spot it wants to walk to; hearing, sensors and cursed items use it too.
        /// It also calls everything below 2.4 m the basement. The number is where a floor ends; these are about Bleasdale's.
        /// </summary>
        private static void RepairFloors(Transform systems)
        {
            SoundController sound = systems.GetComponentInChildren<SoundController>(true);
            sound.isOutsideMap = false;
            var floors = sound.field_Public_Il2CppReferenceArray_1_FloorMixer_0;
            foreach (var (number, end) in new[] { (0, -1f), (1, 3.2f) })
            {
                var floor = floors[number];
                floor.floorStartYPos = end;
                floors[number] = floor;
            }
        }

        /// <summary>
        /// Where the floors of this map end. As in the game's houses just under the next one, so that a sound or the ghost's
        /// feet on the floor count there: Edgefield has -0.1 and 2.6. A house with only a ground floor keeps the numbers above.
        /// </summary>
        public static void SetFloorHeights(Transform systems, MapData map)
        {
            int high = map.Rooms.Max(r => r.Floor);
            var floors = systems.GetComponentInChildren<SoundController>(true).field_Public_Il2CppReferenceArray_1_FloorMixer_0;
            for (int f = Floors.Lowest; f <= Floors.Highest; f++)
            {
                bool next = f == -1 ? map.Rooms.Exists(r => r.Floor < 0) : f < high;
                if (f <= 0 && !next) continue;
                var floor = floors[f + 1];
                floor.floorStartYPos = next ? Layout.BaseOf(f + 1) - 0.15f : 100f + f;
                floors[f + 1] = floor;
            }
        }

        /// <summary>The floor the game thinks a place is on: 0 basement, 1 first floor.</summary>
        public static int FloorAt(Vector3 place) => (int)SoundController.field_Public_Static_SoundController_0.GetFloorTypeFromPosition(place);

        public static void WireLevel(LevelController level, LevelRoom[] rooms, Door[] doors, Door[] exitDoors)
        {
            level.field_Public_Il2CppReferenceArray_1_LevelRoom_0 = GameArray.Of<LevelRoom>(rooms); // all rooms
            level.field_Public_Il2CppReferenceArray_1_LevelRoom_1 = GameArray.Of<LevelRoom>(rooms); // rooms inside
            level.field_Public_Il2CppReferenceArray_1_Door_0 = GameArray.Of<Door>(doors);
            level.field_Public_Il2CppReferenceArray_1_Door_1 = GameArray.Of<Door>(exitDoors);       // locked in a hunt
            level.field_Public_Boolean_0 = false; // true only in Test_Level
        }

        /// <summary>False while the main menu is still connecting: a lobby can't be opened then.</summary>
        public static bool MenuIsQuiet
        {
            get
            {
                string state = PhotonNetwork.NetworkClientState.ToString();
                return !state.Contains("ing") && state is not ("Authenticated" or "ConnectedToNameServer" or "ConnectWithFallbackProtocol");
            }
        }

        /// <summary>
        /// The game picks one of the level's spots by chance, tells all players its number, and puts the breaker's holder there,
        /// not the breaker itself. The holder also has the sparks and the icon for the truck's map.
        /// </summary>
        public static void PlaceBreaker(LevelController level, FuseBox breaker, List<(Vector3 at, float turn)> places, Transform parent, IEnumerable<LightSwitch> switches)
        {
            Transform holder = HolderOf(breaker);
            Quaternion usual = holder.rotation;
            // In an order that is the same on every PC.
            Transform[] spots = places.Select(p =>
            {
                Transform spot = new GameObject("Fuse box spot").transform;
                spot.SetParent(parent, false);
                spot.SetPositionAndRotation(p.at, Quaternion.Euler(0f, p.turn, 0f) * usual);
                return spot;
            }).ToArray();
            holder.SetPositionAndRotation(spots[0].position, spots[0].rotation);
            level.field_Public_Il2CppReferenceArray_1_Transform_0 = GameArray.Of<Transform>(spots);
            // As in Bleasdale: lamps with a switch belong in the list of switches, only loose lamps in "lights".
            breaker.lights = new Il2CppReferenceArray<Light>(0);
            var list = new Il2CppSystem.Collections.Generic.List<LightSwitch>();
            foreach (LightSwitch one in switches) list.Add(one);
            breaker.field_Public_List_1_LightSwitch_0 = list;
            BreakerPlaces = places.ConvertAll(p => p.at);
        }

        /// <summary>The whole breaker, with its icon and sparks.</summary>
        public static Transform HolderOf(FuseBox breaker) => breaker.field_Public_Transform_0 != null ? breaker.field_Public_Transform_0 : breaker.transform.parent;

        public static List<Vector3> BreakerPlaces { get; private set; } = new();

        /// <summary>The breaker is clicked, switched and broken where its other look is.</summary>
        /// <param name="handle">Null: nothing of it moves.</param>
        /// <param name="size">As it is turned in the world.</param>
        /// <param name="front">From the middle to where the sparks come out.</param>
        public static void DressBreaker(FuseBox breaker, Transform handle, float on, float off, Vector3 middle, Vector3 size, Vector3 front)
        {
            BoxCollider hard = breaker.GetComponent<BoxCollider>();
            hard.center = breaker.transform.InverseTransformPoint(middle);
            Vector3 own = breaker.transform.InverseTransformVector(size);
            hard.size = new Vector3(Mathf.Abs(own.x), Mathf.Abs(own.y), Mathf.Abs(own.z));
            if (breaker.brokenFuseBoxObject != null) breaker.brokenFuseBoxObject.transform.position = middle + front;
            if (handle == null) return;
            breaker.handleObject = handle;
            (breaker.hanldeOnAngle, breaker.handleOffAngle) = (new Vector3(on, 0f, 0f), new Vector3(off, 0f, 0f));
            handle.localRotation = Quaternion.Euler(breaker.field_Public_Boolean_0 ? on : off, 0f, 0f);
        }

        public static void WireRoom(LevelRoom room, string name, IReadOnlyList<Collider> areas, List<LightSwitch> lightSwitches, Door[] doors, int floor)
        {
            var switches = new Il2CppSystem.Collections.Generic.List<LightSwitch>();
            foreach (LightSwitch one in lightSwitches) switches.Add(one);
            room.field_Public_List_1_LightSwitch_0 = switches;
            room.field_Public_Il2CppReferenceArray_1_Door_0 = GameArray.Of<Door>(doors);
            room.roomColliders = Colliders(areas);
            room.field_Public_List_1_Collider_0 = Colliders(areas);
            room.roomCollidersToIgnoreForWander = new();
            room.staticRenderers = new();
            room.visibleRooms = new();
            room.reflectionProbes = new();
            // The numbers are in the game's scene data: kind 0 = inside, floor 0 = basement, 1 = first floor, 2 = second.
            room.field_Public_EnumNPublicSealedvainouex5vexUnique_0 = 0;
            room.field_Public_EnumNPublicSealedvabafisethfosifieiseUnique_0 = (LevelRoom.EnumNPublicSealedvabafisethfosifieiseUnique)(floor + 1);
            room.field_Public_String_0 = name;
            room.field_Public_Single_0 = 15f; // like Bleasdale's rooms
        }

        /// <summary>Turns the switch of a floor lamp into one on the wall, before it wakes up.</summary>
        /// <returns>How many sounds it has.</returns>
        public static int SetUpSwitch(LightSwitch lightSwitch, PhotonObjectInteract interact, Transform lever, Transform sound, Fingerprint fingerprint, AudioClip[] clicks)
        {
            if (clicks.Length > 0) lightSwitch.clips = GameArray.Of<AudioClip>(clicks);
            lightSwitch.field_Public_List_1_LightSource_0 = new Il2CppSystem.Collections.Generic.List<LightSource>();
            lightSwitch.field_Public_List_1_ReflectionProbe_0 = new Il2CppSystem.Collections.Generic.List<ReflectionProbe>();
            lightSwitch.field_Public_List_1_Single_0 = new Il2CppSystem.Collections.Generic.List<float>();
            lightSwitch.field_Public_Boolean_0 = false; // whether it is on at the start
            lightSwitch.field_Public_Transform_0 = lever;
            lightSwitch.offLeverRot = Vector3.zero;
            lightSwitch.onLeverRot = new Vector3(0f, 0f, 180f);
            lightSwitch.meshRend = null; // the lampshade that lit up
            lightSwitch.field_Public_Fingerprint_0 = fingerprint;
            interact.field_Public_Il2CppReferenceArray_1_Collider_0 = new Il2CppReferenceArray<Collider>(0); // the lampshade again
            interact.field_Public_Transform_0 = sound; // as in the houses
            return lightSwitch.clips?.Length ?? 0;
        }

        /// <summary>The part of a switch that moves, and its angles in its own parent.</summary>
        public static void SetLever(LightSwitch lightSwitch, Transform lever, Vector3 off, Vector3 on) =>
            (lightSwitch.field_Public_Transform_0, lightSwitch.offLeverRot, lightSwitch.onLeverRot) = (lever, off, on);

        public static void WireEvidence(EvidenceController evidence, LevelRoom[] rooms) =>
            evidence.field_Public_Il2CppReferenceArray_1_LevelRoom_0 = GameArray.Of<LevelRoom>(rooms);

        /// <summary>"roomColliders" and the second list are both used to see whether a place belongs to the room.</summary>
        public static void AddArea(LevelRoom room, Collider area)
        {
            room.roomColliders.Add(area);
            room.field_Public_List_1_Collider_0.Add(area);
        }

        public static UnityEngine.Audio.AudioMixerSnapshot SoundInside(SoundController sound) => sound.field_Public_Il2CppReferenceArray_1_FloorMixer_0[1].audioMixerSnapshot;
        public static UnityEngine.Audio.AudioMixerSnapshot SoundOf(SoundController sound, int floor) => sound.field_Public_Il2CppReferenceArray_1_FloorMixer_0[floor + 1].audioMixerSnapshot;
        public static UnityEngine.Audio.AudioMixerGroup GroupInside(SoundController sound) => sound.field_Public_Il2CppReferenceArray_1_FloorMixer_0[1].audioMixerGroup;

        public static void SetSwap(ChangeMixer swap, UnityEngine.Audio.AudioMixerSnapshot snapshot, int floor = 0)
        {
            swap.snapshot = snapshot;
            swap.floorType = (LevelRoom.EnumNPublicSealedvabafisethfosifieiseUnique)(floor + 1);
            swap.transitionTime = 0.4f;
        }

        /// <summary>What knocks on the front door in a ghost event.</summary>
        public static AudioSource Knock(SoundController sound) => sound.field_Public_AudioSource_0;
        public static void SetKnock(SoundController sound, AudioSource source) => sound.field_Public_AudioSource_0 = source;

        /// <summary>The front door was opened with the key (that starts the match), and the setup time is still running.</summary>
        public static (bool opened, bool setup) FrontDoor
        {
            get
            {
                SetupPhaseController setup = SetupPhaseController.field_Public_Static_SetupPhaseController_0;
                return setup == null ? (false, false) : (setup.field_Public_Boolean_1, setup.field_Public_Boolean_0);
            }
        }

        /// <summary>The room the game thinks the player is in; null when there is none.</summary>
        public static LevelRoom RoomOfPlayer(Player player) => player.field_Public_LevelRoom_0;

        /// <summary>The item itself. Not all of them stay in their place in the tree when the level wakes up.</summary>
        public static Transform CursedItem(CursedItemsController items, string kind)
        {
            Component item = kind switch
            {
                "circle" => items.field_Public_SummoningCircle_0, "ouija" => items.field_Public_OuijaBoard_0, "music" => items.musicBox, "tarot" => items.field_Public_TarotCards_0,
                "mirror" => items.hauntedMirror, "voodoo" => items.voodooDoll, "paw" => items.field_Public_MonkeyPaw_0, _ => null
            };
            return item == null ? null : item.transform;
        }

        public static IEnumerable<Transform> CursedSpots(CursedItemsController items)
        {
            foreach (var spots in new[]
            {
                items.field_Public_Il2CppReferenceArray_1_Transform_0, items.field_Public_Il2CppReferenceArray_1_Transform_1,
                items.field_Public_Il2CppReferenceArray_1_Transform_2, items.field_Public_Il2CppReferenceArray_1_Transform_3,
                items.field_Public_Il2CppReferenceArray_1_Transform_4, items.field_Public_Il2CppReferenceArray_1_Transform_5,
                items.field_Public_Il2CppReferenceArray_1_Transform_6
            })
                if (spots != null)
                    foreach (Transform spot in spots)
                        if (spot != null) yield return spot;
        }

        private static Il2CppSystem.Collections.Generic.List<Collider> Colliders(IReadOnlyList<Collider> all)
        {
            var list = new Il2CppSystem.Collections.Generic.List<Collider>();
            foreach (Collider one in all) list.Add(one);
            return list;
        }
    }
}
