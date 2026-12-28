using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppPhoton.Pun;
using MapMaker.Data;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// Gives furniture simple boxes to bump into, instead of the game's own colliders that follow every bump of a model,
    /// and keeps the ghost's walking area off the furniture.
    /// </summary>
    internal sealed class Solids
    {
        // Solid stops players and what the ghost sees, as nearly all furniture does in the houses. Shelf holds things that
        // were put down, but players walk past it and the ghost sees through it. Not all equipment can be placed on it: see Data.Solid.Parts.
        private const int Solid = 0, Shelf = 29;

        private readonly Transform _house;
        private readonly List<GameObject> _forWalking = new();
        private int _boxed, _boxes, _own, _nothing, _small, _walls, _opened, _things, _through;

        private static int _firm, _loose; // colliders of small working things that stop equipment, and that don't

        /// <summary>For what isn't always there: the state of the hiding place that the next thing belongs to. Null for the rest.</summary>
        public Transform State { get; set; }

        public Solids(Transform house) => (_house, _firm, _loose) = (house, 0, 0);

        /// <summary>
        /// An invisible wall. The layer of the game's own ("InvisibleWalls", 26) also stops what the ghost sees and hears; "Camera" (17)
        /// stops players in the same way, but can be looked through. Every layer that stops players stops loose things too, and
        /// pushed them out of the wall or let them lie on it, in the air. So the wall itself leaves out all but the players.
        /// </summary>
        public void Wall(ItemData item, bool indoors)
        {
            const int seeThrough = 17, players = 1 << 10 | 1 << 11 | 1 << 15; // alive, what belongs to their view, dead
            var (w, h, d) = Layout.SizeOf(item);
            if (Barrier.StopsPlayers(item))
            {
                BoxCollider wall = Add(item, Data.Solid.Whole(w, h, d), seeThrough).GetComponent<BoxCollider>();
                try
                {
                    wall.excludeLayers = ~players;
                    wall.layerOverridePriority = 1; // goes before what the other one says
                    if (wall.excludeLayers.value != ~players) _things++;
                }
                catch (Exception ex) { if (_things++ == 0) Core.Fail("An invisible wall stops things too: " + ex.Message); }
            }
            _walls++;
            if (indoors) foreach (SolidBox b in Data.Solid.InGhostsWay(item)) KeepOff(item, b);
        }

        /// <param name="indoors">Outside the ghost never walks.</param>
        /// <param name="keep">Leaves the game's own colliders: something is in it, or its doors have to open.</param>
        /// <param name="inDoorway">A low thing that would lock up a room.</param>
        /// <param name="rests">It stands on furniture.</param>
        /// <param name="places">Where things are in it that can be taken out; null when there are none.</param>
        public void Fit(GameObject copy, Asset asset, ItemData item, bool indoors, bool keep, bool inDoorway, bool rests, List<(float x, float y, float z)> places = null)
        {
            if (copy.GetComponent<Prop>() != null) return; // can be picked up
            if (Handling.Goes(item))
            {
                GoThrough(copy);
                _through++;
                return;
            }
            // Nobody worked out boxes for what is loose in the game; when it stays here, it is one.
            if (Handling.IsMadeFixed(item)) asset = asset with { Boxes = new[] { Data.Solid.Whole(asset.Width, asset.Height, asset.Depth) } };
            var size = new Vector3(asset.Width, asset.Height, asset.Depth) * item.Size;
            SolidBox[] boxes = asset.Boxes;
            // What can be used in the game (a lamp, a door, a drawer) is found by its colliders.
            keep |= copy.GetComponentInChildren<PhotonView>(true) != null || boxes == null && asset.Stands is Stands.Floor or Stands.Wall;

            if (inDoorway && !keep)
            {
                Clear(copy, false);
                _nothing++;
                return;
            }
            bool small = asset.Stands != Stands.Ceiling && Data.Solid.IsSmall(size.x, size.y, size.z);
            if (keep)
            {
                _own++;
                if (places?.Count > 0) Open(copy, asset, item, size, places, small);
                if (small) WalkPast(copy);
            }
            else if (asset.Stands == Stands.Ceiling) Clear(copy, false);
            else if (asset.Stands == Stands.Top)
            {
                Clear(copy, false);
                foreach (var (b, solid) in Data.Solid.Parts(item, asset, rests)) Add(item, b, solid ? Solid : Shelf);
                _boxed++;
            }
            else if (boxes.Length == 0)
            {
                Clear(copy, true); // a rug keeps its footsteps
                _nothing++;
            }
            else
            {
                Clear(copy, false);
                foreach (var (b, solid) in Data.Solid.Parts(item, asset, rests)) Add(item, b, solid ? Solid : Shelf);
                _boxed++;
            }

            if (small) _small++;
            if (!indoors) return;
            foreach (SolidBox b in Data.Solid.InGhostsWay(item)) KeepOff(item, b);
        }

        /// <summary>
        /// Nothing can be taken out of a block: a click stops at it, and the physics pushes loose things out of it. So a collider
        /// around one of the things goes, and sides, a back and shelves come for it. Doors and drawers that work keep theirs.
        /// </summary>
        private void Open(GameObject copy, Asset asset, ItemData item, Vector3 size, List<(float x, float y, float z)> places, bool small)
        {
            Physics.SyncTransforms(); // it was put in its place just now
            float floor = Layout.BaseOf(item.Floor);
            bool block = false;
            foreach (Collider hard in copy.GetComponentsInChildren<Collider>())
            {
                if (hard.isTrigger || !hard.enabled || hard.GetComponentInParent<PhotonObjectInteract>() != null) continue;
                if (!places.Exists(p => IsIn(hard, new Vector3(p.x, p.y + floor, p.z)))) continue;
                hard.enabled = false;
                block = true;
            }
            if (!block) return;
            _opened++;
            foreach (SolidBox b in Data.Solid.Hollow(item, places)) Add(item, Data.Solid.Grown(b, item.Size), small ? Shelf : LayerOf(asset, item, size, b.Y0 * item.Size));
        }

        private static bool IsIn(Collider hard, Vector3 place)
        {
            if (hard.TryCast<BoxCollider>() is { } box)
            {
                Vector3 off = box.transform.InverseTransformPoint(place) - box.center, half = box.size / 2f;
                return Mathf.Abs(off.x) < Mathf.Abs(half.x) && Mathf.Abs(off.y) < Mathf.Abs(half.y) && Mathf.Abs(off.z) < Mathf.Abs(half.z);
            }
            // The surface of a model has no inside, and the engine can't tell what is nearest on it.
            if (hard.TryCast<MeshCollider>() is { convex: false }) return false;
            return (hard.ClosestPoint(place) - place).sqrMagnitude < 0.000001f;
        }

        private static int LayerOf(Asset asset, ItemData item, Vector3 size, float from) =>
            item.Y + from > Data.Solid.OverHead || asset.Stands == Stands.Wall && Data.Solid.HugsWall(size.x, size.z) ? Shelf : Solid;

        /// <summary>
        /// What is small and works keeps its colliders, on a layer that stops loose things but not players. Equipment falls
        /// through that layer, so each collider says itself that it stops equipment. No layer does it all: on "Cabinets" (29)
        /// equipment is stopped too, but there the ghost doesn't find the things it can use.
        /// </summary>
        public static void WalkPast(GameObject copy)
        {
            const int props = 21; // as most small things in the houses
            const int equipment = 1 << 8;
            foreach (Collider hard in copy.GetComponentsInChildren<Collider>(true))
            {
                if (hard.isTrigger || !StopsPlayers(hard.gameObject.layer)) continue;
                hard.gameObject.layer = props;
                try
                {
                    hard.includeLayers = equipment;
                    hard.layerOverridePriority = 1; // goes before what the other one says
                    if (hard.includeLayers.value == equipment) _firm++; else _loose++;
                }
                catch (Exception ex) { if (_loose++ == 0) Core.Fail("Equipment falls through small things: " + ex.Message); }
            }
        }

        /// <summary>
        /// Everything goes through it. What works is found by its colliders when somebody clicks it, so those stay, on a layer the ghost
        /// sees through, and leave out all layers; those of decoration go.
        /// </summary>
        public static void GoThrough(GameObject copy)
        {
            const int props = 21;
            if (copy.GetComponentInChildren<PhotonView>(true) == null) { Clear(copy, false); return; }
            foreach (Collider hard in copy.GetComponentsInChildren<Collider>(true))
            {
                if (hard.isTrigger) continue;
                if (StopsPlayers(hard.gameObject.layer)) hard.gameObject.layer = props;
                hard.excludeLayers = ~0;
                hard.layerOverridePriority = 1; // goes before what the other one says
            }
        }

        private static bool StopsPlayers(int layer) => layer is 0 or 12 or 13 or 14 or 17 or 20 or 25 or 26 or 28;

        private static void Clear(GameObject copy, bool keepGround)
        {
            foreach (Collider hard in copy.GetComponentsInChildren<Collider>(true))
                if ((!keepGround || !Pieces.IsGround(hard.gameObject)) && !Pieces.IsRustle(hard)) Object.DestroyImmediate(hard);
        }

        private GameObject Add(ItemData item, SolidBox b, int layer)
        {
            b = Data.Solid.Mirrored(b, item);
            var box = new GameObject("Box of " + item.Asset) { layer = layer };
            box.transform.SetParent(State != null ? State : _house, false);
            box.transform.SetPositionAndRotation(new Vector3(item.X, item.Y + Layout.BaseOf(item.Floor), item.Z), Quaternion.Euler(0f, item.Angle, 0f));
            BoxCollider hard = box.AddComponent<BoxCollider>();
            hard.center = new Vector3(b.X0 + b.X1, b.Y0 + b.Y1, b.Z0 + b.Z1) / 2f;
            hard.size = new Vector3(b.X1 - b.X0, b.Y1 - b.Y0, b.Z1 - b.Z0);
            _boxes++;
            return box;
        }

        /// <summary>
        /// A box up to the ceiling, only while the walking area is made. A tabletop would be a floor too, on which the
        /// ghost can't get, but where the game could send it.
        /// </summary>
        private void KeepOff(ItemData item, SolidBox b)
        {
            b = b with { Y0 = 0f, Y1 = Layout.Height - 0.02f - item.Y };
            GameObject box = Add(item, b, Solid);
            // A bit into the floor, or the floor inside the box still counts.
            const float under = 0.1f;
            BoxCollider hard = box.GetComponent<BoxCollider>();
            if (State != null)
            {
                NavBuilder.Carve(box, hard.center, hard.size);
                Object.DestroyImmediate(hard);
                _boxes--;
                return;
            }
            NavBuilder.Close(box, hard.center + Vector3.down * (under / 2f), hard.size + Vector3.up * under);
            _forWalking.Add(box);
            _boxes--;
        }

        /// <summary>To be called when the walking area is done.</summary>
        public void Done()
        {
            foreach (GameObject box in _forWalking) Object.DestroyImmediate(box);
            Core.Log($"CHECK      simple boxes: {_boxed} pieces of furniture have {_boxes}, {_own} keep the game's own ({_opened} of them were one block and are open now, for what is in them), {_nothing} can be walked over, {_small} are small enough to walk past, {_walls} invisible walls; {_forWalking.Count} places the ghost walks around");
            if (_walls > 0) Core.Log($"CHECK {(_things == 0 ? "OK " : "BAD")} invisible walls: {_walls}, {_things} of them stop things too");
            if (_through > 0) Core.Log($"CHECK      things that can be walked through: {_through}");
            if (_firm + _loose > 0) Core.Log($"CHECK {(_loose == 0 ? "OK " : "BAD")} small things stop equipment: {_firm} colliders do, {_loose} don't");
            _forWalking.Clear();
        }
    }
}
