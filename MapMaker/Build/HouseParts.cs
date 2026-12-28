using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using MapMaker.Data;
using MapMaker.Editor;
using UnityEngine;

namespace MapMaker.Build
{
    /// <summary>
    /// Makes the parts of a house one by one, from own blocks and copies of Test_Level's things. Used for a match and for
    /// the editor, so that both look the same; what only a match needs is done by <see cref="MapBuilder"/>.
    /// </summary>
    internal sealed class HouseParts
    {
        private const int WallLayer = 13, FloorLayer = 12, CeilingLayer = 26;
        private const float Fall = 0.01f; // things that can fall start a little above what they stand on

        private readonly Transform _inside, _truckArea, _lighting, _breaker;
        private readonly LooseThings _loose;
        private readonly Dictionary<(string, BlockKind), Look> _looks = new();
        private readonly Level _level;
        private readonly Dictionary<string, GameObject> _own = new();
        private Originals _originals;
        private GameObject _switch;
        private readonly Dictionary<string, GameObject> _switches = new(); // with the look of another map
        private readonly Dictionary<string, GameObject> _windows = new();

        public Cloner Cloner { get; }
        public MadeLoose MadeLoose { get; }

        /// <param name="breaker">For the editor, which shows a copy; a match moves the breaker itself.</param>
        public HouseParts(Level level, LooseThings loose, Cloner cloner, Transform breaker = null)
        {
            (_level, _inside, _truckArea, _loose, Cloner, _breaker) = (level, level.Inside, level.TruckArea, loose, cloner, breaker);
            _lighting = Level.Need(_inside, "ROOM_Props_Building/Lighting");
            MadeLoose = new MadeLoose(cloner, loose);
        }

        /// <summary>The ground under everything, with room for a basement: over that it is only as thin as a floor, and where stairs come up it is open.</summary>
        public List<GameObject> Ground(Transform outside, MapData map)
        {
            Look look = LookOf(_truckArea, "Floor_Outside", "_Structure", FloorLayer);
            List<Area> dug = map == null ? new List<Area>() : Floors.Dug(map);
            var made = new List<GameObject>();
            void Add(Area a, float low) => made.Add(Boxes.Add(outside, "Ground", new Vector3(a.X0, low, a.Z0), new Vector3(a.X1, -0.02f, a.Z1), look));
            foreach (Area a in Floors.Minus(Layout.Ground, dug)) Add(a, -0.5f);
            if (dug.Count == 0) return made;
            var house = map.Rooms.FindAll(r => r.Floor == 0).ConvertAll(Floors.AreaOf);
            var done = new List<Area>(house); // rooms have a floor of their own
            foreach (Area d in dug)
            {
                foreach (Area a in Floors.Minus(d, done)) Add(a, -0.1f);
                done.Add(d);
            }
            return made;
        }

        // ── Stairs ──────────────────────────────────────────────────────────────

        private const string Staircase = "ROOM_GreenHouse_Ground/Structure/Staircase_1-5m";
        private GameObject _staircase;
        private bool _noStaircase;

        /// <summary>
        /// Stairs, where they stand in the world. The straight ones are those of Test_Level's green house, as high as our
        /// floors; the others are made here, as no staircase of the game that turns has our height.
        /// </summary>
        public GameObject Stairs(Transform parent, ItemData item, StairLook look)
        {
            var model = new StairModel(item, look.Rails);
            var root = new GameObject("Stairs");
            root.transform.SetParent(parent, false);
            root.transform.position = new Vector3(item.X, Layout.BaseOf(item.Floor), item.Z);
            Look wood = LookOf(BlockKind.Floor, "wood", item.Tint), wall = LookOf(BlockKind.Wall, look.Wall, look.WallTint, look.WallSize);
            GameObject real = item.Asset == Data.Stairs.Straight ? RealStairs(item) : null;
            if (real != null) real.transform.SetParent(root.transform, true);
            else Outside.Draw("Stairs steps", root.transform, model.Steps, wood);
            // The game's own steps are a little narrower than ours: what is under them may not stick out.
            GameObject under = Outside.Draw("Stairs sides", root.transform, model.Sides, wall);
            if (real != null) (under.transform.localScale, under.transform.localPosition) = (new Vector3(0.94f, 0.96f, 0.94f), new Vector3(0f, -0.06f, 0f));
            if (model.RailWalls.Count > 0) Outside.Draw("Stairs railings", root.transform, model.Railings, wood);
            // The tag gives the footsteps of stairs.
            foreach (Ramp r in model.Ramps) Sloped(root.transform, "Stairs ramp", r, FloorLayer).tag = "Stairs";
            foreach (Ramp r in model.RailWalls) Sloped(root.transform, "Stairs railing", r, 0);
            foreach (SolidBox b in model.Under)
            {
                var box = new GameObject("Stairs inside") { layer = WallLayer };
                box.transform.SetParent(root.transform, false);
                box.transform.localPosition = new Vector3(b.X0 + b.X1, b.Y0 + b.Y1, b.Z0 + b.Z1) / 2f;
                box.AddComponent<BoxCollider>().size = new Vector3(b.X1 - b.X0, b.Y1 - b.Y0, b.Z1 - b.Z0);
            }
            return root;
        }

        /// <returns>Null when this version of the game doesn't have it.</returns>
        private GameObject RealStairs(ItemData item)
        {
            if (_noStaircase) return null;
            try
            {
                if (_staircase == null)
                {
                    Transform original = Level.Need(_inside, Staircase);
                    _staircase = Cloner.Spare(original.gameObject);
                    _staircase.transform.SetPositionAndRotation(original.position, original.rotation);
                    foreach (Collider hard in _staircase.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(hard);
                }
                // It rises to the east there, 3.73 m from its first step to its end at x 14.83; ours to the north, ending 2 m from its middle.
                return Cloner.Copy(_staircase, new Vector3(12.83f, 0f, 1.635f), new Vector3(item.X, Layout.BaseOf(item.Floor), item.Z), Data.Stairs.Quarters(item.Angle) * 90f - 90f, null, 1f, item.Mirror, item.Tint);
            }
            catch (Exception ex)
            {
                _noStaircase = true;
                Core.Fail("The game's staircase isn't there, so stairs are made of boxes: " + ex.Message);
                return null;
            }
        }

        private static GameObject Sloped(Transform parent, string name, Ramp r, int layer)
        {
            var from = new Vector3(r.From.X, r.From.Y, r.From.Z);
            var to = new Vector3(r.To.X, r.To.Y, r.To.Z);
            var box = new GameObject(name) { layer = layer };
            box.transform.SetParent(parent, false);
            Quaternion turn = Quaternion.LookRotation((to - from).normalized, Vector3.up);
            box.transform.localRotation = turn;
            box.transform.localPosition = (from + to) / 2f - turn * Vector3.up * (r.Thick / 2f);
            box.AddComponent<BoxCollider>().size = new Vector3(r.Wide, r.Thick, Vector3.Distance(from, to));
            return box;
        }

        /// <summary>The models that were made for one staircase alone.</summary>
        public static void DropModels(GameObject holder)
        {
            foreach (MeshFilter own in holder.GetComponentsInChildren<MeshFilter>(true))
                if (own.name.StartsWith("Stairs s") || own.name == "Stairs railings") UnityEngine.Object.Destroy(own.sharedMesh);
        }

        public GameObject Block(Transform parent, Block b)
        {
            return Boxes.Add(parent, b.Kind.ToString(), new Vector3(b.X0, b.Y0, b.Z0), new Vector3(b.X1, b.Y1, b.Z1), LookOf(b.Kind, b.Look, b.Tint, b.Size), Layout.BaseOf(b.Floor));
        }

        /// <param name="tint">A colour over it, or nothing.</param>
        /// <param name="size">How big its pattern is; 1 is as in the game.</param>
        public Look LookOf(BlockKind kind, string id, string tint, float size = 1f)
        {
            Look look = LookOf(kind, id);
            return tint == null && size == 1f ? look : new Look { Material = Tints.Of(Tints.Sized(look.Material, size), tint), Layer = look.Layer, Tag = look.Tag, PerMetre = look.PerMetre, Size = size };
        }

        /// <summary>A wall, floor or ceiling by its id in looks.tsv, ready for <see cref="Boxes.Add"/>. While it isn't here yet from its map, or can't come, the usual one.</summary>
        public Look LookOf(BlockKind kind, string id)
        {
            LookData data = Looks.Of(kind, id);
            if (_looks.TryGetValue((data.Id, kind), out Look look)) return look;
            Material material = data.Pack == "" ? MaterialOf(data.Material) : World.Packs.Get(data);
            if (material == null) return LookOf(kind, "");
            look = new Look
            {
                Material = material, PerMetre = data.PerMetre, Tag = data.Tag == "" ? "Untagged" : data.Tag,
                Layer = kind switch { BlockKind.Wall => WallLayer, BlockKind.Floor => FloorLayer, _ => CeilingLayer }
            };
            // Not one of another map: it would stay in memory, or be gone here, after Packs has thrown it away.
            if (data.Pack == "") _looks[(data.Id, kind)] = look;
            return look;
        }

        private const string DoubleDoor = "Willow Structure_DONT_TOUCH_PLS/ROOM_KitchenRework_STRUCTURE/Interior Double Door WIL";

        /// <summary>A door in its doorway. "low" and "high" are the rooms on both sides; null is outside.</summary>
        public GameObject Door(WallPart part, RoomData low, RoomData high)
        {
            var at = new Vector3(part.X, Layout.BaseOf(part.Floor), part.Z);
            float flip = part.Flip ? 180f : 0f;
            bool inside = low != null && high != null;
            if (Doors.IsGarage(part)) return Garage(part, at, inside, high != null);
            // It stands in its wall as the single one does. Only between two rooms: see Layout.Problem.
            if (Doors.IsDouble(part)) return Doorway(Level.Need(_inside, DoubleDoor), at, (part.AlongZ ? 0f : 90f) + flip, tint: part.Tint);
            // Mirrored along its wall: the hinge goes to the other post, and it opens to the same side. The wall of the
            // inside door runs north-south, and a mirror along that is one across it and half a turn.
            GameObject door = inside ? Doorway(Level.Need(_inside, "ROOM_Props_Building/Interior Door TGL"), at, (part.AlongZ ? 0f : 90f) + flip + (part.Mirror ? 180f : 0f), null, part.Mirror, part.Tint)
                // The front door as it is has the house on its north side.
                : Doorway(Level.Need(_truckArea, "Front Door TGL"), at, (part.AlongZ ? (high != null ? 90f : 270f) : (high != null ? 0f : 180f)) + flip, null, part.Mirror, part.Tint);
            if (Doors.Get(part.Style) is not { } leaf) return door;
            try
            {
                // Not here (yet): the usual door works just as well.
                if (World.Packs.Get(leaf) is { } piece) { DoorLeaf.Hang(Cloner, door, piece, leaf, inside ? Doors.Inside : Doors.Front, part.Tint); Leaves++; }
                else BareDoors.Add(leaf.Id);
            }
            catch (Exception ex) { BareDoors.Add($"{leaf.Id} ({ex.Message})"); }
            return door;
        }

        /// <summary>One for between two rooms and one for the outside, that is locked at the start and in a hunt.</summary>
        private readonly GameObject[] _garages = new GameObject[2];

        private GameObject Garage(WallPart part, Vector3 at, bool inside, bool houseIsHigh)
        {
            ref GameObject ready = ref _garages[inside ? 0 : 1];
            if (ready == null)
            {
                Transform original = inside ? Level.Need(_inside, "ROOM_Props_Building/Interior Door TGL") : Level.Need(_truckArea, "Front Door TGL");
                GameObject made = Cloner.Spare(original.gameObject);
                made.transform.rotation = Quaternion.Inverse(Cloner.Straight(original)) * original.rotation;
                GarageDoor.LayDown(made);
                ready = made;
            }
            // Turned as the usual doors are; see above. Left and right are the same, so it can't be mirrored.
            float turn = (inside ? part.AlongZ ? 0f : 90f : part.AlongZ ? (houseIsHigh ? 90f : 270f) : houseIsHigh ? 0f : 180f) + (part.Flip ? 180f : 0f);
            GameObject door = Doorway(ready.transform, at, turn, tint: part.Tint);
            Asset leaf = Doors.Get(part.Style);
            GameObject look = null;
            try
            {
                if (World.Packs.Get(leaf) is { } piece)
                {
                    foreach (Collider hard in piece.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(hard);
                    look = Cloner.Place(piece, leaf.Id, leaf.Upright is { } u ? new Quaternion(u.X, u.Y, u.Z, u.W) : Quaternion.identity, new Vector3(leaf.MidX, leaf.Bottom, leaf.MidZ), Vector3.zero, 0f, 1f, tint: part.Tint);
                    Leaves++;
                }
            }
            catch (Exception ex) { Core.Warn($"{leaf.Id}: {ex.Message}"); }
            if (look == null)
            {
                // Not here (yet): a plain one works just as well.
                BareDoors.Add(leaf.Id);
                look = Boxes.Add(Cloner.Parent, leaf.Id, new Vector3(-leaf.Width / 2f, 0f, -leaf.Depth / 2f), new Vector3(leaf.Width / 2f, leaf.Height, leaf.Depth / 2f), LookOf(BlockKind.Ceiling, "", part.Tint));
                UnityEngine.Object.DestroyImmediate(look.GetComponent<Collider>());
            }
            GarageDoor.Hang(door, look, leaf.Width, leaf.Height);
            return door;
        }

        /// <summary>Doors that got their other leaf, and those that couldn't.</summary>
        public int Leaves { get; private set; }
        public readonly List<string> BareDoors = new();

        /// <summary>The original has its hiding place on the north side.</summary>
        public static float ClosetTurn(WallPart part, RoomData high) => part.AlongZ ? (high == null ? 90f : 270f) : (high == null ? 0f : 180f);

        /// <param name="parent">Null: the house.</param>
        public GameObject Closet(WallPart part, RoomData high, Transform parent = null) =>
            Doorway(Level.Need(_inside, "ROOM_GreenHouse_Ground/Structure/GroundFloor_Walls/Hiding Spot Door TGL"), new Vector3(part.X, Layout.BaseOf(part.Floor), part.Z), ClosetTurn(part, high), parent, false, part.Tint);

        /// <summary>A whole window of the game: glass, raindrops, the ghost's knocking and fingerprints. Between two rooms "Flip" says which side is the outside.</summary>
        public GameObject Window(WallPart part, RoomData low, RoomData high)
        {
            GameObject window = BareWindow(part, low, high);
            if (Curtains.Get(part.Curtain) is not { } curtain) return window;
            try
            {
                // Not here (yet): then without.
                if (World.Packs.Get(curtain.Asset) is not { } piece) { NoCurtain.Add(part.Curtain); return window; }
                bool inHigh = low != null && high != null ? !part.Flip : high != null;
                CurtainLook.Hang(Cloner, window, part, curtain, piece, (part.AlongZ ? 90f : 0f) + (inHigh ? 0f : 180f));
                CurtainsHung++;
            }
            catch (Exception ex) { NoCurtain.Add($"{part.Curtain} ({ex.Message})"); }
            return window;
        }

        /// <summary>Curtains that hang, and those that couldn't.</summary>
        public int CurtainsHung { get; private set; }
        public readonly List<string> NoCurtain = new();

        private GameObject BareWindow(WallPart part, RoomData low, RoomData high)
        {
            WindowData style = Windows.Get(part.Style);
            WindowSize size = Windows.SizeOf(part);
            GameObject piece = style.Asset == null ? null : World.Packs.Get(style.Asset);
            // Not here (yet): a usual one of the same size works just as well.
            WindowData data = style.Asset == null ? style : Windows.Under(size);
            if (!_windows.TryGetValue(data.Path, out GameObject original) || original == null)
            {
                original = Cloner.Spare(Level.Need(_inside, data.Path).gameObject);
                original.transform.rotation = Quaternion.identity;
                original.transform.localScale = Vector3.one;
                _windows[data.Path] = original;
            }
            bool inHigh = low != null && high != null ? !part.Flip : high != null;
            float turn = (part.AlongZ ? 90f : 0f) + (inHigh ? 0f : 180f) + (data.BackToFront ? 180f : 0f);
            float wide = size.Width / data.Width, tall = size.Height / data.Height;
            GameObject window = Cloner.Copy(original, original.transform.position, new Vector3(part.X, size.Sill + data.Under * tall + Layout.BaseOf(part.Floor), part.Z), turn);
            // The moon has to come through the glass.
            foreach (Renderer glass in window.GetComponentsInChildren<Renderer>(true)) if (glass.name.Contains("glass", StringComparison.OrdinalIgnoreCase)) glass.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            float faces = (part.AlongZ ? 90f : 0f) + (inHigh ? 0f : 180f);
            // One of the working windows itself, on its side and so on: the same look, loose from what works.
            GameObject twin = style.Asset == null && (part.Roll != 0 || part.Back || part.Mirror) ? WindowLook.Twin(window, style, faces) : null;
            if (wide != 1f || tall != 1f) window.transform.localScale = Vector3.Scale(window.transform.localScale, new Vector3(wide, tall, 1f));
            if (low != null && high != null)
                foreach (WeatherObject rain in window.GetComponentsInChildren<WeatherObject>(true)) rain.gameObject.SetActive(false);
            if (style.Asset == null && twin == null && style.Bars == null) return window;
            try
            {
                if (style.Asset != null && piece == null) { BareWindows.Add(style.Id); return window; }
                Look bars = style.Bars == null ? null : LookOf(BlockKind.Ceiling, "");
                WindowLook.Hang(window, piece != null ? WindowLook.Of(Cloner, piece, style) : twin, style, part, size, new Vector3(part.X, size.Sill + size.Height / 2f + Layout.BaseOf(part.Floor), part.Z), faces, bars?.Material);
                WindowLooks++;
            }
            catch (Exception ex) { BareWindows.Add($"{style.Id} ({ex.Message})"); }
            return window;
        }

        /// <summary>Windows that got their other look, and those that couldn't.</summary>
        public int WindowLooks { get; private set; }
        public readonly List<string> BareWindows = new();

        /// <param name="works">In a match: it keeps its scripts if it is one of <see cref="Works"/>.</param>
        /// <returns>Null when this version of the game doesn't have it, or when it couldn't be fetched from its map.</returns>
        public GameObject Item(ItemData item, bool works = false)
        {
            GameObject copy = Bare(item, works);
            return works && copy != null && Handling.IsMadeLoose(item) ? MadeLoose.Hang(item, copy) : copy;
        }

        private GameObject Bare(ItemData item, bool works)
        {
            Asset asset = Catalog.Get(item.Asset);
            if (asset == null) return null;
            var to = new Vector3(item.X, item.Y + Layout.BaseOf(item.Floor), item.Z);
            var middle = new Vector3(asset.MidX, asset.Bottom, asset.MidZ);
            if (IsPiece(asset))
            {
                GameObject piece = asset.Pack != "" ? World.Packs.Get(asset) : OwnPiece(asset);
                if (piece == null) return null;
                Quaternion upright = asset.Upright is { } u ? new Quaternion(u.X, u.Y, u.Z, u.W) : piece.transform.rotation;
                bool still = !works && Works.Get(asset.Id) != null || Handling.IsMadeFixed(item);
                if (!still && piece.GetComponent<Prop>() != null) to.y += Fall;
                if (asset.Group == Catalog.OutsideGroup && item.Y == 0f) to.y += Surroundings.GroundTop; // with its roots in the ground
                GameObject copy = Cloner.Place(piece, asset.Id, upright, middle, to, item.Angle, item.Size, still, item.Mirror, item.Tint);
                if (Catalog.IsBackground(asset)) Outside.NoShadow(copy);
                return copy;
            }
            Transform original = _loose.Find(asset.Path);
            if (original == null) return null;
            bool stays = Handling.IsMadeFixed(item);
            if (asset.Views > 0 && asset.Hangs == 0f && !stays) to.y += Fall;
            return Cloner.Copy(original.gameObject, original.position + Cloner.Straight(original) * middle, to, item.Angle, null, item.Size, item.Mirror, item.Tint, stays);
        }

        /// <summary>From another map, or one of Test_Level's that is found by its place. The others are the first 82, whose path starts in the house, and which keep all their scripts.</summary>
        public bool IsPiece(Asset asset) => asset.Pack != "" || _level.Roots.ContainsKey(asset.Path.Split('/')[0]);

        /// <summary>A prepared copy of something in Test_Level itself.</summary>
        private GameObject OwnPiece(Asset asset)
        {
            if (_own.TryGetValue(asset.Id, out GameObject piece) && piece != null) return piece;
            _originals ??= new Originals(_level.Scene.GetRootGameObjects().Where(r => !r.name.StartsWith("MapMaker")), Catalog.All.Where(a => a.Pack == "" && IsPiece(a)));
            Transform original = _originals.Find(asset, out _);
            if (original == null) return null;
            piece = Cloner.Spare(original.gameObject);
            Pieces.Prepare(piece, asset);
            return _own[asset.Id] = piece;
        }

        public GameObject Switch(MapData map, RoomData room)
        {
            WallSpot spot = Layout.Switch(map, room);
            return Switch(new Vector3(spot.X, Layout.UsualSwitch + Layout.BaseOf(room.Floor), spot.Z), (spot.Facing - 1) * 90f);
        }

        /// <param name="style">One of <see cref="SwitchStyles"/>, or nothing for the usual one.</param>
        public GameObject Switch(Vector3 at, float turn, string style = null)
        {
            if (_switch == null) _switch = WallSwitch.Make(Cloner, Level.Need(_lighting, "LightSwitch"), Level.Need(_inside, "ROOM_GreenHouse_Ground/Lighting/Floor Lamp TGL"));
            GameObject original = SwitchStyles.Get(style) is { } other ? Dressed(other) : _switch;
            return Cloner.Copy(original, original.transform.position, at, turn);
        }

        private GameObject Dressed(SwitchStyle style)
        {
            if (_switches.TryGetValue(style.Id, out GameObject ready)) { SwitchLooks++; return ready; }
            try
            {
                // Not here (yet): the usual switch works just as well.
                if (World.Packs.Get(style.Asset) is not { } piece) { BareSwitches.Add(style.Id); return _switch; }
                ready = WallSwitch.Dress(Cloner, _switch, piece, style);
                SwitchLooks++;
                return _switches[style.Id] = ready;
            }
            catch (Exception ex) { BareSwitches.Add($"{style.Id} ({ex.Message})"); return _switch; }
        }

        /// <summary>Light switches that got their other look, and those that couldn't.</summary>
        public int SwitchLooks { get; private set; }
        public readonly List<string> BareSwitches = new();

        /// <summary>The ceiling lamps of a room. What is seen of them may come from another map; the light and the scripts are always Test_Level's.</summary>
        public List<(GameObject lamp, GameObject look)> Lamps(MapData map, RoomData room) =>
            Layout.LampSpots(map, room).ConvertAll(l => Lamp(new Vector3(l.X, Layout.Height + Layout.BaseOf(room.Floor), l.Z), l.Width, l.Depth, RoomLight.Of(map, room.Glow), room.LampStyle, room.Floor));

        /// <param name="style">A ceiling lamp of the catalogue, or nothing for Test_Level's own.</param>
        public (GameObject lamp, GameObject look) Lamp(Vector3 at, float width, float depth, Glow glow, string style, int floor = 0)
        {
            GameObject lamp = Lamp(at, width, depth, glow), look = null;
            if (Catalog.Get(style) is not { } asset || !Wiring.IsCeilingLamp(style)) return (lamp, null);
            try { look = Item(new ItemData { Asset = style, X = at.x, Y = Mathf.Max(0f, at.y - Layout.BaseOf(floor) - asset.Height), Z = at.z, Floor = floor }); }
            catch (Exception ex) { Core.Fail($"The ceiling lamp \"{asset.Name}\" isn't shown: {ex.Message}"); }
            if (look == null) return (lamp, null);
            foreach (Collider hard in look.GetComponentsInChildren<Collider>(true)) hard.enabled = false; // nobody bumps into it with their head
            OnlyLight(lamp, look);
            return (lamp, look);
        }

        /// <summary>The light stays, and what is seen is another lamp. That one hangs in the light, so it throws no shadow.</summary>
        public static void OnlyLight(GameObject lamp, GameObject look)
        {
            foreach (MeshRenderer old in lamp.GetComponentsInChildren<MeshRenderer>(true)) old.enabled = false; // the sparks of a broken lamp stay
            foreach (Collider hard in lamp.GetComponentsInChildren<Collider>(true)) hard.enabled = false;
            foreach (Renderer part in look.GetComponentsInChildren<Renderer>(true)) part.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        /// <summary>Test_Level's lamp with the light of a real house: its own is stronger, and cold.</summary>
        /// <param name="width">Of the part of the room it is for.</param>
        public GameObject Lamp(Vector3 at, float width = 4.5f, float depth = 4.5f, Glow glow = default)
        {
            Transform original = Level.Need(_lighting, "Lamp_03");
            GameObject lamp = Cloner.Copy(original.gameObject, original.position, at, 0f);
            var (strength, range) = RoomLight.LampFor(width, depth);
            LampTint tint = glow.Tint ?? RoomLight.Tints[0];
            foreach (Light light in lamp.GetComponentsInChildren<Light>(true))
            {
                light.range = Game.LightFix.LikeTheHouses ? range : 8f;
                if (!Game.LightFix.LikeTheHouses) continue;
                light.intensity = strength * glow.Times;
                light.color = new Color(tint.R, tint.G, tint.B);
                light.shadowStrength = 1f; // less lets light through the walls
            }
            return lamp;
        }

        /// <summary>A lamp for the game to switch, break and let flicker, where the lamp that is seen comes from another map.</summary>
        public GameObject HiddenLamp(Vector3 at)
        {
            GameObject lamp = Lamp(at);
            foreach (Renderer look in lamp.GetComponentsInChildren<Renderer>(true)) look.enabled = false;
            foreach (Collider hard in lamp.GetComponentsInChildren<Collider>(true)) hard.enabled = false;
            foreach (Light light in lamp.GetComponentsInChildren<Light>(true)) (light.intensity, light.range, light.shadows) = (0.01f, 0.05f, LightShadows.None);
            return lamp;
        }

        /// <summary>How a cursed item looks, with the middle of its underside at 0,0,0. Only for the editor: in a match the game's own ones are used.</summary>
        public GameObject Cursed(string id)
        {
            Transform all = _level.Systems.Find("Cursed Possessions"), item = null, spot = null;
            if (all == null) return null;
            CursedKind kind = Data.Cursed.Get(id);
            var items = all.GetComponent<CursedItemsController>();
            item = Game.GameAccess.CursedItem(items, id);
            for (int n = 0; item == null && n < all.childCount; n++) if (all.GetChild(n) is var one && Data.Cursed.Of(one.name, "") == kind) item = one;
            foreach (Transform one in Game.GameAccess.CursedSpots(items)) if (Data.Cursed.Of(one.name, one.parent.name) == kind) spot = one;
            if (item == null || spot == null) return null;
            GameObject copy = Cloner.Place(item.gameObject, kind.Name, spot.rotation, new Vector3(kind.MidX, -kind.Rest, kind.MidZ), Vector3.zero, 0f, 1f);
            foreach (Light light in copy.GetComponentsInChildren<Light>(true)) light.enabled = false;
            foreach (Transform part in copy.GetComponentsInChildren<Transform>(true)) if (part.name.EndsWith("Canvas")) part.gameObject.SetActive(false); // its questions
            return copy;
        }

        /// <summary>For the editor. Another look that isn't here (yet) is the usual one.</summary>
        public GameObject Breaker(WallPart part) => (BreakerStyles.Of(part) is { } style ? BreakerLook(part, style) : null) ?? Cloner.Copy(_breaker.gameObject, _breaker.position, BreakerPlace(part), BreakerTurn(part));

        /// <summary>What is seen of a fuse box of another map, at its place on the wall.</summary>
        /// <returns>Null when it isn't here. Its own place is the middle of its underside.</returns>
        public GameObject BreakerLook(WallPart part, BreakerStyle style)
        {
            Asset asset = style.Asset;
            if (World.Packs.Get(asset) is not { } piece) return null;
            Quaternion upright = asset.Upright is { } u ? new Quaternion(u.X, u.Y, u.Z, u.W) : piece.transform.rotation;
            GameObject look = Cloner.Place(piece, asset.Id, upright, new Vector3(asset.MidX, asset.Bottom, asset.MidZ), Vector3.zero, 0f, 1f, true);
            foreach (Collider hard in look.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(hard); // the working one is clicked
            // The asylum's stands open, half a metre into the room.
            if (look.transform.Find("Fuse_Box_Door") is { } open && open != null) UnityEngine.Object.DestroyImmediate(open.gameObject);
            var holder = new GameObject("Fuse box look");
            look.transform.SetParent(holder.transform, true);
            WallSpot spot = Layout.SpotOf(part);
            var at = new Vector3(spot.X, style.Bottom + Layout.BaseOf(part.Floor), spot.Z);
            // The model looks south at angle 0, and the working one west.
            holder.transform.SetPositionAndRotation(at + BreakerOut(part) * (asset.Depth / 2f - 0.005f), Quaternion.Euler(0f, BreakerTurn(part) + 90f, 0f));
            holder.transform.SetParent(Cloner.Parent, true);
            return holder;
        }

        /// <summary>From the wall into the room.</summary>
        public static Vector3 BreakerOut(WallPart part) => Quaternion.Euler(0f, BreakerTurn(part), 0f) * Vector3.left;

        public static Vector3 BreakerPlace(WallPart part)
        {
            WallSpot spot = Layout.SpotOf(part);
            return new Vector3(spot.X, Shown.BreakerHeight + Layout.BaseOf(part.Floor), spot.Z);
        }

        /// <summary>The original faces west.</summary>
        public static float BreakerTurn(WallPart part) => part.AlongZ ? (part.Flip ? 180f : 0f) : (part.Flip ? 90f : 270f);

        private GameObject Doorway(Transform original, Vector3 to, float turn, Transform parent = null, bool mirror = false, string tint = null)
        {
            // "Colliders" and "Colliders.1" are the two door posts: their middle is the middle of the doorway.
            Vector3 middle = (Level.Need(original, "Collider Manager/Colliders").position + Level.Need(original, "Collider Manager/Colliders.1").position) / 2f;
            middle.y = original.position.y;
            return Cloner.Copy(original.gameObject, middle, to, turn, parent, 1f, mirror, tint);
        }

        /// <summary>The material by its name, with the tag that gives the floor its footsteps.</summary>
        /// <summary>One of Test_Level's own.</summary>
        private Material MaterialOf(string name)
        {
            foreach (MeshRenderer renderer in _inside.GetComponentsInChildren<MeshRenderer>(true))
                if (renderer.sharedMaterial is { } material && material != null && material.name == name) return material;
            throw new InvalidOperationException($"{Level.Base} has no material \"{name}\"");
        }

        private static Look LookOf(Transform root, string rendererName, string parentName, int layer)
        {
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.name.StartsWith(rendererName) || renderer.sharedMaterial == null) continue;
                for (Transform t = renderer.transform.parent; t != null && t != root.parent; t = t.parent)
                    if (t.name.StartsWith(parentName)) return new Look { Material = renderer.sharedMaterial, Layer = layer };
            }
            throw new InvalidOperationException($"{Level.Base} has no \"{rendererName}\" in \"{parentName}\"");
        }
    }
}
