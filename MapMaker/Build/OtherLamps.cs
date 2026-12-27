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
    /// Lamps of other maps. They lose their scripts like everything from elsewhere, and only keep their light. It does what
    /// the room's own ceiling lamp does, so the switch, the breaker and a flickering ghost work without the game knowing of them.
    /// </summary>
    internal static class OtherLamps
    {
        private const string Shine = "_EMISSION", ShineColour = "_EmissionColor", Mark = " (lit)";
        // A light without shadows shines through walls, so it may not reach far. Shadows of a lamp that shines all around cost six pictures.
        private const float FarWithout = 2.5f, FarWith = 8f, Small = 4f;
        // Six pictures for each, but of a small lamp there is little in them.
        private const int MostInRoom = 5, ShadowsInRoom = 2, ShadowsInHouse = 12;

        private sealed class Lamp { public Light Light; public float Full; public List<(Renderer look, Vector4 colour)> Glass; }
        private sealed class Group { public Light Leader; public float Full, Now = -1f; public List<Lamp> Lamps = new(); }

        private static readonly List<Group> Groups = new();
        private static MaterialPropertyBlock _dim;

        /// <summary>Before the scripts go: the light to keep, and glass that glows. Null when it isn't a lamp.</summary>
        public static Light Take(GameObject piece, Asset asset)
        {
            if (!Wiring.IsLamp(asset.Id)) return null;
            foreach (LightSource source in piece.GetComponentsInChildren<LightSource>(true))
            {
                Light light = source.lightSource;
                // It may point at something outside the copy, which is still the other map's own.
                if (light == null || !light.transform.IsChildOf(piece.transform) || light.type is not (LightType.Point or LightType.Spot) || light.intensity <= 0f) continue;
                if (source.allRends != null)
                    foreach (Renderer look in source.allRends)
                    {
                        if (look == null || !look.transform.IsChildOf(piece.transform)) continue;
                        Material[] all = look.sharedMaterials;
                        if (all.Length == 0 || all[0] == null || all[0].name.EndsWith(Mark) || !all[0].HasProperty(ShineColour)) continue;
                        var lit = new Material(all[0]) { name = all[0].name + Mark };
                        lit.EnableKeyword(Shine);
                        all[0] = lit;
                        look.sharedMaterials = all;
                    }
                light.gameObject.SetActive(true);
                light.enabled = true;
                light.shadows = LightShadows.None;
                return light;
            }
            return null;
        }

        /// <summary>In the editor they are always on.</summary>
        /// <param name="off">Only the glass glows, because the light comes from a lamp of the room.</param>
        public static void ShowIn(GameObject copy, Glow glow, bool off)
        {
            foreach (Light light in copy.GetComponentsInChildren<Light>(true))
            {
                light.range = Mathf.Min(light.range, FarWithout);
                Shines(light, glow);
                if (off) light.enabled = false;
            }
            if (glow == default) return;
            _dim ??= new MaterialPropertyBlock();
            foreach (Renderer look in copy.GetComponentsInChildren<Renderer>(true))
                if (look.sharedMaterial != null && look.sharedMaterial.name.EndsWith(Mark)) { _dim.SetVector(ShineColour, Shining(look.sharedMaterial.GetColor(ShineColour), glow)); look.SetPropertyBlock(_dim); }
        }

        /// <summary>A light in the colour and strength that was chosen. Once for each copy: it multiplies.</summary>
        public static void Shines(Light light, Glow glow)
        {
            light.intensity *= glow.Times;
            if (glow.Tint is { } tint) light.color = new Color(tint.R, tint.G, tint.B);
        }

        /// <summary>The glass in the colour and strength that was chosen.</summary>
        private static Vector4 Shining(Color own, Glow glow)
        {
            float most = Mathf.Max(own.r, Mathf.Max(own.g, own.b)) * glow.Times;
            return glow.Tint is { } t ? new Vector4(t.R * most, t.G * most, t.B * most, own.a) : new Vector4(own.r * glow.Times, own.g * glow.Times, own.b * glow.Times, own.a);
        }

        public static void Forget() => Groups.Clear();

        /// <summary>What is seen of a ceiling lamp, whose light comes from the game's own lamp in the same place.</summary>
        public static void Follows(LightSource leader, GameObject look, Glow glow)
        {
            if (leader == null || leader.lightSource == null) return;
            var group = new Group { Leader = leader.lightSource, Full = Mathf.Max(0.01f, leader.lightSource.intensity) };
            foreach (Light light in look.GetComponentsInChildren<Light>(true))
            {
                light.enabled = false;
                group.Lamps.Add(new Lamp { Glass = Glass(light, glow) });
            }
            if (group.Lamps.Count > 0) Groups.Add(group);
        }

        /// <summary>The lamps of one room, and the ceiling lamp they follow.</summary>
        /// <param name="free">How far a light at this place can shine before it is behind a wall.</param>
        /// <returns>How many give light. The rest only glows, or the game would get slow.</returns>
        public static int Join(LightSource leader, IEnumerable<(GameObject copy, Glow glow)> copies, Func<Vector3, float> free)
        {
            var lights = copies.SelectMany(c => c.copy.GetComponentsInChildren<Light>(true).Select(l => (light: l, c.glow))).OrderByDescending(l => l.light.range * l.light.intensity).ToList();
            if (lights.Count == 0 || leader == null || leader.lightSource == null) return 0;
            var group = new Group { Leader = leader.lightSource, Full = Mathf.Max(0.01f, leader.lightSource.intensity) };
            int shadows = 0, house = Groups.Sum(g => g.Lamps.Count(l => l.Light != null && l.Light.shadows != LightShadows.None));
            for (int n = 0; n < lights.Count; n++)
            {
                var (light, glow) = lights[n];
                float open = free(light.transform.position);
                bool large = light.range > Small && shadows == 0; // the others only light up what is near them
                float range = Mathf.Min(light.range, large ? FarWith : FarWithout);
                bool shadow = n < MostInRoom && range > open && shadows < ShadowsInRoom && house + shadows < ShadowsInHouse;
                bool shines = n < MostInRoom;
                if (shadow) { shadows++; Shadows.Give(light); }
                else (light.shadows, range) = (LightShadows.None, range > open ? Spill.Within(Mathf.Min(range, FarWithout), open) : range); // what ends before the wall can stay as it is
                light.range = range;
                light.enabled = false;
                if (glow.Tint is { } tint) light.color = new Color(tint.R, tint.G, tint.B);
                group.Lamps.Add(new Lamp { Light = shines ? light : null, Full = light.intensity * glow.Times, Glass = Glass(light, glow) });
            }
            Groups.Add(group);
            return Math.Min(lights.Count, MostInRoom);
        }

        private static List<(Renderer, Vector4)> Glass(Light light, Glow glow)
        {
            var glass = new List<(Renderer, Vector4)>();
            Transform piece = light.transform;
            while (piece.parent != null && piece.parent.name != House) piece = piece.parent;
            foreach (Renderer look in piece.GetComponentsInChildren<Renderer>(true))
                if (look.sharedMaterial != null && look.sharedMaterial.name.EndsWith(Mark)) glass.Add((look, Shining(look.sharedMaterial.GetColor(ShineColour), glow)));
            return glass;
        }

        public const string House = "MapMaker House";

        /// <summary>Each frame of a match.</summary>
        public static void Follow()
        {
            foreach (Group group in Groups)
            {
                if (group.Leader == null) continue; // the match is over
                float now = group.Leader.enabled && group.Leader.gameObject.activeInHierarchy ? Mathf.Clamp01(group.Leader.intensity / group.Full) : 0f;
                if (now == group.Now || Mathf.Abs(now - group.Now) < 0.02f && now is > 0f and < 1f) continue;
                group.Now = now;
                _dim ??= new MaterialPropertyBlock();
                foreach (Lamp lamp in group.Lamps)
                {
                    if (lamp.Light != null) { lamp.Light.enabled = now > 0f; lamp.Light.intensity = lamp.Full * now; }
                    foreach (var (look, colour) in lamp.Glass)
                    {
                        if (look == null) continue;
                        _dim.SetVector(ShineColour, colour * now);
                        look.SetPropertyBlock(_dim);
                    }
                }
            }
        }
    }
}
