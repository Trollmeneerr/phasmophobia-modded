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
            if (paint == null || !Takes(original)) return original;
            var key = (original.GetInstanceID(), paint);
            if (Made.TryGetValue(key, out Material made) && made != null) return made; // the engine may have cleaned up one that nothing had
            // The same name: lamps, screens and floors are known by it.
            made = new Material(original) { name = original.name };
            var (_, _, r, g, b) = Paints.All.First(p => p.Id == paint);
            foreach (string name in Names) if (made.HasProperty(name)) made.SetColor(name, new Color(r / 255f, g / 255f, b / 255f, original.GetColor(name).a));
            return Made[key] = made;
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
            Made.Clear();
            Refused.Clear();
        }
    }
}
