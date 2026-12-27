using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Il2Cpp;
using MapMaker.Data;
using MapMaker.Game;
using UnityEngine;

namespace MapMaker.Build
{
    /// <summary>
    /// The fuse boxes of a match. There is one that works, and the game puts it at one of the map's places, the same for all
    /// players. A place with another look has that look hanging there, not shown; when the box comes to it, the look takes the
    /// place of what is seen of the box. Its scripts, sounds and network IDs stay.
    /// </summary>
    internal static class BreakerLooks
    {
        private sealed record Place(Vector3 At, BreakerStyle Style, GameObject Look, Vector3 Out);

        private static readonly List<Place> _places = new();
        private static Place _now;

        /// <summary>Before the game picks a place. Nothing changes on the box itself yet, as it still has to wake up.</summary>
        public static void Add(HouseParts parts, IReadOnlyList<WallPart> breakers)
        {
            Forget();
            var bare = new List<string>();
            foreach (WallPart part in breakers)
            {
                BreakerStyle style = BreakerStyles.Of(part);
                GameObject look = null;
                if (style != null)
                {
                    try { look = parts.BreakerLook(part, style); }
                    catch (Exception ex) { Core.Warn($"{style.Id}: {ex.Message}"); }
                    if (look == null) bare.Add(style.Id); else look.SetActive(false);
                }
                _places.Add(new Place(HouseParts.BreakerPlace(part), look == null ? null : style, look, HouseParts.BreakerOut(part)));
            }
            Core.Log($"CHECK {(bare.Count == 0 ? "OK " : "BAD")} fuse box: {breakers.Count} place(s), {_places.Count(p => p.Look != null)} with another look{(bare.Count == 0 ? "" : ", these stay the usual one: " + World.Packs.Some(bare))}");
        }

        public static void Forget() { _places.Clear(); _now = null; }

        /// <summary>The game has put the box at a place. Every player's own game does this, so all see the same.</summary>
        public static void Moved(FuseBox breaker)
        {
            if (_places.Count == 0 || breaker == null) return;
            Vector3 at = GameAccess.HolderOf(breaker).position;
            Place place = _places.OrderBy(p => (p.At - at).sqrMagnitude).First();
            if (place == _now) return;
            Place was = _now;
            _now = place;
            if (was?.Look != null) was.Look.SetActive(false);
            if (place.Look == null)
            {
                if (was?.Look != null) Core.Warn("CHECK BAD the fuse box went to a second place, and keeps the size of its first look");
                foreach (var (look, hard) in Seen(breaker)) Show(look, hard, true);
                return;
            }
            foreach (var (look, hard) in Seen(breaker)) Show(look, hard, false);
            place.Look.SetActive(true);
            Asset asset = place.Style.Asset;
            Transform handle = place.Style.Handle == null ? null : Level.Need(place.Look.transform, place.Style.Handle);
            Vector3 middle = place.Look.transform.position + Vector3.up * (asset.Height / 2f);
            GameAccess.DressBreaker(breaker, handle, place.Style.On, place.Style.Off, middle, place.Look.transform.rotation * new Vector3(asset.Width, asset.Height, asset.Depth), place.Out * (asset.Depth / 2f + 0.02f));
            Core.Log($"CHECK OK  the fuse box has the look \"{place.Style.Id}\"{(handle == null ? "" : ", with a handle that moves")}"); // not where: that would spoil the game
        }

        /// <summary>Its box, handle and little door. They are only not drawn, as the scripts on them have to stay awake.</summary>
        private static IEnumerable<(Renderer look, Collider hard)> Seen(FuseBox breaker)
        {
            foreach (string name in new[] { "Fuse_Box_Body", "Switch", "Fuse_box_Door" })
            {
                Transform part = breaker.transform.Find(name);
                if (part == null) { Core.Warn($"CHECK BAD the fuse box has no \"{name}\""); continue; }
                foreach (Renderer look in part.GetComponentsInChildren<Renderer>(true)) yield return (look, null);
                foreach (Collider hard in part.GetComponentsInChildren<Collider>(true)) yield return (null, hard);
            }
        }

        private static void Show(Renderer look, Collider hard, bool on)
        {
            if (look != null) look.forceRenderingOff = !on; // the game itself may switch "enabled"
            if (hard != null) hard.enabled = on;
        }

        /// <summary>The last thing the game does after it has moved the box: it tells it on which floor it is.</summary>
        [HarmonyPatch(typeof(FuseBox), nameof(FuseBox.SetFloorType))]
        private static class AfterTheMove
        {
            private static void Postfix(FuseBox __instance)
            {
                try { Moved(__instance); }
                catch (Exception ex) { Core.Fail("CHECK BAD the look of the fuse box: " + ex); }
            }
        }
    }
}
