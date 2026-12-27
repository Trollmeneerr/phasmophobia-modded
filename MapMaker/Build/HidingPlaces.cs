using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using MapMaker.Data;
using MapMaker.Game;
using UnityEngine;
using UnityEngine.AI;

namespace MapMaker.Build
{
    /// <summary>
    /// Closets in the walls and furniture to hide in or behind, as in the game's own houses: with a version that is
    /// blocked, from which the difficulty chosen in the lobby takes as many as it wants. How the game does it:
    /// Tools/HOW-HIDING.md
    /// </summary>
    internal sealed class HidingPlaces
    {
        /// <summary>For the checks: what kind it is, a point inside at the height of the floor, and its blocked version.</summary>
        public sealed record Place(string Kind, Vector3 Inside, BlockedZone Zone);

        private readonly HouseParts _parts;
        private readonly List<Place> _places = new();
        private int _failed;

        public HidingPlaces(HouseParts parts) => _parts = parts;

        // ── In a wall ───────────────────────────────────────────────────────────

        /// <summary>Test_Level's closet has doors but no hiding place. The rest is as in Tanglewood's foyer, which has the same closet: a second one with locked doors takes its place when it is blocked.</summary>
        public void Closet(WallPart part, RoomData high)
        {
            BlockedZone zone = null;
            Transform inside = null;
            try
            {
                _parts.Cloner.New("Hiding place", new Vector3(part.X, Layout.BaseOf(part.Floor), part.Z), 0, root =>
                {
                    GameObject on = Child(root.transform, "On", Vector3.zero), off = Child(root.transform, "Off", Vector3.zero);
                    off.SetActive(false);
                    Transform open = _parts.Closet(part, high, on.transform).transform;
                    foreach (Door door in _parts.Closet(part, high, off.transform).GetComponentsInChildren<Door>(true)) GameAccess.LockForGood(door);

                    Rigidbody body = on.AddComponent<Rigidbody>();
                    body.isKinematic = true;
                    body.useGravity = false;
                    BoxCollider area = on.AddComponent<BoxCollider>();
                    area.isTrigger = true;
                    area.center = new Vector3(0f, 1.25f, 0.22f);
                    area.size = new Vector3(1.32f, 2.5f, 0.43f);
                    ClosetZone closet = on.AddComponent<ClosetZone>();
                    closet.leftClosetDoor = Level.Need(open, "Mesh Manager/Left Door").GetComponent<Door>();
                    closet.rightClosetDoor = Level.Need(open, "Mesh Manager/Right Door").GetComponent<Door>();
                    closet.standOutsideEntrancePoint = Child(on.transform, "Entrance", new Vector3(0f, 0.03f, -0.35f)).transform;
                    closet.navSpot = inside = Child(on.transform, "Inside", new Vector3(0f, 0.03f, 0.3f)).transform;
                    closet.internalAreaObstacle = Obstacle(on.transform, new Vector3(0f, 1.25f, 0.35f), new Vector3(1.5f, 2.5f, 0.65f));

                    zone = Block(root, on, off);
                }, HouseParts.ClosetTurn(part, high));
                _places.Add(new Place("closet", inside.position, zone));
            }
            catch (Exception ex) { Failed("a closet", ex); }
        }

        /// <summary>Cuts the inside out of the ghost's area; the game opens it when the ghost goes after somebody in there.</summary>
        private static DynamicNavMeshObstacle Obstacle(Transform place, Vector3 middle, Vector3 size)
        {
            GameObject made = Child(place, "Nav Obstacle", Vector3.zero);
            NavMeshObstacle hole = NavBuilder.Carve(made, middle, size);
            DynamicNavMeshObstacle keeper = made.AddComponent<DynamicNavMeshObstacle>();
            GameAccess.WireObstacle(keeper, hole);
            return keeper;
        }

        private static GameObject Child(Transform parent, string name, Vector3 at)
        {
            var made = new GameObject(name);
            made.transform.SetParent(parent, false);
            made.transform.localPosition = at;
            return made;
        }

        private static BlockedZone Block(GameObject root, GameObject open, GameObject shut)
        {
            BlockedZone zone = root.AddComponent<BlockedZone>();
            GameAccess.WireZone(zone, open, shut);
            return zone;
        }

        // ── Furniture ───────────────────────────────────────────────────────────

        /// <summary>False when it has a script that this version of the game doesn't know: then it becomes decoration.</summary>
        public static bool IsWhole(GameObject copy)
        {
            foreach (Component part in copy.GetComponentsInChildren<Component>(true)) if (part == null) return false;
            return copy.GetComponentInChildren<PlayerHideoutBase>(true) != null;
        }

        /// <summary>A whole hiding place of another map, that brought everything along.</summary>
        public void Furniture(GameObject copy, Asset asset)
        {
            try
            {
                PlayerHideoutBase hideout = copy.GetComponentInChildren<PlayerHideoutBase>(true);
                if (hideout == null) { Failed(asset.Id, null); return; }
                BlockedZone zone = asset.Open == "" ? copy.GetComponentsInChildren<BlockedZone>(true).FirstOrDefault(GameAccess.CanBlock)
                    : Block(copy, Level.Need(copy.transform, asset.Open).gameObject, Level.Need(copy.transform, asset.Shut).gameObject);
                Vector3 inside = hideout.transform.position;
                foreach (BoxCollider area in hideout.GetComponents<BoxCollider>()) if (area.isTrigger) { inside = hideout.transform.TransformPoint(area.center); break; }
                inside.y = copy.transform.position.y;
                _places.Add(new Place(asset.Id, inside, zone));
            }
            catch (Exception ex) { Failed(asset.Id, ex); }
        }

        // ── Made in the editor ──────────────────────────────────────────────────

        /// <summary>An own place. What is there in only one state goes in On or Off, and the rest is ordinary furniture.</summary>
        private sealed record Own(ItemData Box, GameObject Root, GameObject On, GameObject Off);
        private readonly Dictionary<int, Own> _own = new();

        /// <summary>Before the furniture. Both states are switched on until all of it stands there.</summary>
        public void Begin(MapData map, Transform house)
        {
            foreach (ItemData box in map.Items)
            {
                if (!Hideout.Is(box)) continue;
                GameObject root = Child(house, "Own hiding place", Vector3.zero);
                root.transform.SetPositionAndRotation(new Vector3(box.X, Layout.BaseOf(box.Floor), box.Z), Quaternion.Euler(0f, box.Angle, 0f));
                _own[box.Id] = new Own(box, root, Child(root.transform, "On", Vector3.zero), Child(root.transform, "Off", Vector3.zero));
            }
        }

        /// <summary>Where something belongs that isn't always there, or null.</summary>
        public Transform StateOf(ItemData item) =>
            item.Only == HideState.Always || !_own.TryGetValue(item.Hide, out Own own) ? null : (item.Only == HideState.Open ? own.On : own.Off).transform;

        /// <summary>After the furniture: as Edgefield's places without doors.</summary>
        public void Finish(MapData map)
        {
            foreach (Own own in _own.Values)
            {
                own.Off.SetActive(false);
                try
                {
                    var (w, h, d) = Layout.SizeOf(own.Box);
                    Vector3 middle = new(0f, h / 2f, 0f), size = new(w, h, d);
                    _parts.Cloner.New("HidingSpot", own.Root.transform.position, 0, made =>
                    {
                        BoxCollider area = made.AddComponent<BoxCollider>();
                        area.isTrigger = true;
                        (area.center, area.size) = (middle, size);
                        GameAccess.WireSpot(made.AddComponent<HidingSpot>(), Obstacle(made.transform, middle, size));
                    }, own.Box.Angle).transform.SetParent(own.On.transform, true);
                    if (Hideout.NeedsWall(map, own.Box)) Shut(own.Off.transform, middle, size);
                    _places.Add(new Place("made in the editor", own.Root.transform.position, Block(own.Root, own.On, own.Off)));
                }
                catch (Exception ex) { Failed(own.Box.Name ?? "an own hiding place", ex); }
            }
        }

        /// <summary>An invisible wall in the place of the hiding spot. As those of <see cref="Solids"/>, light and sight go through.</summary>
        private static void Shut(Transform off, Vector3 middle, Vector3 size)
        {
            GameObject wall = Child(off, "Blocked", Vector3.zero);
            wall.layer = 17;
            BoxCollider area = wall.AddComponent<BoxCollider>();
            (area.center, area.size) = (middle, size);
            NavBuilder.Carve(wall, middle, size);
        }

        /// <summary>What can go again may not be in the walking area that is made once: it cuts its own hole while it is there.</summary>
        public void Show(bool on)
        {
            foreach (Own own in _own.Values) own.On.SetActive(on);
        }

        private void Failed(string what, Exception ex)
        {
            _failed++;
            Core.Fail($"CHECK BAD nobody can hide in {what}: {ex?.Message ?? "it lost its scripts"}");
        }

        // ── The difficulty ──────────────────────────────────────────────────────

        /// <summary>The level's own list and numbers. With numbers but no places the game's start of the match breaks off, so this is also needed without any.</summary>
        public void Wire(LevelController level)
        {
            BlockedZone[] zones = _places.Where(p => p.Zone != null).Select(p => p.Zone).ToArray();
            GameAccess.WireHiding(level, zones, Hiding.Blocked(zones.Length));
            HidingCheck.Places = _places.ToArray();
            string kinds = string.Join(", ", _places.GroupBy(p => p.Kind).Select(g => $"{g.Count()} {g.Key}"));
            Core.Log($"CHECK {(_failed == 0 && zones.Length == _places.Count ? "OK " : "BAD")} hiding places: {_places.Count}{(kinds == "" ? "" : $" ({kinds})")}, {zones.Length} of them can be blocked");
        }
    }
}
