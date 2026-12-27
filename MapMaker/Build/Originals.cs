using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using MapMaker.Data;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>Finds the objects of the catalogue in a scene, by name and place. Also what is switched off, and what left its parent when the scene woke up.</summary>
    internal sealed class Originals
    {
        private readonly Dictionary<string, List<Transform>> _named = new(StringComparer.Ordinal);

        private IEnumerator<bool> _search; // null when all names are known

        /// <param name="wanted">Only things with the name of one of these are remembered.</param>
        /// <param name="later">Don't look now: <see cref="Search"/> does it in small steps.</param>
        public Originals(IEnumerable<GameObject> roots, IEnumerable<Asset> wanted, bool later = false)
        {
            foreach (Asset asset in wanted) _named.TryAdd(PieceSearch.NameOf(asset.Path), new List<Transform>());
            if (_named.Count > 0) _search = Steps(roots);
            if (!later) Search(null, 0);
        }

        /// <summary>Reads the names of thousands of objects, until the time is up.</summary>
        /// <returns>True when all are read; before that, nothing may be looked for.</returns>
        public bool Search(System.Diagnostics.Stopwatch watch, int milliseconds)
        {
            while (_search != null)
            {
                if (!_search.MoveNext()) _search = null;
                else if (watch != null && watch.ElapsedMilliseconds >= milliseconds) return false;
            }
            return true;
        }

        private IEnumerator<bool> Steps(IEnumerable<GameObject> roots)
        {
            int read = 0;
            foreach (GameObject root in roots)
            {
                if (root == null) continue;
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t != null && _named.TryGetValue(PieceSearch.NameOf(t.name), out var list)) list.Add(t);
                    if (++read % 64 == 0) yield return true;
                }
            }
        }

        /// <param name="away">How far it is from its place in the game's file.</param>
        /// <returns>Null when there is nothing with that name.</returns>
        public Transform Find(Asset asset, out float away)
        {
            away = 0f;
            if (!_named.TryGetValue(PieceSearch.NameOf(asset.Path), out var list)) return null;
            list.RemoveAll(t => t == null);
            var found = list.ConvertAll(t =>
            {
                Vector3 at = t.position;
                Transform parent = t.parent;
                return new PieceSearch.Candidate(new System.Numerics.Vector3(at.x, at.y, at.z), parent == null ? null : PieceSearch.NameOf(parent.name));
            });
            (int index, away) = PieceSearch.Best(found, asset.Path, asset.Place);
            return index < 0 ? null : list[index];
        }
    }

    /// <summary>
    /// Makes a copy that hasn't woken up ready for another map. Simple things that can be picked up stay as they are: in
    /// all maps, nothing in them points at anything outside themselves. Everything else becomes decoration: what can be
    /// seen and bumped into, without the scripts, which belong to their own map's doors, switches and rooms.
    /// </summary>
    internal static class Pieces
    {
        private static readonly HashSet<string> SimpleScripts = new() { "PhotonView", "PhotonTransformView", "Prop", "VRGrabbable", "PhotonObjectInteract", "ChildPhotonInteract", "DisallowSmallMeshCulling" };
        private static readonly HashSet<string> Grounds = new() { "Carpet", "Wood", "Stairs", "Concrete", "Grass", "Snow", "Wet", "Metal", "OldWood", "Gravel", "Vinyl", "Heavyconcrete" };
        // The game's layers. What is on the others (fingerprints, EMF, noise, buttons) is neither seen nor bumped into.
        private const int Default = 0, Item = 8, Floor = 12, Wall = 13, Door = 14, NoNavigation = 20, Props = 21, StaticLights = 25, InvisibleWalls = 26, StaticProps = 28, Cabinets = 29, SightBlocker = 30;

        /// <summary>It gives the floor its footsteps.</summary>
        public static bool IsGround(GameObject part) => Grounds.Contains(part.tag);

        /// <summary>Plants and curtains rustle when a player walks into them, and the ghost hears that. Nothing in it points outside the piece.</summary>
        public static bool IsRustle(Collider area) => area.isTrigger && (area.GetComponent<NoiseTrigger>() != null || area.GetComponent<Noise>() != null);

        /// <summary>The scripts and sound sources for that.</summary>
        private static HashSet<IntPtr> Rustles(GameObject copy)
        {
            var kept = new HashSet<IntPtr>();
            foreach (NoiseTrigger trigger in copy.GetComponentsInChildren<NoiseTrigger>(true))
            {
                Noise noise = trigger.noise;
                AudioSource source = noise == null ? null : noise.GetComponent<AudioSource>();
                if (source == null || !noise.transform.IsChildOf(copy.transform)) continue;
                kept.Add(trigger.Pointer);
                kept.Add(noise.Pointer);
                kept.Add(source.Pointer);
            }
            return kept;
        }

        /// <returns>True when it can still be picked up.</returns>
        public static bool Prepare(GameObject copy, Asset asset)
        {
            foreach (Renderer look in copy.GetComponentsInChildren<Renderer>(true)) look.lightmapIndex = -1; // baked light of its old place
            if (asset.Hides && HidingPlaces.IsWhole(copy)) return false; // keeps its scripts, doors and blocked version
            if (asset.Loose && IsSimple(copy)) return true;
            if (Works.Get(asset.Id) != null)
            {
                Trim(copy);
                return asset.Loose;
            }
            Light lamp = null;
            try { lamp = OtherLamps.Take(copy, asset); }
            catch (Exception ex) { Core.Fail($"\"{asset.Id}\" gives no light: {ex.Message}"); }
            Decorate(copy, lamp);
            return false;
        }

        /// <summary>It keeps working: only what belongs to its own map goes.</summary>
        private static void Trim(GameObject copy)
        {
            for (int round = 0; round < 3; round++)
            {
                var gone = new List<Component>();
                foreach (MonoBehaviour script in copy.GetComponentsInChildren<MonoBehaviour>(true))
                    if (script != null && !Works.Scripts.Contains(script.GetIl2CppType().Name)) gone.Add(script);
                if (gone.Count == 0) break;
                for (int n = gone.Count - 1; n >= 0; n--) if (gone[n] != null) Object.DestroyImmediate(gone[n]);
            }
            foreach (NavMeshObstacle hole in copy.GetComponentsInChildren<NavMeshObstacle>(true)) Object.DestroyImmediate(hole); // the ghost has its own boxes
            foreach (OcclusionPortal portal in copy.GetComponentsInChildren<OcclusionPortal>(true)) Object.DestroyImmediate(portal);
        }

        private static bool IsSimple(GameObject copy)
        {
            int props = 0, views = 0;
            foreach (Component part in copy.GetComponentsInChildren<Component>(true))
            {
                if (part == null) return false; // a script this version of the game doesn't have
                if (IsLook(part) || part.TryCast<Rigidbody>() != null) continue;
                if (part.TryCast<MonoBehaviour>() == null) return false;
                string script = part.GetIl2CppType().Name;
                if (!SimpleScripts.Contains(script)) return false;
                if (script == "Prop") { if (part.transform != copy.transform) return false; props++; }
                if (script == "PhotonView") views++;
            }
            return props == 1 && views == 1;
        }

        private static bool IsLook(Component part) =>
            part.TryCast<Transform>() != null || part.TryCast<MeshFilter>() != null || part.TryCast<MeshRenderer>() != null || part.TryCast<SkinnedMeshRenderer>() != null
            || part.TryCast<LODGroup>() != null || part.TryCast<Collider>() != null;

        /// <param name="lamp">The only light that stays.</param>
        public static void Decorate(GameObject copy, Light lamp = null)
        {
            HashSet<IntPtr> rustles = Rustles(copy);
            // Scripts first, as they need the other parts; and a few rounds, as they also need each other.
            for (int round = 0; round < 4; round++)
            {
                var scripts = new List<Component>();
                var others = new List<Component>();
                foreach (Component part in copy.GetComponentsInChildren<Component>(true))
                {
                    if (part == null || IsLook(part) || rustles.Contains(part.Pointer) || lamp != null && part.Pointer == lamp.Pointer) continue;
                    if (part.TryCast<MonoBehaviour>() != null) scripts.Add(part);
                    else if (part.TryCast<ParticleSystemRenderer>() == null) others.Add(part); // that one goes with its particle system
                }
                if (scripts.Count + others.Count == 0) break;
                foreach (var list in new[] { scripts, others })
                    for (int n = list.Count - 1; n >= 0; n--) if (list[n] != null) Object.DestroyImmediate(list[n]);
            }
            foreach (Collider hard in copy.GetComponentsInChildren<Collider>(true))
                if (!IsRustle(hard) && (hard.isTrigger || !hard.enabled || LayerFor(hard.gameObject.layer) < 0)) Object.DestroyImmediate(hard);
            foreach (Renderer look in copy.GetComponentsInChildren<Renderer>(true))
                if (LayerFor(look.gameObject.layer) < 0) look.enabled = false;
            foreach (Transform t in copy.GetComponentsInChildren<Transform>(true))
            {
                GameObject one = t.gameObject;
                if (one.GetComponent<Noise>() != null) continue; // the ghost listens on its layer
                int layer = LayerFor(one.layer);
                one.layer = layer < 0 ? Props : layer;
                // The tag "Item" or "Door" makes the game look for a script that isn't there any more.
                if (!Grounds.Contains(one.tag)) one.tag = "Untagged";
            }
        }

        /// <summary>The layer as it is in the piece's own map, so that players, the ghost and its sight treat it the same; -1 for what isn't part of the furniture.</summary>
        private static int LayerFor(int layer) => layer switch
        {
            Default or Floor or Wall or NoNavigation or Props or StaticLights or InvisibleWalls or StaticProps or Cabinets or SightBlocker => layer,
            Item => Props,
            Door => StaticProps, // a cupboard's door: stops players, and the ghost walks past it, as in the game
            _ => -1
        };
    }
}
