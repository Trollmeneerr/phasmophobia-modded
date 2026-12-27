using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using MapMaker.Data;
using MapMaker.Game;
using UnityEngine;

namespace MapMaker.Build
{
    /// <summary>
    /// What the game's own houses have around them and Test_Level hasn't, or only for its old houses: the outside area that
    /// tells the game a player left the house, the change of sound at the front door, and what keeps players on the map.
    /// </summary>
    internal static class Outdoors
    {
        private const int OnlyTouch = 0;
        private const int Invisible = 26; // the game's own layer for such walls: they stop players and things, and no ghost, sound or look

        /// <summary>Invisible walls along the walkway, and around the garden for whoever gets past them.</summary>
        public static void Fence(Transform outside, MapData map, Area g)
        {
            Walkway way = Surroundings.WayOf(map);
            foreach (SolidBox b in way.Walls()) Closed("Edge of the walkway", new Vector3(b.X0, b.Y0, b.Z0), new Vector3(b.X1, b.Y1, b.Z1));
            Core.Log($"CHECK {(way.Reaches ? "OK " : "BAD")} walkway: {(way.Reaches ? $"{Walkway.Wide:0} m wide from the truck to every front door, {way.Sides.Count} sides closed" : "it can't reach every front door, so the whole garden is open")}");
            Wall(g.X0 - 1f, g.Z0 - 1f, g.X0, g.Z1 + 1f);
            Wall(g.X1, g.Z0 - 1f, g.X1 + 1f, g.Z1 + 1f);
            Wall(g.X0, g.Z0 - 1f, g.X1, g.Z0);
            Wall(g.X0, g.Z1, g.X1, g.Z1 + 1f);

            void Wall(float x0, float z0, float x1, float z1) => Closed("Edge of the map", new Vector3(x0, -1f, z0), new Vector3(x1, 6f, z1));
            void Closed(string name, Vector3 min, Vector3 max)
            {
                var wall = new GameObject(name) { layer = Invisible };
                wall.transform.SetParent(outside, false);
                Fit(wall.AddComponent<BoxCollider>(), min, max);
            }
        }

        /// <summary>
        /// The room outside only reached from the truck to where the old houses began. A player is only "out of the house"
        /// after walking into it, so whoever left by another side stayed inside for the game: sanity, hunts, everything.
        /// </summary>
        public static void WireOutside(LevelRoom outside, MapData map)
        {
            outside.gameObject.layer = 0; // see MapBuilder.RoomLayer
            var kept = new List<Area>();
            TruckPlace truck = TruckPlace.Of(map);
            foreach (BoxCollider old in outside.GetComponents<BoxCollider>())
            {
                // They lie around the usual place, where there can be a room now.
                if (!truck.IsUsual) Fit(old, new Vector3(truck.Space.X0, -0.1f, truck.Space.Z0), new Vector3(truck.Space.X1, 3.6f, truck.Space.Z1));
            }
            if (!truck.IsUsual) Physics.SyncTransforms();
            foreach (BoxCollider old in outside.GetComponents<BoxCollider>())
                kept.Add(new Area(old.bounds.min.x, old.bounds.min.z, old.bounds.max.x, old.bounds.max.z));
            List<Area> areas = Layout.OutsideAreas(map, kept);
            // Whoever is upstairs, in a room that sticks out over the garden, isn't outside.
            float top = map.Rooms.Exists(r => r.Floor > 0) ? Layout.Storey - 0.15f : 3.6f;
            foreach (Area area in areas)
            {
                // On the room's own object: only then the game notices who walks in.
                BoxCollider box = outside.gameObject.AddComponent<BoxCollider>();
                box.isTrigger = true;
                Fit(box, new Vector3(area.X0, -0.1f, area.Z0), new Vector3(area.X1, top, area.Z1));
                GameAccess.AddArea(outside, box);
            }
            Core.Log($"CHECK {(kept.Count > 0 && areas.Count > 0 ? "OK " : "BAD")} outside area: {kept.Count} parts by the truck, {areas.Count} added around the house");
        }

        public static void WireSound(Cloner cloner, Transform systems, MapData map, List<Door> exits, List<(WallPart part, bool houseIsHigh)> exitParts)
        {
            SoundController sound = systems.GetComponentInChildren<SoundController>(true);
            var inside = GameAccess.SoundInside(sound);
            var outside = sound.exteriorSnapshot;
            if (inside == null || outside == null) Core.Fail("CHECK BAD sound at the front door: the game's sound settings are missing");
            else
            {
                // On both sides of each door to the outside; it also tells the truck's map on which floor a player is.
                foreach (var (part, houseIsHigh) in exitParts)
                {
                    float turn = part.AlongZ ? (houseIsHigh ? 90f : 270f) : (houseIsHigh ? 0f : 180f); // forward = into the house
                    foreach (bool isInside in new[] { true, false })
                        cloner.New(isInside ? "1st Floor Mixer Swap" : "Exterior Mixer Swap", new Vector3(part.X, 0f, part.Z), OnlyTouch, zone =>
                        {
                            Rigidbody body = zone.AddComponent<Rigidbody>();
                            body.isKinematic = true;
                            body.useGravity = false;
                            BoxCollider box = zone.AddComponent<BoxCollider>();
                            box.isTrigger = true;
                            // Not wider than the doorway and its posts, so it never sticks through a wall next to it.
                            box.size = new Vector3(Mathf.Max(1.2f, Layout.WidthOf(part) + 0.2f), 2.4f, 1f);
                            box.center = new Vector3(0f, 1.25f, isInside ? 0.8f : -0.8f);
                            GameAccess.SetSwap(zone.AddComponent<ChangeMixer>(), isInside ? inside : outside);
                        }, turn);
                }
                // The level's own one has no sound setting and fails for whoever walks through it.
                foreach (ChangeMixer swap in Resources.FindObjectsOfTypeAll<ChangeMixer>())
                    if (swap.snapshot == null && swap.gameObject.scene == systems.gameObject.scene) GameAccess.SetSwap(swap, outside);
                Core.Log($"CHECK OK  sound changes at {exitParts.Count} front door(s)");
            }

            // Without it, the ghost event that knocks on the front door breaks off.
            if (GameAccess.Knock(sound) == null && exits.Count > 0)
            {
                AudioClip clip = KnockClip(exits[0]);
                var at = new GameObject("Door knocking");
                at.transform.SetParent(cloner.Parent, false);
                at.transform.position = new Vector3(exitParts[0].part.X, 1.2f, exitParts[0].part.Z);
                AudioSource source = at.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.clip = clip;
                source.spatialBlend = 1f;
                source.minDistance = 1f;
                source.maxDistance = 20f;
                source.outputAudioMixerGroup = GameAccess.GroupInside(sound);
                GameAccess.SetKnock(sound, source);
                Core.Log($"CHECK {(clip != null ? "OK " : "BAD")} knocking on the front door: {(clip != null ? clip.name : "no sound found")}");
            }

            HouseAmbientSoundController ambient = systems.GetComponentInChildren<HouseAmbientSoundController>(true);
            if (ambient?.col == null) Core.Fail("CHECK BAD sounds of the house: not found");
            else Fit(ambient.col, new Vector3(map.Rooms.Min(r => r.X), Layout.BaseOf(map.Rooms.Min(r => r.Floor)) + 0.2f, map.Rooms.Min(r => r.Z)), new Vector3(map.Rooms.Max(r => r.East), Layout.BaseOf(map.Rooms.Max(r => r.Floor)) + Layout.Height, map.Rooms.Max(r => r.North)));
        }

        /// <summary>
        /// As in Edgefield: a zone at the foot of the stairs and one at their head, each with the sound of its floor. They
        /// also tell the truck's map on which floor a player is.
        /// </summary>
        public static void WireStairSound(Cloner cloner, Transform systems, MapData map)
        {
            List<ItemData> all = Stairs.Good(map);
            if (all.Count == 0) return;
            SoundController sound = systems.GetComponentInChildren<SoundController>(true);
            int made = 0;
            foreach (ItemData stairs in all)
                foreach (bool up in new[] { false, true })
                {
                    int floor = stairs.Floor + (up ? 1 : 0);
                    var mix = GameAccess.SoundOf(sound, floor);
                    if (mix == null) continue;
                    Area a = Stairs.Place(stairs, up ? Stairs.Get(stairs).End : Stairs.Get(stairs).Start);
                    cloner.New(Floors.NameOf(floor) + " Mixer Swap", new Vector3((a.X0 + a.X1) / 2f, Layout.BaseOf(floor), (a.Z0 + a.Z1) / 2f), OnlyTouch, zone =>
                    {
                        Rigidbody body = zone.AddComponent<Rigidbody>();
                        body.isKinematic = true;
                        body.useGravity = false;
                        BoxCollider box = zone.AddComponent<BoxCollider>();
                        box.isTrigger = true;
                        box.size = new Vector3(a.X1 - a.X0 + 0.25f, 2.2f, a.Z1 - a.Z0 + 0.25f);
                        box.center = new Vector3(0f, 1.2f, 0f);
                        GameAccess.SetSwap(zone.AddComponent<ChangeMixer>(), mix, floor);
                    });
                    made++;
                }
            Core.Log($"CHECK {(made == all.Count * 2 ? "OK " : "BAD")} sound changes at {all.Count} stairs: {made} zones");
        }

        /// <summary>
        /// Every house has boxes in which sounds count as outside, or as in the truck. Test_Level has none: there everything
        /// outside sounded as if it were on the first floor, so muffled for whoever stands next to it.
        /// </summary>
        public static void WireOutsideSound(Cloner cloner, Transform systems, Transform truckArea)
        {
            SoundController sound = systems.GetComponentInChildren<SoundController>(true);
            var places = new Il2CppSystem.Collections.Generic.List<AudioGroupOverride>(); // the first that fits counts, so the truck goes first
            BoxCollider truck = truckArea.GetComponentInChildren<CCTVTruckTrigger>(true)?.GetComponent<BoxCollider>();
            if (truck != null) Add("Truck Sound", truck.bounds, GameAccess.GroupTruck(sound));
            foreach (Collider part in truckArea.GetComponent<LevelRoom>().roomColliders) if (part != null) Add("Exterior Sound", part.bounds, sound.exteriorGroup);
            sound.audioGroupOverrides = places;
            Core.Log($"CHECK {(truck != null && places.Count > 1 ? "OK " : "BAD")} sound outside: {places.Count} places, truck {(truck != null ? "found" : "not found")}");

            void Add(string name, Bounds area, UnityEngine.Audio.AudioMixerGroup group) => cloner.New(name, Vector3.zero, OnlyTouch, place =>
            {
                BoxCollider box = place.AddComponent<BoxCollider>();
                box.isTrigger = true;
                (box.center, box.size) = (area.center, area.size);
                AudioGroupOverride one = place.AddComponent<AudioGroupOverride>();
                GameAccess.SetSoundPlace(one, box, group);
                places.Add(one);
            });
        }

        /// <summary>The box under the map that brings back whoever falls through the floor was only under the old houses.</summary>
        public static void WireFall(Dictionary<string, Transform> roots)
        {
            BoxCollider box = roots.TryGetValue("---NAV---", out Transform nav) ? nav.GetComponentInChildren<FallTeleportBox>(true)?.GetComponent<BoxCollider>() : null;
            if (box == null) { Core.Fail("CHECK BAD fall protection: not found"); return; }
            Area g = Layout.Ground;
            Fit(box, new Vector3(g.X0 - 20f, -6f, g.Z0 - 20f), new Vector3(g.X1 + 20f, -4.5f, g.Z1 + 20f));
            Core.Log("CHECK OK  fall protection under the whole map");
        }

        /// <summary>The sound Bleasdale uses when it's in memory, otherwise one of the door's own.</summary>
        private static AudioClip KnockClip(Door door)
        {
            AudioClip key = null;
            foreach (AudioClip clip in Resources.FindObjectsOfTypeAll<AudioClip>())
            {
                if (clip.name.Contains("knock", StringComparison.OrdinalIgnoreCase) && clip.name.Contains("door", StringComparison.OrdinalIgnoreCase)) return clip;
                if (clip.name == "Door key lock 01") key = clip;
            }
            if (key != null) return key;
            foreach (var clips in new[] { door.doorLockClips, door.doorUnlockClips })
                if (clips != null)
                    foreach (AudioClip clip in clips)
                        if (clip != null) return clip;
            return null;
        }

        /// <summary>Gives a box its corners in the world. Its object may be moved, scaled or turned by quarters.</summary>
        private static void Fit(BoxCollider box, Vector3 min, Vector3 max)
        {
            Vector3 a = box.transform.InverseTransformPoint(min), b = box.transform.InverseTransformPoint(max);
            box.center = (a + b) / 2f;
            box.size = new Vector3(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y), Mathf.Abs(a.z - b.z));
        }
    }
}
