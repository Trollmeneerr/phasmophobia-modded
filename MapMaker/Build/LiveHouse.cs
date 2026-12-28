using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using MapMaker.Data;
using MapMaker.Editor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// The house in the editor. It compares what has to be seen with what is there, and only makes, moves or removes the
    /// difference; moving a sofa moves one object. Everything hangs on a holder whose own place is the thing's place.
    /// </summary>
    internal sealed class LiveHouse
    {
        private sealed class Held { public Thing Thing; public GameObject Holder; public Renderer[] Looks = Array.Empty<Renderer>(); public (Renderer look, int parts)[] Models = Array.Empty<(Renderer, int)>();
            /// <summary>What is still being fetched from another map; a box stands in its place.</summary>
            public Asset Waits; public Mesh Box; }

        private static readonly RoomData SomeRoom = new();
        private readonly Transform _parent;
        private readonly HouseParts _parts;
        private readonly Dictionary<Block, (GameObject box, Renderer look)> _blocks = new(), _spare = new();
        // The pieces of the same building that are seen when the camera looks another way, and those that still have to be made.
        private HashSet<Block> _otherWays = new();
        private readonly Queue<Block> _toMake = new();
        /// <summary>Some of those couldn't be made, as their look isn't here yet.</summary>
        public bool LooksMissed { get; private set; }
        private readonly Dictionary<Block, LookData> _bare = new(); // their look is still being fetched from another map
        private readonly Dictionary<(int id, int n), Held> _things = new();
        private readonly HashSet<string> _failed = new();
        private readonly List<string> _askew = new();
        private Material _see, _wall, _forPlayers, _forGhost;
        private readonly HashSet<string> _measured = new();

        public int Failed => _failed.Count;
        public int Count => _blocks.Count + _things.Count;
        /// <summary>Things of other maps whose model isn't where the catalogue says, and how many were measured.</summary>
        public (List<string> askew, int measured) Measured => (_askew, _measured.Count);

        public LiveHouse(Transform parent, HouseParts parts) => (_parent, _parts) = (parent, parts);

        /// <param name="seen">False for a ceiling lamp that gives light but isn't shown.</param>
        public void Sync(List<Block> blocks, List<Thing> things, Seen seen)
        {
            var wanted = new HashSet<Block>(blocks);
            foreach (Block old in _blocks.Keys.Where(b => !wanted.Contains(b) || _bare.TryGetValue(b, out LookData look) && World.Packs.Get(look) != null).ToList())
            {
                _blocks.Remove(old, out var made);
                bool bare = _bare.Remove(old);
                if (!bare && _otherWays.Contains(old)) { made.look.enabled = false; _spare[old] = made; }
                else Destroy(made.box);
                LooksMissed |= bare && !wanted.Contains(old); // turned away before its look came: made ahead when it has
            }
            foreach (Block b in wanted)
            {
                if (_blocks.ContainsKey(b)) continue;
                if (_spare.Remove(b, out var ready)) { ready.look.enabled = true; _blocks[b] = ready; continue; }
                _blocks[b] = Make(b);
                LookData look = Looks.Of(b.Kind, b.Look);
                if (look.Pack == "" || World.Packs.Get(look) != null) continue;
                _bare[b] = look;
                World.Packs.Want(look.Asset);
            }

            var keys = new HashSet<(int, int)>(things.Select(t => (t.Id, t.N)));
            foreach (var key in _things.Keys.Where(k => !keys.Contains(k)).ToList()) { Remove(_things[key]); _things.Remove(key); }
            foreach (Thing thing in things)
            {
                if (_things.TryGetValue((thing.Id, thing.N), out Held held) && (!held.Thing.SameObject(thing) || held.Waits != null && World.Packs.Get(held.Waits) != null)) { Remove(held); held = null; }
                bool fresh = held == null;
                if (fresh) _things[(thing.Id, thing.N)] = held = Make(thing);
                if (fresh || held.Thing != thing)
                {
                    held.Holder.transform.SetPositionAndRotation(new Vector3(thing.X, thing.Y, thing.Z), Quaternion.Euler(0f, thing.Turn, 0f));
                    held.Holder.transform.localScale = Vector3.one * thing.Size;
                    if (thing.Open != (!fresh && held.Thing.Open))
                    {
                        if (thing.Kind == ThingKind.Item) ShowInside(held, thing);
                        else Swing(held.Holder.transform, thing.Open, thing.Mirror);
                    }
                    held.Thing = thing;
                }
                ShowLamp(held, seen);
            }
        }

        public delegate bool Seen(in Thing thing);

        /// <summary>Another room was chosen: only its lamps are looked at, and nothing is made again.</summary>
        public void ShowLamps(Seen seen) { foreach (Held held in _things.Values) ShowLamp(held, seen); }

        /// <summary>Only what is drawn of a ceiling lamp comes and goes; its light stays on.</summary>
        private static void ShowLamp(Held held, Seen seen)
        {
            if (held.Thing.Kind != ThingKind.Lamp && (held.Thing.Kind != ThingKind.Item || !Wiring.IsCeilingLamp(held.Thing.Asset))) return;
            bool on = seen(held.Thing);
            foreach (Renderer look in held.Looks) if (look != null && look.enabled != on) look.enabled = on;
        }

        /// <summary>Hides the doors, drawers and lids of a cupboard, to see what is in it; or shows them again.</summary>
        private static void ShowInside(Held held, Thing thing)
        {
            if (held.Looks == null) return;
            Transform at = held.Holder.transform;
            foreach (Leaf one in Leaves.Shut(thing.Asset))
            {
                Leaf leaf = thing.Mirror ? one.Mirrored() : one;
                Transform part = LentLeaves.Find(at, leaf.Part, at.TransformPoint(new Vector3(leaf.Pivot.X, leaf.Pivot.Y, leaf.Pivot.Z)), 0.06f * Mathf.Max(1f, thing.Size));
                if (part == null) continue;
                foreach (Renderer look in held.Looks) if (look != null && look.transform.IsChildOf(part)) look.enabled = !thing.Open;
            }
        }

        private (GameObject, Renderer) Make(Block b)
        {
            GameObject box = _parts.Block(_parent, b);
            return (box, box.GetComponent<MeshRenderer>());
        }

        private static void Destroy(GameObject box)
        {
            Mesh own = box.GetComponent<MeshFilter>().sharedMesh;
            Object.Destroy(box);
            Object.Destroy(own);
        }

        /// <summary>
        /// Turning the camera cuts off other walls. Making those anew at every turn made the picture stop for a moment,
        /// so all pieces of the building stay, and only what is seen is drawn.
        /// </summary>
        public void Prepare(IEnumerable<Block> otherWays)
        {
            _otherWays = new HashSet<Block>(otherWays);
            foreach (Block old in _spare.Keys.Where(b => !_otherWays.Contains(b)).ToList()) { _spare.Remove(old, out var made); Destroy(made.box); }
            _toMake.Clear();
            LooksMissed = false;
            foreach (Block b in _otherWays) if (!_blocks.ContainsKey(b) && !_spare.ContainsKey(b)) _toMake.Enqueue(b);
        }

        /// <summary>Makes a few of those pieces in every picture, too few to notice.</summary>
        public void MakeSome()
        {
            if (_toMake.Count == 0) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (_toMake.Count > 0 && watch.Elapsed.TotalMilliseconds < 1.5)
            {
                Block b = _toMake.Dequeue();
                if (_blocks.ContainsKey(b) || _spare.ContainsKey(b)) continue;
                LookData look = Looks.Of(b.Kind, b.Look);
                if (look.Pack != "" && World.Packs.Get(look) == null) { LooksMissed = true; continue; } // comes later, with the look
                var made = Make(b);
                made.Item2.enabled = false;
                _spare[b] = made;
            }
        }

        private static void Remove(Held held)
        {
            if (held.Thing.Extra != null) HouseParts.DropModels(held.Holder);
            Object.Destroy(held.Holder);
            if (held.Box != null) Object.Destroy(held.Box);
        }

        /// <summary>The models of a part of the map, for its outline.</summary>
        public (Renderer look, int parts)[] ModelsOf(int id) =>
            _things.TryGetValue(id < 0 ? EditorSession.OwnOf(id) : (id, 0), out Held held) ? held.Models : Array.Empty<(Renderer, int)>();

        /// <summary>The same of a cursed item; -1: none.</summary>
        public (Renderer look, int parts)[] ModelsOfSpot(int n) => n >= 0 && _things.TryGetValue((EditorSession.SpotId, n), out Held held) ? held.Models : Array.Empty<(Renderer, int)>();

        /// <summary>How many parts of it can be drawn one by one; none for smoke, text and the like. The engine doesn't check this itself.</summary>
        private static int Parts(Renderer look)
        {
            Mesh model = look.TryCast<SkinnedMeshRenderer>() is { } skin ? skin.sharedMesh : look.TryCast<MeshRenderer>() != null ? look.GetComponent<MeshFilter>()?.sharedMesh : null;
            return model == null ? 0 : Math.Min(model.subMeshCount, look.sharedMaterials.Length);
        }

        /// <summary>At 0,0,0 and not turned; the holder does the rest.</summary>
        private Held Make(Thing thing)
        {
            var held = new Held { Holder = new GameObject($"{thing.Kind} {thing.Asset}") };
            held.Holder.transform.SetParent(_parent, false);
            string what = thing.Kind == ThingKind.Item ? $"\"{thing.Asset}\"" : thing.Kind == ThingKind.Cursed ? $"the cursed item \"{thing.Asset}\"" : $"a {thing.Kind}";
            try
            {
                if (thing.Asset == Catalog.Barrier)
                {
                    bool player = thing.Stops != Barrier.Ghost, ghost = thing.Stops != Barrier.Players;
                    Box(held, "Invisible wall", thing.Box.X, thing.Box.Y, thing.Box.Z, ref player && ghost ? ref _wall : ref player ? ref _forPlayers : ref _forGhost, player && ghost ? new Color(0.12f, 0.74f, 0.96f, 0.3f) : player ? new Color(0.29f, 0.87f, 0.5f, 0.3f) : new Color(0.66f, 0.5f, 1f, 0.3f));
                    return held;
                }
                if (thing.Asset == Catalog.Hideout) return held; // only lines on the floor, which the editor draws
                Asset asset = thing.Kind == ThingKind.Item ? Catalog.Get(thing.Asset) : null;
                // Another leaf, window, ceiling lamp or switch: the usual one is there until it has come.
                Asset other = thing.Kind == ThingKind.Door ? Doors.Get(thing.Asset) : thing.Kind == ThingKind.Window ? Windows.Get(thing.Asset).Asset : thing.Kind == ThingKind.Lamp ? Catalog.Get(thing.Asset) : thing.Kind == ThingKind.Switch ? SwitchStyles.Get(thing.Asset)?.Asset : thing.Kind == ThingKind.Breaker ? BreakerStyles.Get(thing.Asset)?.Asset : null;
                if (other != null && other.Pack != "" && World.Packs.Get(other) == null) { World.Packs.Want(other, true); held.Waits = other; }
                Asset curtain = Curtains.Get(thing.Curtain)?.Asset;
                if (curtain != null && World.Packs.Get(curtain) == null) { World.Packs.Want(curtain, true); held.Waits ??= curtain; }
                if (asset != null && asset.Pack != "" && World.Packs.Get(asset) == null)
                {
                    World.Packs.Want(asset, true);
                    held.Waits = asset;
                    Box(held, "Not here yet", asset.Width, asset.Height, asset.Depth, ref _see, new Color(0.45f, 0.65f, 0.95f, 0.45f));
                    return held;
                }
                RoomData low = thing.Low ? SomeRoom : null, high = thing.High ? SomeRoom : null;
                var part = new WallPart { AlongZ = thing.AlongZ, Flip = thing.Flip, Mirror = thing.Mirror, Style = thing.Kind is ThingKind.Window or ThingKind.Door or ThingKind.Breaker ? thing.Asset : null, Kind = thing.Kind switch { ThingKind.Window => WallKind.Window, ThingKind.Breaker => WallKind.Breaker, _ => WallKind.Door }, Tint = thing.Tint, Curtain = thing.Curtain, CurtainOut = thing.CurtainOut };
                if (thing.Kind == ThingKind.Window) (part.Width, part.Height, part.Sill, part.Roll, part.Back) = (thing.Box.X, thing.Box.Y, thing.Box.Z, thing.Roll, thing.Back);
                GameObject shade = null;
                GameObject copy = thing.Kind switch
                {
                    ThingKind.Item when thing.Extra != null => StairsOf(thing),
                    ThingKind.Item => _parts.Item(new ItemData { Asset = thing.Asset, Mirror = thing.Mirror, Tint = thing.Tint }),
                    ThingKind.Door => _parts.Door(part, low, high),
                    ThingKind.Window => _parts.Window(part, low, high),
                    ThingKind.Closet => _parts.Closet(part, high),
                    ThingKind.Breaker => _parts.Breaker(part),
                    ThingKind.Switch => _parts.Switch(Vector3.zero, 0f, thing.Asset),
                    ThingKind.Cursed => _parts.Cursed(thing.Asset),
                    _ => Lamp(thing, held.Waits == null ? thing.Asset : "", out shade)
                };
                if (copy == null) throw new InvalidOperationException("it isn't in this version of the game");
                copy.transform.SetParent(held.Holder.transform, true);
                if (shade != null) shade.transform.SetParent(held.Holder.transform, true);
                if (thing.Kind == ThingKind.Lamp) TurnOn(copy);
                else if (asset != null && _parts.IsPiece(asset))
                {
                    bool hangs = Wiring.IsCeilingLamp(asset.Id);
                    OtherLamps.ShowIn(copy, thing.Glow, hangs);
                    if (hangs)
                    {
                        // Its light is that of the room's own lamps, as in a match.
                        GameObject light = _parts.Lamp(new Vector3(0f, asset.Height, 0f), 4.5f, 4.5f, thing.Glow);
                        HouseParts.OnlyLight(light, copy);
                        light.transform.SetParent(held.Holder.transform, true);
                        TurnOn(light);
                    }
                }
                // The best model at any distance: from above small things would disappear.
                var coarse = new HashSet<int>();
                foreach (LODGroup group in copy.GetComponentsInChildren<LODGroup>(true))
                {
                    group.ForceLOD(0);
                    var levels = group.GetLODs();
                    var best = new HashSet<int>();
                    for (int n = 0; n < levels.Length; n++)
                        if (levels[n].renderers is { } looks) foreach (Renderer look in looks)
                        {
                            if (look == null) continue;
                            if (n == 0) best.Add(look.GetInstanceID()); else if (!best.Contains(look.GetInstanceID())) coarse.Add(look.GetInstanceID());
                        }
                }
                held.Looks = (shade != null ? shade : copy).GetComponentsInChildren<Renderer>(false).Where(r => r.enabled && !coarse.Contains(r.GetInstanceID())).ToArray();
                held.Models = held.Looks.Select(r => (look: r, parts: Parts(r))).Where(l => l.parts > 0).ToArray();
                if (asset != null && _parts.IsPiece(asset)) Measure(held, asset);
            }
            catch (Exception ex) { if (_failed.Add(what)) Core.Fail($"CHECK BAD {what} can't be shown: {ex.Message}"); }
            return held;
        }

        /// <summary>They are made as they are turned in the world, and the holder turns them once more.</summary>
        private GameObject StairsOf(Thing thing)
        {
            GameObject stairs = _parts.Stairs(_parent, new ItemData { Asset = thing.Asset, Angle = thing.Turn, Mirror = thing.Mirror, Tint = thing.Tint }, thing.Extra);
            stairs.transform.rotation = Quaternion.Euler(0f, -thing.Turn, 0f);
            return stairs;
        }

        /// <summary>One of a room's own lamps, hanging from 0,0,0.</summary>
        private GameObject Lamp(Thing thing, string style, out GameObject look)
        {
            (GameObject lamp, look) = _parts.Lamp(Vector3.zero, 4.5f, 4.5f, thing.Glow, style);
            if (look == null) return lamp;
            look.transform.position += Vector3.down * Catalog.Get(style).Height; // it was put on the floor, as nothing goes below that
            OtherLamps.ShowIn(look, thing.Glow, true);
            return lamp;
        }

        private static void TurnOn(GameObject lamp)
        {
            foreach (Light light in lamp.GetComponentsInChildren<Light>(true)) { light.enabled = true; light.gameObject.SetActive(true); }
        }

        /// <summary>As big as the thing will be.</summary>
        private static void Box(Held held, string name, float width, float height, float depth, ref Material see, Color color)
        {
            if (see == null) see = World.Outline.Flat(color, true);
            if (see != null) see.SetInt("_ZTest", 4); // behind a wall it isn't seen
            float w = Mathf.Max(0.02f, width) / 2f, h = Mathf.Max(0.02f, height), d = Mathf.Max(0.02f, depth) / 2f;
            GameObject box = Boxes.Add(held.Holder.transform, name, new Vector3(-w, 0f, -d), new Vector3(w, h, d), new Look { Material = see });
            Renderer look = box.GetComponent<Renderer>();
            held.Box = box.GetComponent<MeshFilter>().sharedMesh;
            held.Looks = new[] { look };
            held.Models = new[] { (look, 1) };
        }

        /// <summary>
        /// The only check of the catalogue's angles and places against the real game: the model must stand on the floor, around the middle.
        /// Turned models have loose boxes around them, so only clear faults count.
        /// </summary>
        private void Measure(Held held, Asset asset)
        {
            if (asset.Niche || asset.Aside != default) return; // its size counts the empty place to hide too
            var solid = held.Looks.Where(l => l.TryCast<MeshRenderer>() != null).ToList();
            if (solid.Count == 0 || held.Looks.Length != solid.Count || !_measured.Add(asset.Id)) return;
            Bounds around = solid[0].bounds;
            foreach (Renderer look in solid) around.Encapsulate(look.bounds);
            float slack = 0.08f + 0.25f * Mathf.Max(asset.Width, Mathf.Max(asset.Height, asset.Depth));
            float off = Mathf.Max(Mathf.Abs(around.center.x), Mathf.Max(Mathf.Abs(around.center.y - asset.Height / 2f), Mathf.Abs(around.center.z)));
            if (off > slack || around.size.x < asset.Width * 0.7f - 0.05f || around.size.y < asset.Height * 0.7f - 0.05f || around.size.z < asset.Depth * 0.7f - 0.05f)
                _askew.Add($"{asset.Id} ({off:0.00} m off, {around.size.x:0.00}x{around.size.y:0.00}x{around.size.z:0.00} instead of {asset.Width:0.00}x{asset.Height:0.00}x{asset.Depth:0.00})");
        }

        /// <summary>The editor closes.</summary>
        public void Dispose() { foreach (Material own in new[] { _see, _wall, _forPlayers, _forGhost }) if (own != null) Object.Destroy(own); }

        private const string LeftOfTwo = "Door_Kitchen.2";

        /// <summary>The leaves turn around their own hinge, to where they stand open in a match: Tools/HOW-DOORS.md</summary>
        private static void Swing(Transform door, bool open, bool mirrored)
        {
            foreach (Transform t in door.GetComponentsInChildren<Transform>(true))
                if (t.parent != null && t.parent.name == "Mesh Manager" && t.name is "Hinges" or "Left Door" or "Right Door" or "Door_Kitchen.1" or LeftOfTwo)
                {
                    float by = (open ? 85f : -85f) * (t.name is "Left Door" or LeftOfTwo ? 1f : -1f);
                    if (Mathf.Abs(t.parent.up.y) < 0.5f) t.Rotate(Vector3.up, by, Space.Self); // a garage door lies on its side
                    else t.Rotate(Vector3.up, mirrored ? -by : by, Space.World);
                }
        }
    }
}
