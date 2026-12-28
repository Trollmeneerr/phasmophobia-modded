using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using MapMaker.Data;
using MapMaker.Game;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// Makes a map in the game's own Test_Level, in the moment between its Awake and Start: the old houses go, the map's
    /// rooms are built from own blocks with the game's materials, and doors, lamps, closets and furniture are copies of
    /// the level's own ones. The truck and all game systems stay the originals.
    /// </summary>
    internal static class MapBuilder
    {
        public const string BaseScene = "Test_Level", VariantScene = "Test_Level None";
        // Rooms as in every real map. Test_Level has them on 24, which touches neither players nor the ghost: nobody is ever "inside".
        private const int RoomLayer = 0;

        public static void Build(string sceneName, MapData map)
        {
            MapData made = map;
            map = Hideout.Spread(map); // what turns when it is blocked stands there twice
            TruckMap.Begin(map);
            var built = new Level(sceneName);
            Transform systems = built.Systems, inside = built.Inside, truckArea = built.TruckArea;
            Transform controllers = Level.Need(systems, "_Controllers");
            LevelController level = Level.Need(controllers, "Level Controller").GetComponent<LevelController>();

            var loose = new LooseThings(built.Scene, inside, Level.Need(inside, "ROOM_Props_Building/Props"));
            // After the loose things of the old houses are known by their places, and before anything asks where the truck is.
            Truck.ForMatch(built, map);
            Transform outside = built.NewRoot("MapMaker Outside"), house = built.NewRoot(OtherLamps.House);
            var cloner = new Cloner(house, inside);
            var parts = new HouseParts(built, loose, cloner);
            foreach (Block b in Layout.Blocks(map)) parts.Block(house, b);
            var looks = Looks.FromElsewhere(map).ToList();
            var bare = looks.Where(l => World.Packs.Get(l) == null).Select(l => l.Key).ToList();
            if (looks.Count > 0) Core.Log($"CHECK {(bare.Count == 0 ? "OK " : "BAD")} walls, floors and ceilings of other maps: {looks.Count}, {bare.Count} missing{(bare.Count == 0 ? "" : ": " + World.Packs.Some(bare))}");
            var around = new Outside(built, outside, parts, true);
            around.Sync(map);
            Rain.KeepOut(built, map);

            // ── Doors and closets ──
            var doorsOf = map.Rooms.ToDictionary(r => r.Id, _ => new List<Door>());
            var doors = new List<Door>();
            int windowsMade = 0;
            var prints = new List<string>();
            var doorIn = new List<(WallPart part, Door door)>(); // a double door is in it twice
            var curtains = new List<(WallPart part, Transform curtain)>();
            var exits = new List<Door>();
            var hiding = new HidingPlaces(parts);
            var exitParts = new List<(WallPart part, bool houseIsHigh)>();
            foreach (WallPart part in map.WallParts)
            {
                var (low, high) = Layout.Sides(map, part);
                bool leadsOut = low == null || high == null;
                if (part.Kind == WallKind.Closet) hiding.Closet(part, high);
                if (part.Kind == WallKind.Window) Windowed(part, low, high);
                if (part.Kind != WallKind.Door) continue;
                Door[] leaves = parts.Door(part, low, high).GetComponentsInChildren<Door>(true);
                if (leaves.Length != (Doors.IsDouble(part) ? 2 : 1)) Core.Fail($"CHECK BAD a door has {leaves.Length} working leaves");
                if (leadsOut) exitParts.Add((part, high != null));
                foreach (Door door in leaves)
                {
                    if (leadsOut) exits.Add(door);
                    doors.Add(door);
                    doorIn.Add((part, door));
                    if (low != null) doorsOf[Shape.KeyOf(low)].Add(door);
                    if (high != null) doorsOf[Shape.KeyOf(high)].Add(door);
                }
            }
            if (doorIn.Count(d => Doors.IsDouble(d.part)) is > 0 and var two) Core.Log($"CHECK      double doors: {two / 2}, with {two} working leaves");
            if (parts.CurtainsHung + parts.NoCurtain.Count > 0) Core.Log($"CHECK {(parts.NoCurtain.Count == 0 ? "OK " : "BAD")} curtains: {parts.CurtainsHung}, {parts.NoCurtain.Count} missing{(parts.NoCurtain.Count == 0 ? "" : ": " + World.Packs.Some(parts.NoCurtain))}");

            if (parts.WindowLooks + parts.BareWindows.Count > 0) Core.Log($"CHECK {(parts.BareWindows.Count == 0 ? "OK " : "BAD")} windows of other maps: {parts.WindowLooks}, {parts.BareWindows.Count} stay a usual one{(parts.BareWindows.Count == 0 ? "" : ": " + World.Packs.Some(parts.BareWindows))}");
            if (parts.Leaves + parts.BareDoors.Count > 0) Core.Log($"CHECK {(parts.BareDoors.Count == 0 ? "OK " : "BAD")} doors with another leaf: {parts.Leaves}, {parts.BareDoors.Count} stay the usual one{(parts.BareDoors.Count == 0 ? "" : ": " + World.Packs.Some(parts.BareDoors))}");
            int windows = map.WallParts.Count(p => p.Kind == WallKind.Window);
            if (windows > 0) Core.Log($"CHECK {(windowsMade == windows ? "OK " : "BAD")} windows: {windowsMade} of {windows}");
            if (prints.Count > 0) Core.Fail("CHECK BAD windows with a fingerprint that is always there: " + string.Join(", ", prints));
            else if (windows > 0) Core.Log("CHECK OK  no window has a fingerprint of its own");
            void Windowed(WallPart part, RoomData low, RoomData high)
            {
                try
                {
                    GameObject window = parts.Window(part, low, high);
                    if (WindowLook.HasPrint(window)) prints.Add(Windows.Get(part.Style).Id);
                    if (window.transform.Find("Curtain") is { } curtain && curtain != null) curtains.Add((part, curtain));
                    windowsMade++;
                }
                catch (Exception ex) { Core.Fail("A window stays an open hole: " + ex.Message); }
            }

            // ── Furniture ──
            var wires = new Wires(parts, map);
            var others = new Others();
            var solids = new Solids(house);
            var taps = new Taps(cloner, inside);
            var lent = new Lent(parts);
            var opening = new LentLeaves(parts);
            var bands = new Bands();
            HashSet<ItemData> filled = Solid.Filled(map), works = Works.Chosen(map);
            Occlusion.Begin(map);
            int missing = 0, stairs = 0;
            Area yard = Surroundings.YardOf(map);
            hiding.Begin(map, house);
            foreach (ItemData item in map.Items)
            {
                if (Hideout.Is(item)) continue;
                if (Stairs.Is(item))
                {
                    try { parts.Stairs(house, item, new Editor.StairLook(map, item)); stairs++; }
                    catch (Exception ex) { missing++; Core.Fail("CHECK BAD stairs couldn't be built: " + ex); }
                    continue;
                }
                Asset asset = Catalog.Get(item.Asset);
                Transform state = solids.State = hiding.StateOf(item);
                if (Barrier.Is(item)) { solids.Wall(item, Layout.RoomAt(map, item) != null); continue; }
                bool other = asset != null && parts.IsPiece(asset);
                try
                {
                    GameObject copy = parts.Item(item, works.Contains(item));
                    if (copy == null)
                    {
                        missing++;
                        if (other) others.Missing.Add(asset.Id);
                        else Core.Warn($"\"{item.Asset}\" isn't in this version of the game, so it is left out");
                        continue;
                    }
                    if (other) others.Add(copy);
                    if (state != null) copy.transform.SetParent(state, true);
                    if (asset.Group == Catalog.OutsideGroup)
                    {
                        copy.transform.position += new Vector3(0f, Surroundings.GroundAt(map, item), 0f);
                        if (Surroundings.Away(yard, item.X, item.Z) > 12f) Outside.NoShadow(copy);
                    }
                    Occlusion.Add(map, copy, item);
                    RoomData room = Shape.Main(map, Layout.RoomAt(map, item));
                    if (asset.Hides) hiding.Furniture(copy, asset); // with its own colliders; a box would fill the place where players hide
                    else solids.Fit(copy, asset, item, room != null, filled.Contains(item) || Taps.IsOn(copy), Solid.InDoorway(map, item), map.Items.Exists(on => Placing.StandsOn(item, on)), filled.Contains(item) ? Solid.PlacesIn(map, item) : null);
                    if (state != null) continue; // only decoration
                    wires.Furniture(room, item, copy, other);
                    bands.Add(item, copy);
                    if (room != null && other && !asset.Hides) taps.Join(copy);
                    if (other && works.Contains(item)) { lent.Join(item); opening.Join(item, copy); }
                }
                catch (Exception ex)
                {
                    missing++;
                    if (other) others.Missing.Add(asset.Id);
                    Core.Fail($"\"{asset?.Name}\" couldn't be placed: {ex.Message}");
                }
            }
            hiding.Finish(made); // in the other one what turned looks like something that was put in
            if (Floors.Used(map) is { Count: > 1 } floors) Core.Log($"CHECK {(stairs >= floors.Count - 1 ? "OK " : "BAD")} floors: {string.Join(", ", floors.Select(f => $"{Floors.NameOf(f)} {map.Rooms.Count(r => r.Floor == f)} rooms"))}; {stairs} stairs");
            bands.Connect(map, works, systems.GetComponentInChildren<SoundController>(true));
            others.Report();
            taps.Report();
            parts.MadeLoose.Tell(map.Items.Count(i => Handling.IsMadeLoose(i) && !works.Contains(i)));
            if (map.Items.Count(Handling.IsMadeFixed) is > 0 and var stay) Core.Log($"CHECK      loose things that stay where they are: {stay}");
            int still = map.Items.Count(i => i.Only == HideState.Always && Works.Get(i.Asset) != null && !works.Contains(i));
            Core.Log($"CHECK      furniture that works: {string.Join(", ", works.Where(i => !Handling.IsMadeLoose(i)).Select(i => Works.Get(i.Asset)?.Does ?? "lent").GroupBy(d => d).Select(g => $"{g.Count()} {g.Key}"))}{(still > 0 ? $"; {still} only look real, as there are too many" : "")}");

            foreach (var (part, door) in doorIn) Occlusion.Add(part, door);
            foreach (var (part, curtain) in curtains) Occlusion.Add(curtain.gameObject, part.X + curtain.forward.x * -0.3f, part.Z + curtain.forward.z * -0.3f, part.Floor); // it looks into the room
            Occlusion.ReportDoors();

            // ── Lamps and switches, and the rooms ──
            var rooms = new Dictionary<int, LevelRoom>();
            var probes = new Dictionary<int, (ReflectionProbe probe, int room)>();
            Reflections.Forget();
            wires.Connect();
            if (parts.SwitchLooks + parts.BareSwitches.Count > 0) Core.Log($"CHECK {(parts.BareSwitches.Count == 0 ? "OK " : "BAD")} light switches of other maps: {parts.SwitchLooks}, {parts.BareSwitches.Count} stay the usual one{(parts.BareSwitches.Count == 0 ? "" : ": " + World.Packs.Some(parts.BareSwitches))}");
            foreach (RoomData data in Shape.Mains(map))
            {
                rooms[data.Id] = Room(cloner, data, Shape.Tiles(map, data), wires.SwitchesOf(data), doorsOf[data.Id]);
                // Each rectangle has its own picture, as a room with corners can't be mirrored in one box.
                foreach (RoomData tile in Shape.Tiles(map, data))
                    try { if (Reflections.Add(tile, house, wires.LampsOf(data)) is { } probe) probes[tile.Id] = (probe, data.Id); }
                    catch (Exception ex) { Core.Fail($"CHECK BAD {data.Name} has no reflections: {ex.Message}"); }
            }
            wires.Finish(rooms, probes);
            try { Moonlight.Add(map, house); }
            catch (Exception ex) { Moonlight.Forget(); Core.Fail("CHECK BAD no light by the windows: " + ex.Message); }

            // ── The game's own systems ──
            GameAccess.WireLevel(level, rooms.Values.ToArray(), doors.ToArray(), exits.ToArray());
            hiding.Wire(level);
            GameAccess.WireEvidence(Level.Need(controllers, "Evidence Controller").GetComponent<EvidenceController>(), rooms.Values.ToArray());
            var breakers = map.WallParts.Where(p => p.Kind == WallKind.Breaker).OrderBy(p => p.Id).ToList(); // the players only tell each other the number of the place
            GameAccess.PlaceBreaker(level, systems.GetComponentInChildren<FuseBox>(true), breakers.ConvertAll(p => (HouseParts.BreakerPlace(p), HouseParts.BreakerTurn(p))), house, wires.All);
            BreakerLooks.Add(parts, breakers);

            Transform[] cursed = GameAccess.CursedSpots(Level.Need(systems, "Cursed Possessions").GetComponent<CursedItemsController>()).ToArray();
            List<CursedSpot> places = Cursed.Spots(map);
            var unknown = new List<string>();
            foreach (Transform spot in cursed)
            {
                CursedKind kind = Cursed.Of(spot.name, spot.parent == null ? "" : spot.parent.name);
                if (kind == null) unknown.Add(spot.name);
                CursedSpot to = places.Find(p => p.Kind == (kind ?? Cursed.All[1]));
                // The game gives the item the place and the turn of its spot. The circle has no weight: what is too high stays there.
                var (x, y, z) = Cursed.ZeroOf(to);
                spot.SetPositionAndRotation(new Vector3(x, y, z), Quaternion.Euler(0f, to.Angle, 0f) * spot.rotation);
            }
            // The summoning circle is two metres wide, with candles around it; the other things fit anywhere.
            Core.Log($"CHECK {(places[0].Free >= Layout.CircleRadius ? "OK " : "BAD")} room for the summoning circle: {places[0].Free:0.0} m around it");
            Core.Log($"CHECK {(unknown.Count == 0 ? "OK " : "BAD")} cursed items: {cursed.Length} spots, {places.Count(p => p.Own)} placed by hand{(unknown.Count == 0 ? "" : ", not known: " + World.Packs.Some(unknown))}");
            // It moves to its own room when the game has chosen one; until then as far from the truck as possible.
            var (backX, backZ) = TruckPlace.Of(map).At(1f, 11.5f);
            var (far, farX, farZ) = Walkable.StartFor(map, backX, backZ);
            Level.Need(controllers, "GhostController").Find("Ghost_Main").position = new Vector3(farX, Layout.BaseOf(far.Floor), farZ);
            GameAccess.SetFloorHeights(systems, map);

            GameAccess.RepairTruck(built.Scene, systems, truckArea, cloner);
            TruckMap.Put(systems);
            Outdoors.WireOutside(truckArea.GetComponent<LevelRoom>(), map);
            Outdoors.WireSound(cloner, systems, map, exits, exitParts);
            Outdoors.WireStairSound(cloner, systems, map);
            Outdoors.WireFall(built.Roots);
            Outdoors.WireOutsideSound(cloner, systems, truckArea);
            cloner.Done();
            MissedPower.Built(house);

            // ── The old houses. Switched off now, so their Start never runs, and removed at the end of the frame ──
            Remove(inside);
            Remove(built.Zones.Find("ZONE_Exterior_Playable"));
            foreach (Transform t in built.OldBitsByTruck().ToList()) Remove(t);
            if (built.Roots.TryGetValue("---LIGHTING & EFFECTS---", out Transform effects)) Remove(effects.Find("SkyboxBlockers"));

            // The game baked which objects hide each other; that is wrong for the new house.
            foreach (Camera camera in Resources.FindObjectsOfTypeAll<Camera>()) camera.useOcclusionCulling = false;

            hiding.Show(false);
            NavBuilder.Build(house, map);
            hiding.Show(true);
            string above = NavBuilder.AboveCeilings(map);
            if (above == "") Core.Log("CHECK OK  nothing can walk on top of the ceilings"); else Core.Fail("CHECK BAD the ghost can get on top of the ceiling of " + above);
            solids.Done();
            lent.Done();
            opening.Tell();
            wires.Done();
            Tints.Report();
            ShadowPictures.Begin(Shadows.Sides(house) + around.LampsByHouse * 6);
            Core.Log($"\"{map.Name}\": {rooms.Count} rooms ({map.Rooms.Count} parts), {doors.Count} doors, {map.WallParts.Count(p => p.Mirror) + map.Items.Count(i => i.Mirror)} mirrored, {map.Items.Count - missing} of {map.Items.Count} items, {wires.Extra} lamp(s) of other maps give light, {cloner.IdsUsed} network IDs; {loose.Found} loose things of the old houses taken away");
        }

        // ── Parts ───────────────────────────────────────────────────────────────

        private static LevelRoom Room(Cloner cloner, RoomData data, List<RoomData> tiles, List<LightSwitch> switches, List<Door> doors) =>
            cloner.New("Room " + data.Name, new Vector3(data.MiddleX, Layout.BaseOf(data.Floor), data.MiddleZ), RoomLayer, room =>
            {
                // One box for each rectangle: Tanglewood's dining room has two as well.
                var areas = new List<Collider>();
                foreach (RoomData tile in tiles)
                {
                    BoxCollider area = room.AddComponent<BoxCollider>();
                    area.isTrigger = true;
                    area.center = new Vector3(tile.MiddleX - data.MiddleX, Layout.Height / 2f, tile.MiddleZ - data.MiddleZ);
                    area.size = new Vector3(tile.Width, Layout.Height + 0.2f, tile.Depth);
                    areas.Add(area);
                }
                GameAccess.WireRoom(room.AddComponent<LevelRoom>(), data.Name, areas, switches, doors.ToArray(), data.Floor);
            }).GetComponent<LevelRoom>();

        /// <summary>Furniture of other maps (and pieces of Test_Level itself that are found by their place).</summary>
        private sealed class Others
        {
            private int _placed, _loose;
            public readonly List<string> Missing = new();

            public void Add(GameObject copy)
            {
                _placed++;
                if (copy.GetComponent<Prop>() != null) _loose++;
            }

            public void Report()
            {
                if (_placed + Missing.Count == 0) return;
                string text = $"furniture of other maps: {_placed} placed, {_loose} of them can be picked up; {Missing.Count} missing";
                if (Missing.Count == 0) Core.Log("CHECK OK  " + text);
                else Core.Fail($"CHECK BAD {text}: {World.Packs.Some(Missing.Distinct().ToList())}");
            }
        }

        // ── Helpers ─────────────────────────────────────────────────────────────

        private static void Remove(Transform old)
        {
            if (old == null) return;
            old.gameObject.SetActive(false);
            Object.Destroy(old.gameObject);
        }
    }
}
