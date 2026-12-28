using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using MapMaker.Data;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// The colours that the maker of a map laid over things. The game's own materials are shared by everything that looks alike, so
    /// each gets a copy per colour, that all things with that colour share.
    /// </summary>
    internal static class Tints
    {
        private const int Fingerprints = 7, Transparent = 2500;
        // What the colour is called in the game's shaders. Those with more than one have a colour for each part of the thing.
        private static readonly string[] Names = { "_BaseColor", "_Base_Color_Tint", "_Color_Tint", "_Custom_Color", "_Tint", "_Color01", "_Color02", "_Color03", "_Color04" };
        private static readonly Dictionary<(int, string), Material> Made = new();
        private static readonly HashSet<string> Refused = new();

        /// <returns>The same material in that colour; the material itself when it has no colour to change.</returns>
        public static Material Of(Material original, string paint)
        {
            if (!Paints.TryRgb(paint, out byte r, out byte g, out byte b) || !Takes(original)) return original;
            var key = (original.GetInstanceID(), paint);
            if (Made.TryGetValue(key, out Material made) && made != null)
            {
                if (paint == Paints.Live) Colour(made, r, g, b); // it can still have the colour of the last time
                return made; // the engine may have cleaned up one that nothing had
            }
            // The same name: lamps, screens and floors are known by it.
            made = new Material(original) { name = original.name };
            Colour(made, r, g, b);
            return Made[key] = made;
        }

        private static void Colour(Material made, byte r, byte g, byte b)
        {
            foreach (string name in Names) if (made.HasProperty(name)) made.SetColor(name, new Color(r / 255f, g / 255f, b / 255f, made.GetColor(name).a));
        }

        private static readonly Dictionary<(int, float), Material> Bigger = new();

        /// <summary>
        /// Most painted walls and plain floors of the game don't look at the model: their shader lays the texture over the world, 0.1 * _Tiling
        /// times per metre. So those need a material of their own for another size; for all others the model does it (<see cref="Boxes"/>).
        /// </summary>
        public static Material Sized(Material original, float size)
        {
            if (size == 1f || original == null || !original.HasProperty("_Use_World_UVs") || original.GetFloat("_Use_World_UVs") < 0.5f || !original.HasProperty("_Tiling")) return original;
            var key = (original.GetInstanceID(), size);
            if (Bigger.TryGetValue(key, out Material made) && made != null) return made;
            made = new Material(original) { name = original.name };
            made.SetVector("_Tiling", original.GetVector("_Tiling") / size);
            return Bigger[key] = made;
        }

        private static int _live = -1;

        /// <summary>In every picture of the editor: what has the colour that is being mixed gets the one of now.</summary>
        public static void Follow()
        {
            if (Paints.LiveRgb == _live) return;
            _live = Paints.LiveRgb;
            foreach (var (key, made) in Made) if (key.Item2 == Paints.Live && made != null) Colour(made, (byte)(_live >> 16), (byte)(_live >> 8), (byte)_live);
        }

        /// <summary>From this many on, those that nothing in the map has any more go.</summary>
        private const int Many = 64;
        private static int _nextTidy = Many;

        /// <summary>After somebody tried a lot of colours. Only when everything that is shown has the colours of this map.</summary>
        public static void Tidy(MapData map)
        {
            if (Made.Count + Bigger.Count < _nextTidy) return;
            HashSet<float> sizes = OwnWalls.Sizes(map);
            foreach (var key in Bigger.Keys.Where(k => !sizes.Contains(k.Item2)).ToList())
            {
                Bigger.Remove(key, out Material old);
                if (old == null) continue;
                // With its copies in a colour.
                int id = old.GetInstanceID();
                foreach (var of in Made.Keys.Where(k => k.Item1 == id).ToList()) if (Made.Remove(of, out Material tinted) && tinted != null) Object.Destroy(tinted);
                Object.Destroy(old);
            }
            HashSet<string> used = OwnWalls.Colours(map);
            foreach (var key in Made.Keys.Where(k => !used.Contains(k.Item2)).ToList())
            {
                Made.Remove(key, out Material old);
                if (old != null) Object.Destroy(old);
            }
            _nextTidy = Math.Max(Many, 2 * (Made.Count + Bigger.Count)); // a map with that many colours isn't searched again at every change
        }

        private static bool Takes(Material material)
        {
            if (material == null) return false;
            foreach (string name in Names) if (material.HasProperty(name)) return material.GetColor(name).maxColorComponent < 2f; // more is the light of a screen
            return false;
        }

        /// <summary>Colours all of a thing, but its glass only when it is nothing else. Before it wakes up, as its scripts may keep a material.</summary>
        public static void Lay(GameObject thing, string paint)
        {
            if (paint == null) return;
            var parts = thing.GetComponentsInChildren<Renderer>(true).Where(l => l.gameObject.layer != Fingerprints && (l.TryCast<MeshRenderer>() != null || l.TryCast<SkinnedMeshRenderer>() != null)).ToList();
            bool solid = parts.Exists(l => l.enabled && l.sharedMaterials.Any(m => Takes(m) && m.renderQueue <= Transparent)), any = false;
            foreach (Renderer look in parts)
            {
                Material[] all = look.sharedMaterials;
                bool changed = false;
                for (int n = 0; n < all.Length; n++)
                {
                    if (!Takes(all[n]) || solid && all[n].renderQueue > Transparent) continue;
                    all[n] = Of(all[n], paint);
                    changed = true;
                }
                if (changed) look.sharedMaterials = all;
                any |= changed;
            }
            // What puts one of two materials on when it is switched.
            foreach (LightSwitch click in thing.GetComponentsInChildren<LightSwitch>(true)) (click.offMaterial, click.onMaterial) = (Of(click.offMaterial, paint), Of(click.onMaterial, paint));
            if (!any && Refused.Add(thing.name)) Core.Log($"CHECK BAD \"{thing.name}\" keeps its own colour: nothing on it has one that can be changed ({string.Join(", ", parts.SelectMany(l => l.sharedMaterials).Where(m => m != null && m.shader != null).Select(m => m.shader.name).Distinct())})");
        }

        /// <summary>At the end of building a match.</summary>
        public static void Report()
        {
            if (Made.Count + Refused.Count > 0) Core.Log($"CHECK {(Refused.Count == 0 ? "OK " : "BAD")} own colours: {Made.Count} materials, {Refused.Count} kind(s) of things keep their own");
        }

        /// <summary>Back in the menu, when nothing is there any more that has them.</summary>
        public static void Forget()
        {
            foreach (Material one in Made.Values) if (one != null) Object.Destroy(one);
            foreach (Material one in Bigger.Values) if (one != null) Object.Destroy(one);
            Made.Clear();
            Bigger.Clear();
            _nextTidy = Many;
            Refused.Clear();
        }
    }
}
