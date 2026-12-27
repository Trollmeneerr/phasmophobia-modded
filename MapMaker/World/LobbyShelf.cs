using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2Cpp;
using Il2CppPhoton.Pun;
using MapMaker.Data;
using MapMaker.Net;
using UnityEngine;
using UnityEngine.Rendering;

namespace MapMaker.World
{
    /// <summary>
    /// Gets furniture of other maps while the player is in the lobby, with <see cref="Packs"/>. The level it comes from is
    /// loaded next to the main menu, put to sleep, and unloaded right after its things are copied.
    /// </summary>
    internal sealed class LobbyShelf : IShelf
    {
        private static bool _loading; // a level may wake up next to the menu
        private static (AmbientMode mode, Color sky, Color equator, Color ground, bool fog, Color fogColour, float density, FogMode kind, Material box) _air;
        private static string _level; // that woke up last
        private MapData _map;
        private bool _wanted;
        private int _arrived, _percent;
        private static ThreadPriority _hurry;

        public void Begin(MapData map)
        {
            if (Packs.IsQuiet) Packs.Reset(); // what couldn't be found before may be tried again
            Packs.Lone = true;
            (_map, _wanted) = (map, true);
            if (!_loading)
            {
                _air = (RenderSettings.ambientMode, RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor, RenderSettings.fog, RenderSettings.fogColor, RenderSettings.fogDensity, RenderSettings.fogMode, RenderSettings.skybox);
            }
            Packs.Ready(map); // asks for what isn't there
            if (!_loading && !Packs.IsQuiet)
            {
                try { LobbyThings.Learn(); }
                catch (Exception ex) { Core.Fail("CHECK BAD the lobby's own things aren't watched: " + ex); }
            }
            if (!_loading && !Packs.IsQuiet)
            {
                // Behind the loading page the engine may use most of each picture for it.
                _hurry = Application.backgroundLoadingPriority;
                Application.backgroundLoadingPriority = ThreadPriority.High;
            }
            _loading = !Packs.IsQuiet;
            _arrived = -1;
        }

        public int Step(out List<string> missing)
        {
            missing = null;
            if (_loading && _arrived == Packs.Arrived) return _percent; // nothing came since the last picture
            _arrived = Packs.Arrived;
            bool ready = Packs.Ready(_map);
            var (all, settled, never) = Packs.CountOf(_map);
            if (!ready || _loading) return _percent = all == 0 ? 99 : Math.Min(99, 100 * settled / all);
            _wanted = false;
            missing = never;
            Core.Log($"CHECK {(never.Count == 0 ? "OK " : "BAD")} furniture for \"{_map.Name}\": {settled} kinds of other maps, {never.Count} missing{(never.Count == 0 ? "" : ": " + Packs.Some(never))}");
            return 100;
        }

        public void Stop()
        {
            if (!_wanted) return;
            _wanted = false;
            Packs.Unwant();
        }

        /// <summary>Every frame in the lobby, also after <see cref="Stop"/>: what the engine is loading has to finish and go.</summary>
        public void Frame()
        {
            if (!_loading) return;
            Packs.Update(!_wanted, _map);
            LobbyThings.Keep(_level);
            if (!Packs.IsQuiet) return;
            _loading = false;
            Application.backgroundLoadingPriority = _hurry;
            LobbyThings.Forget();
        }

        /// <returns>True when it was a level that is only here for its furniture.</returns>
        public static bool SceneLoaded(string name)
        {
            if (!_loading || !Packs.IsWakingUp(name) || !Packs.SceneLoaded(name)) return false;
            // The menu and other mods take these for a match that has begun.
            LevelController.field_Public_Static_LevelController_0 = null;
            GameController.field_Public_Static_GameController_0 = null;
            _level = name;
            LobbyThings.Keep(name);
            LobbyThings.Loud();
            return true;
        }

        /// <summary>The menu or a match has loaded, so every level that was next to the menu is gone.</summary>
        public static void Forget()
        {
            if (!_loading) return;
            _loading = false;
            Application.backgroundLoadingPriority = _hurry;
            LobbyThings.Forget();
            Packs.Reset();
        }

        /// <summary>The scripts of a level change the light and fog of the whole game as they wake up.</summary>
        public static void OwnAir()
        {
            if (!_loading) return;
            RenderSettings.ambientMode = _air.mode;
            (RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor) = (_air.sky, _air.equator, _air.ground);
            (RenderSettings.fog, RenderSettings.fogColor, RenderSettings.fogDensity, RenderSettings.fogMode) = (_air.fog, _air.fogColour, _air.density, _air.kind);
            RenderSettings.skybox = _air.box;
        }

        /// <summary>
        /// A level brings network IDs that the menu's own things have too, and the game destroys the older of two with the
        /// same one: the pins on the board. So its things don't get theirs; without one they can't send anything either.
        /// </summary>
        [HarmonyPatch(typeof(PhotonView), nameof(PhotonView.Awake))]
        private static class NoIds
        {
            private static bool Prefix(PhotonView __instance)
            {
                if (!_loading) return true;
                try { return !Packs.IsWakingUp(__instance.gameObject.scene.name); }
                catch (Exception) { return true; }
            }
        }
    }
}
