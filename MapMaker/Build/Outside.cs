using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MapMaker.Data;
using MapMaker.World;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// Everything outside: the ground, what <see cref="Surroundings"/> puts around the house, the finishing of its outer walls
    /// and the roof. Like <see cref="LiveHouse"/> it only changes the difference, so the editor can show it all the time.
    /// What goes wrong here leaves the bare ground of before; it never stops the map.
    /// </summary>
    internal sealed class Outside
    {
        private const int FloorLayer = 12, WallLayer = 13;
        private const float Tall = 2.5f;

        private readonly HouseParts _parts;
        private readonly Transform _all, _near, _shell, _roof, _earth;
        private readonly List<GameObject> _bare = new();
        private string _dugAs;
        private readonly bool _play;
        private readonly List<GameObject> _tests = new();
        private readonly List<(Transform post, Vector3 place)> _lamps = new();
        private readonly List<(Light light, float full)> _shine = new();
        private readonly Dictionary<Placed, GameObject> _pieces = new();
        private readonly Dictionary<(Block, bool), GameObject> _blocks = new();
        private readonly HashSet<string> _cleaned = new();
        private readonly List<GameObject> _ground = new(), _roofs = new(), _finish = new();
        private string _groundAs = "", _roofAs = "", _finishAs = "";

        /// <param name="play">For a match: with boxes that players bump into.</param>
        public Outside(Level level, Transform root, HouseParts parts, bool play)
        {
            (_parts, _play) = (parts, play);
            Transform Part(string name) { var part = new GameObject(name).transform; part.SetParent(root, false); return part; }
            (_all, _near, _shell, _roof, _earth) = (Part("Surroundings"), Part("Surroundings close by"), Part("Shell"), Part("Roof"), Part("Earth"));
            // Grey test floors, their name boards and mats lie around the truck; lamp posts are used again.
            foreach (Transform t in level.TruckArea.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "FloorTypes_SFX" || t.name.StartsWith("Yoga Mat WIL") || t.name.StartsWith("Floor_Outside") && t.parent != null && t.parent.name == "_Structure") _tests.Add(t.gameObject);
                if (t.name.StartsWith("Lighthouse-Street-Lamp"))
                {
                    _lamps.Add((t, t.position));
                    foreach (Light light in t.GetComponentsInChildren<Light>(true)) _shine.Add((light, light.intensity));
                }
            }
        }

        /// <summary>For the editor: walls that are cut show no roof, and nothing tall in front of them.</summary>
        /// <param name="ground">Not while a basement is worked on: it would be above it.</param>
        /// <param name="trees">Also while the walls are cut: the player is working on the garden.</param>
        public void Show(bool ground, bool shell, bool roof, bool trees)
        {
            if (_all.gameObject.activeSelf != ground) _all.gameObject.SetActive(ground);
            if (_earth.gameObject.activeSelf != ground) _earth.gameObject.SetActive(ground);
            trees &= ground;
            if (_shell.gameObject.activeSelf != shell) _shell.gameObject.SetActive(shell);
            if (_near.gameObject.activeSelf != trees) _near.gameObject.SetActive(trees);
            if (_roof.gameObject.activeSelf != roof) _roof.gameObject.SetActive(roof);
        }

        /// <summary>Something wasn't here yet, so it is worth another try when more has come.</summary>
        public bool Waits { get; private set; }

        /// <summary>Street lamps that reach the house, and so have shadows.</summary>
        public int LampsByHouse { get; private set; }

        /// <summary>Makes it as the map says. Pieces that aren't here yet are asked for, and left out.</summary>
        public void Sync(MapData map)
        {
            Scenery made = null;
            int missing = 0;
            Waits = false;
            Earth(map);
            foreach (var (light, full) in _shine) if (light != null) light.intensity = full * RoomLight.Whole(map);
            try
            {
                made = Surroundings.Plan(map);
                missing = Pieces(made);
                Waits |= missing > 0;
                Ground(made, map);
                Lamps(made, map);
            }
            catch (Exception ex)
            {
                Core.Fail("CHECK BAD the surroundings can't be made, so the ground stays bare: " + ex);
                (made, Waits) = (null, true);
                try { Pieces(null); Ground(null, map); Lamps(null, map); }
                catch (Exception again) { Core.Fail("The bare ground isn't back: " + again.Message); }
            }
            try { Blocks(map, made); Roof(map); }
            catch (Exception ex) { Waits = true; Core.Fail("CHECK BAD the outside of the house isn't finished: " + ex); }
            Refinish(map);
            if (!_play) return;
            Outdoors.Fence(_all, map, made?.Yard ?? Layout.Ground);
            if (made != null)
            {
                foreach (SolidBox b in made.Boxes) Hard(b);
                Core.Log($"CHECK {(missing == 0 ? "OK " : "BAD")} surroundings \"{made.Theme.Name}\": {_pieces.Count} pieces, {missing} kinds missing, {_ground.Count} grounds, {made.Boxes.Count} solid, {Mathf.Min(_lamps.Count, made.Lamps.Count)} lamps lit, {LampsByHouse} of them near the house and with shadows");
            }
            if (map.Roof != null || map.Shell != null) Core.Log($"CHECK {(_roof.childCount > 0 || map.Roof == null ? "OK " : "BAD")} outside of the house: {_blocks.Count} parts, roof {map.Roof ?? "none"}");
        }

        // ── Surroundings ────────────────────────────────────────────────────────

        /// <returns>How many kinds aren't here.</returns>
        private int Pieces(Scenery made)
        {
            var wanted = made == null ? new HashSet<Placed>() : new HashSet<Placed>(made.Pieces);
            // When everything was moved the same pieces are needed somewhere else: that is much quicker than new copies.
            var spare = new Dictionary<(string, float, bool), Stack<Placed>>();
            foreach (Placed old in _pieces.Keys.Where(p => !wanted.Contains(p)).ToList())
            {
                if (!spare.TryGetValue((old.Asset, old.Size, old.Near), out var same)) spare[(old.Asset, old.Size, old.Near)] = same = new Stack<Placed>();
                same.Push(old);
            }
            var missing = new HashSet<string>();
            foreach (Placed p in wanted)
            {
                if (_pieces.ContainsKey(p) || missing.Contains(p.Asset)) continue;
                if (spare.TryGetValue((p.Asset, p.Size, p.Near), out var free) && free.Count > 0)
                {
                    Placed from = free.Pop();
                    GameObject moved = _pieces[from];
                    _pieces.Remove(from);
                    Quaternion turn = Quaternion.Euler(0f, p.Angle - from.Angle, 0f);
                    Transform at = moved.transform;
                    at.SetPositionAndRotation(new Vector3(p.X, p.Y, p.Z) + turn * (at.position - new Vector3(from.X, from.Y, from.Z)), turn * at.rotation);
                    _pieces[p] = moved;
                    continue;
                }
                Asset asset = Surroundings.Piece(p.Asset);
                GameObject piece = Packs.Get(asset);
                if (piece == null) { missing.Add(p.Asset); if (!_play) Packs.Want(asset); continue; }
                if (_cleaned.Add(p.Asset)) foreach (Collider hard in piece.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(hard);
                System.Numerics.Quaternion u = asset.Upright.Value;
                GameObject copy = _parts.Cloner.Place(piece, asset.Id, new Quaternion(u.X, u.Y, u.Z, u.W), new Vector3(asset.MidX + asset.Aside.X, asset.Bottom, asset.MidZ + asset.Aside.Y), new Vector3(p.X, p.Y, p.Z), p.Angle, p.Size);
                copy.transform.SetParent(p.Near && asset.Height > Tall ? _near : _all, true); // not in the house, where the ghost's floor is worked out
                if (!p.Near || p.Asset.EndsWith("-lamp")) NoShadow(copy); // a lamp post has its light inside
                _pieces[p] = copy;
            }
            foreach (Placed old in spare.Values.SelectMany(s => s)) { Object.Destroy(_pieces[old]); _pieces.Remove(old); }
            return missing.Count;
        }

        public static void NoShadow(GameObject piece)
        {
            foreach (Renderer look in piece.GetComponentsInChildren<Renderer>(true)) look.shadowCastingMode = ShadowCastingMode.Off;
        }

        private static Look Land(string id)
        {
            LookData data = Looks.Land(id);
            Material material = Packs.Get(data);
            return material == null ? null : new Look { Material = material, PerMetre = data.PerMetre, Tag = data.Tag, Layer = FloorLayer };
        }

        /// <summary>What carries the players: made again only when a basement or its stairs changed.</summary>
        private void Earth(MapData map)
        {
            string now = $"{string.Join(" ", Floors.Dug(map))}|{(map.Rooms.Exists(r => r.Floor < 0) ? string.Join(" ", map.Rooms.Where(r => r.Floor == 0).Select(Floors.AreaOf)) : "")}";
            if (now == _dugAs) return;
            var made = _parts.Ground(_earth, map); // first, so that there always is a ground
            foreach (GameObject old in _bare) Drop(old);
            _bare.Clear();
            _bare.AddRange(made);
            (_dugAs, _groundAs) = (now, "?"); // how it is shown has to be set again
        }

        /// <summary>One model for each kind of ground, with small squares near the house. The box under it carries the players.</summary>
        private void Ground(Scenery made, MapData map)
        {
            List<Area> holes = Stairs.HolesIn(map, 0);
            var looks = made == null ? new List<string>() : made.Ground.Select(g => g.Look).Distinct().ToList();
            bool here = looks.Count > 0;
            foreach (string id in looks) if (Packs.Get(Looks.Land(id)) == null) { here = false; Waits = true; if (!_play) Packs.Want(Looks.Land(id).Asset); }
            string now = here ? $"{made.Theme.Id} {made.Yard} {map.Outlook} {Shift.Of(map)} {TruckPlace.Of(map)} {string.Join(" ", made.Slabs)} {string.Join(" ", holes)}" : "";
            if (now == _groundAs && (now == "") == (_ground.Count == 0)) return;
            foreach (GameObject old in _ground) Drop(old);
            _ground.Clear();
            _groundAs = now;
            foreach (GameObject bare in _bare)
            {
                bare.GetComponent<MeshRenderer>().enabled = !here;
                bare.tag = here ? "Grass" : "Untagged";
            }
            foreach (GameObject test in _tests) if (test != null) test.SetActive(!here);
            if (!here) return;

            float[] xs = Lines(made.Yard.X0, made.Yard.X1, made.Ground[0].Area.X0, made.Ground[0].Area.X1, made.Ground.SelectMany(g => new[] { g.Area.X0, g.Area.X0 + 1f, g.Area.X1 - 1f, g.Area.X1 }).Concat(holes.SelectMany(h => new[] { h.X0, h.X1 })));
            float[] zs = Lines(made.Yard.Z0, made.Yard.Z1, made.Ground[0].Area.Z0, made.Ground[0].Area.Z1, holes.SelectMany(h => new[] { h.Z0, h.Z1 }));
            foreach (string id in looks)
            {
                var index = new Dictionary<(int, int), int>();
                var points = new List<Vector3>();
                var normals = new List<Vector3>();
                var uv = new List<Vector2>();
                var colours = new List<Color>();
                var triangles = new List<int>();
                bool road = id == made.Theme.Road;
                int Corner(int i, int j)
                {
                    if (index.TryGetValue((i, j), out int n)) return n;
                    float x = xs[i], z = zs[j];
                    points.Add(new Vector3(x, made.Height(x, z) + Surroundings.GroundTop, z));
                    normals.Add(new Vector3(made.Height(x - 1f, z) - made.Height(x + 1f, z), 2f, made.Height(x, z - 1f) - made.Height(x, z + 1f)).normalized);
                    uv.Add(new Vector2(x, z) * 0.5f);
                    var (r, g, b) = road ? made.RoadPaint(x, z) : made.Paint(x, z);
                    colours.Add(new Color(r, g, b, 1f));
                    return index[(i, j)] = points.Count - 1;
                }
                for (int i = 0; i + 1 < xs.Length; i++)
                    for (int j = 0; j + 1 < zs.Length; j++)
                    {
                        float x = (xs[i] + xs[i + 1]) / 2f, z = (zs[j] + zs[j + 1]) / 2f;
                        if (made.Ground.Last(g => Surroundings.Away(g.Area, x, z) <= 0f).Look != id || holes.Exists(h => x > h.X0 && x < h.X1 && z > h.Z0 && z < h.Z1)) continue;
                        int a = Corner(i, j), b = Corner(i, j + 1), c = Corner(i + 1, j + 1), d = Corner(i + 1, j);
                        triangles.AddRange(new[] { a, b, c, a, c, d });
                    }
                _ground.Add(Draw("Ground " + id, _all, points, normals, uv, colours, triangles, Land(id)));
            }
            foreach (Block b in made.Slabs)
            {
                Look look = Land(b.Look);
                GameObject slab = Boxes.Add(_all, "Slab", new Vector3(b.X0, b.Y0, b.Z0), new Vector3(b.X1, b.Y1, b.Z1), look);
                Mesh mesh = slab.GetComponent<MeshFilter>().sharedMesh;
                mesh.colors = new Il2CppStructArray<Color>(Enumerable.Repeat(new Color(0f, 0f, 0f, 1f), mesh.vertexCount).ToArray()); // only the first texture
                _ground.Add(slab);
            }
        }

        /// <summary>Every two metres near the house, and eight further away.</summary>
        private static float[] Lines(float from, float to, float first, float last, IEnumerable<float> also)
        {
            var lines = new List<float>(also.Where(v => v >= first && v <= last)) { first, last };
            for (float v = from - 16f; v <= to + 16f; v += 2f) lines.Add(v);
            for (float v = from - 24f; v > first; v -= 8f) lines.Add(v);
            for (float v = to + 24f; v < last; v += 8f) lines.Add(v);
            lines.Sort();
            var kept = new List<float> { lines[0] };
            foreach (float v in lines) if (v - kept[^1] > 0.01f) kept.Add(v);
            return kept.ToArray();
        }

        /// <summary>Test_Level's lamp posts give the light; where the surroundings have their own posts only their light is used.</summary>
        private void Lamps(Scenery made, MapData map)
        {
            LampsByHouse = 0;
            var (tx, tz) = TruckPlace.Of(map).At(-3f, 11.5f);
            var places = made == null ? new List<(float x, float z)>() : made.Lamps.OrderBy(l => Mathf.Abs(l.x - tx) + Mathf.Abs(l.z - tz)).ToList();
            bool own = made != null && made.Pieces.Any(p => p.Asset.EndsWith("-lamp"));
            for (int n = 0; n < _lamps.Count; n++)
            {
                var (post, place) = _lamps[n];
                if (post == null) continue;
                bool used = made == null || n < places.Count;
                post.gameObject.SetActive(used);
                post.position = made == null ? place : used ? new Vector3(places[n].x, place.y + Surroundings.GroundTop, places[n].z) : place;
                foreach (Renderer look in post.GetComponentsInChildren<Renderer>(true)) look.enabled = !own;
                NoShadow(post.gameObject); // the light is inside its own glass
                foreach (Light light in post.GetComponentsInChildren<Light>(true))
                {
                    // Strength 5, and as the game has them they shine through walls. Six pictures, so only by the house.
                    Vector3 at = light.transform.position;
                    bool near = used && Spill.FromRooms(map, at.x, at.y, at.z) < light.range;
                    if (near) Shadows.Give(light); else light.shadows = LightShadows.None;
                    if (near) LampsByHouse++;
                }
            }
        }

        private void Hard(SolidBox b)
        {
            var box = new GameObject("Outside box");
            box.transform.SetParent(_all, false);
            box.transform.position = new Vector3((b.X0 + b.X1) / 2f, (b.Y0 + b.Y1) / 2f, (b.Z0 + b.Z1) / 2f);
            box.AddComponent<BoxCollider>().size = new Vector3(b.X1 - b.X0, b.Y1 - b.Y0, b.Z1 - b.Z0);
        }

        // ── The house from outside ──────────────────────────────────────────────

        private void Blocks(MapData map, Scenery made)
        {
            var wanted = new HashSet<(Block, bool)>(Shell.Blocks(map).Select(b => (b, Looks.Of(b.Kind, b.Look) is var l && (l.Pack == "" || Packs.Get(l) != null))));
            foreach (var old in _blocks.Keys.Where(b => !wanted.Contains(b)).ToList()) { Drop(_blocks[old]); _blocks.Remove(old); }
            foreach (var key in wanted)
            {
                Waits |= !key.Item2;
                if (_blocks.ContainsKey(key)) continue;
                Block b = key.Item1;
                if (!key.Item2 && !_play) Packs.Want(Looks.Of(b.Kind, b.Look).Asset);
                _blocks[key] = _parts.Block(b.Y0 >= Layout.Height + Layout.BaseOf(b.Floor) ? _roof : _shell, b);
            }
        }

        private void Roof(MapData map)
        {
            Data.Roof roof = Data.Roof.Of(map);
            LookData tiles = Looks.Roof(Data.Roof.Parts(map.Roof).look);
            Material material = roof == null ? null : Packs.Get(tiles);
            if (roof != null && material == null && !_play) Packs.Want(tiles.Asset);
            LookData edge = Looks.Of(BlockKind.Wall, map.Shell ?? "offwhite");
            bool edgeHere = edge.Pack == "" || Packs.Get(edge) != null; // furniture that arrives doesn't change the roof
            if (roof != null) Waits |= material == null || !edgeHere;
            string now = roof == null ? "" : $"{map.Roof} {map.Shell} {map.ShellSize} {material != null} {edgeHere} {string.Join(" ", map.Rooms.Select(r => $"{r.X} {r.Z} {r.Width} {r.Depth} {r.Floor}"))}";
            if (now == _roofAs) return;
            _roofAs = "?"; // until it is finished: when it goes wrong, the next try makes it again
            foreach (GameObject old in _roofs) Drop(old);
            _roofs.Clear();
            if (roof == null) { _roofAs = now; return; }
            Look trim = _parts.LookOf(BlockKind.Wall, map.Shell ?? "offwhite", null, TextureSize.Of(map.ShellSize)), top = material == null ? _parts.LookOf(BlockKind.Floor, "concrete") : new Look { Material = material, PerMetre = tiles.PerMetre };
            var parts = new List<(string, Model, Look)> { ("Roof tiles", roof.Tiles, top), ("Roof edge", roof.Trim, trim), ("Gutters", roof.White, _parts.LookOf(BlockKind.Wall, "offwhite")) };
            if (roof.Chimney() is var (brick, cap)) parts.AddRange(new[] { ("Chimney", brick, _parts.LookOf(BlockKind.Wall, "brick")), ("Chimney cap", cap, _parts.LookOf(BlockKind.Floor, "concrete")) });
            foreach (var (name, model, look) in parts) if (model.Points.Count > 0) _roofs.Add(Draw(name, _roof, model, look));
            _roofAs = now;
        }

        /// <summary>Only the frames, corners and sills, when something about them changed.</summary>
        public void Refinish(MapData map)
        {
            string now = Facade.KeyOf(map);
            if (now == _finishAs) return;
            _finishAs = now; // what goes wrong isn't tried again until something changes
            try { Finish(map); }
            catch (Exception ex) { Core.Fail("CHECK BAD the windows and corners of the house have no frames outside: " + ex); }
        }

        private void Finish(MapData map)
        {
            foreach (GameObject old in _finish) Drop(old);
            _finish.Clear();
            if (Facade.Of(map) is { } made)
                foreach (var (name, model, look) in new[] { ("Frames and corners", made.White, _parts.LookOf(BlockKind.Wall, "offwhite")), ("Sills", made.Stone, _parts.LookOf(BlockKind.Floor, "concrete")) })
                    if (model.Points.Count > 0) _finish.Add(Draw(name, _shell, model, look));
        }

        // ── Helpers ─────────────────────────────────────────────────────────────

        internal static GameObject Draw(string name, Transform parent, Model model, Look look)
        {
            static Vector3 V(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
            return Draw(name, parent, model.Points.ConvertAll(V), model.Normals.ConvertAll(V), model.Texture.ConvertAll(t => new Vector2(t.X, t.Y) * (look.PerMetre / look.Size)), null, model.Triangles, new Look { Material = look.Material, Layer = WallLayer });
        }

        private static GameObject Draw(string name, Transform parent, List<Vector3> points, List<Vector3> normals, List<Vector2> uv, List<Color> colours, List<int> triangles, Look look)
        {
            var thing = new GameObject(name) { layer = look.Layer };
            thing.transform.SetParent(parent, false);
            var mesh = new Mesh { name = "MapMaker " + name };
            mesh.vertices = new Il2CppStructArray<Vector3>(points.ToArray());
            mesh.normals = new Il2CppStructArray<Vector3>(normals.ToArray());
            mesh.uv = new Il2CppStructArray<Vector2>(uv.ToArray());
            if (colours != null) mesh.colors = new Il2CppStructArray<Color>(colours.ToArray());
            mesh.triangles = new Il2CppStructArray<int>(triangles.ToArray());
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            thing.AddComponent<MeshFilter>().sharedMesh = mesh;
            thing.AddComponent<MeshRenderer>().sharedMaterial = look.Material;
            Game.LightFix.NotTheTrucks(thing);
            return thing;
        }

        /// <summary>With its model, which was made for it alone.</summary>
        private static void Drop(GameObject old)
        {
            Object.Destroy(old.GetComponent<MeshFilter>().sharedMesh);
            Object.Destroy(old);
        }
    }
}
