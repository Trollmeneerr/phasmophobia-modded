using System;
using System.Collections.Generic;
using MapMaker.Build;
using MapMaker.Data;
using MapMaker.Editor;
using MapMaker.Game;
using MapMaker.Net;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(MapMaker.Core), "Map Maker", MapMaker.Core.Version, "TheFridge")]
[assembly: MelonGame("Kinetic Games", "Phasmophobia")]

namespace MapMaker
{
    /// <summary>
    /// The Map Editor button on the main menu opens <see cref="World.EditorWorld"/>. Its Play button opens the singleplayer
    /// lobby; any map picked there loads the game's own Test_Level, and <see cref="MapBuilder"/> puts the custom map in it.
    /// </summary>
    public class Core : MelonMod
    {
        public const string Version = PackVersion.Number, ModId = "MapMaker";
        private Moment _check, _light, _watch, _compare, _loaded, _power;
        private int _loadedLeft;
        private int _checksLeft, _boardFaults;
        private static Moment _menuStep; // never: not in the main menu
        private static int _menuTries;
        private static string _ownMap;

        /// <summary>A contract is chosen in the custom map's lobby.</summary>
        public static bool Picked { get; private set; }

        /// <summary>The custom map that is played now. Never saved: after a restart the game always plays its normal maps.</summary>
        public static MapData Playing { get; private set; }

        /// <summary>Set when that map was agreed on in the lobby, alone or with others: the pin "Custom maps" leads to it.</summary>
        public static Agreement Together { get; private set; }

        public static void Log(string text) => ModLog.Msg(text);
        /// <summary>Unusual, but nothing stopped working.</summary>
        public static void Warn(string text) => ModLog.Warning(text);
        /// <summary>Something doesn't work: also written when the player has logging off.</summary>
        public static void Fail(string text) => ModLog.Error(text);

        public override void OnInitializeMelon()
        {
            ModLog.Start(LoggerInstance);
            ModTheme.Start(MelonLoader.Utils.MelonEnvironment.UserDataDirectory);
            StartMousePump();
            ModToggles.ModToggleHelper.Register(GpuOcclusion.ToggleId, GpuOcclusion.ToggleName, true, GpuOcclusion.Set);
            GpuOcclusion.Set(ModToggles.ModToggleHelper.IsEnabled(GpuOcclusion.ToggleId, true));
            ModToggles.ModToggleHelper.Register(ModId, "Map Maker", true, on =>
            {
                if (on) { WatchMenu(); return; }
                Lobby.Stop();
                SetPlaying(null);
                World.EditorWorld.Close();
                MenuEntry.Remove();
            });
        }

        /// <summary>For the whole game from the splash screen on, so it has its own switch in the Mod Manager.</summary>
        private static void StartMousePump()
        {
            try
            {
                ModToggles.ModToggleHelper.Register(MousePump.ToggleId, MousePump.ToggleName, true, MousePump.Set);
                ModMenuLink.RegisterSettings(ModId, () => new List<Dictionary<string, object>>
                {
                    MenuRow.Toggle("Smooth mouse", ModToggles.ModToggleHelper.IsEnabled(MousePump.ToggleId, true), on => ModToggles.ModToggleHelper.SetEnabled(MousePump.ToggleId, on),
                        "Against stutter with a very fast gaming mouse (up to 8000 Hz). Works in the whole game", true),
                    MenuRow.Toggle("Skip what is hidden", ModToggles.ModToggleHelper.IsEnabled(GpuOcclusion.ToggleId, true), on => ModToggles.ModToggleHelper.SetEnabled(GpuOcclusion.ToggleId, on),
                        "The graphics card doesn't draw what is behind walls. Only on custom maps. Switch it off when things flicker", true)
                });
                MousePump.Set(ModToggles.ModToggleHelper.IsEnabled(MousePump.ToggleId, true));
                if (MousePump.Start() is { } wrong) Fail("CHECK BAD the lag with a fast mouse isn't limited: " + wrong);
                else Log("CHECK OK  mouse messages are watched, the limit is " + (MousePump.Limit ? "on" : "off"));
            }
            catch (Exception ex) { Fail("CHECK BAD the lag with a fast mouse isn't limited: " + ex); }
        }

        /// <param name="map">Null: the game's own maps again.</param>
        public static void SetPlaying(MapData map)
        {
            if (map == null && Playing == null) return;
            Together = null;
            World.Packs.LeftOut.Clear();
            Playing = map;
            Picked = false;
            if (map != null) MapSwitch.Apply(); else MapSwitch.Restore();
        }

        /// <summary>On every PC, just before the match loads: this map, without what one of the players hasn't got.</summary>
        public static void PlayTogether(Agreement agreed)
        {
            SetPlaying(null);
            (Playing, Together) = (agreed.Pack.Map, agreed);
            World.Packs.LeftOut.UnionWith(agreed.LeaveOut);
        }

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            if (World.LobbyShelf.SceneLoaded(sceneName)) return;
            World.LobbyShelf.Forget();
            Lobby.Stir();
            if (World.EditorWorld.SceneLoaded(sceneName)) { _menuStep = default; return; }
            if (sceneName.StartsWith("Main", StringComparison.OrdinalIgnoreCase))
            {
                _check = _light = _watch = _compare = _loaded = _power = default;
                Board.MenuOpened();
                if (Together != null) SetPlaying(null);
                _ownMap = null;
                ErrorWatch.Stop();
                OtherLamps.Forget();
                Tints.Forget();
                StuckLamps.Forget();
                Build.TruckMap.Forget();
                Truck.Forget();
                MissedPower.Forget();
                GameAccess.ForgetEquipment();
                Occlusion.Stop();
                GpuOcclusion.Stop();
                ShadowPictures.Stop();
                Reflections.Forget();
                Moonlight.Forget();
                LightFix.Forget();
                Build.Rain.Forget();
                Build.BreakerLooks.Forget();
                if (Playing != null) MapSwitch.Apply(); // the menu may have loaded its maps again
                Picked = false;
                WatchMenu();
                return;
            }
            _menuStep = default;
            Lobby.Stop();
            _ownMap = "game's own map " + sceneName; // to compare with
            if (Playing == null) return;
            if (sceneName == MapBuilder.VariantScene)
            {
                NavBuilder.SwitchOffGameNavMesh(sceneName);
                _light = Moment.In(2f, 60); // the game itself first has to try, and fail
                return;
            }
            if (sceneName != MapBuilder.BaseScene) return;

            ErrorWatch.Start();
#if OFFLINE
            if (!GameAccess.IsSolo && (Together == null || !GameAccess.MayPlayTogether)) { Fail("CHECK BAD custom maps are only for playing alone; the game's own test level is left as it is."); return; }
#else
            if (!GameAccess.IsSolo && (Together == null || !GameAccess.MayPlayTogether)) { Fail("CHECK BAD with others, custom maps are only for the private server and from the pin on the board; the game's own test level is left as it is."); return; }
#endif
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                GpuOcclusion.Begin();
                MapBuilder.Build(sceneName, Playing);
                if (Together != null) { Board.HouseBuilt(Together, Cloner.Made); _compare = Moment.In(1f, 1); }
                Log($"Custom map built in {watch.ElapsedMilliseconds} ms");
                _check = _watch = Moment.In(12f, 60);
                _checksLeft = 6;
                _power = Moment.In(1f, 5); // after every Start, also that of the breaker
                (_loaded, _loadedLeft) = (Moment.In(8f, 60), 6);
                SelfCheck.Reset();
                HidingCheck.Reset();
            }
            catch (Exception ex) { Fail("Building the custom map went wrong: " + ex); }
        }

        private static void WatchMenu()
        {
            _menuStep = Moment.In(0f, 1);
            _menuTries = 15;
        }

        /// <summary>Once a second in the main menu: adds the button, and picks a contract in the custom map's lobby.</summary>
        private static void MenuStep()
        {
            _menuStep = Moment.In(1f, 1);
            if (_menuTries > 0 && ModToggles.ModToggleHelper.IsEnabled(ModId, true))
            {
                if (MenuEntry.Add()) _menuTries = 0;
                else if (--_menuTries == 0) Fail("The main menu wasn't found, so there is no Map Editor button.");
            }
            if (World.EditorWorld.TakePlay() is { } map)
            {
                SetPlaying(map);
                Lobby.Open();
            }
            EditorPlay.Step step = EditorPlay.Next(Playing != null, Together != null, GameAccess.IsSolo);
            if (step == EditorPlay.Step.Nothing) return;
            if (step == EditorPlay.Step.Cancel) { SetPlaying(null); Warn("The editor's Play button is for singleplayer; with others there is a pin on the board."); return; }
            // The game clears the choice once more while its menu is still coming up.
            if (!Picked || !Lobby.IsCalm) Picked = GameAccess.PickContract();
        }

        public override void OnGUI()
        {
            // The game also calls this for keys and the mouse, many times in one picture.
            if (Event.current.type != EventType.Repaint) return;
            using var _ = Smooth.Measure(Smooth.Part.Paint);
            try { World.EditorWorld.Draw(); }
            catch (Exception ex) { Fail("The map editor couldn't be drawn: " + ex); World.EditorWorld.Close("The map editor couldn't be drawn."); }
            if (Playing != null && Together == null && _menuStep.IsSet)
                EditorWindow.DrawNext(Lobby.Doing is { } doing ? $"Your map \"{Playing.Name}\": {doing}"
                    : GameAccess.InRoom ? $"Your map \"{Playing.Name}\" is played, whatever contract you choose." : $"Singleplayer plays your map \"{Playing.Name}\".");
            if (_menuStep.IsSet) Board.Draw();
            EditorWindow.DrawNotice();
            Smooth.Drawn();
        }

        public override void OnUpdate()
        {
            if (MousePump.Report() is { } mouse) Log("CHECK      " + mouse);
            try { Smooth.Update(World.EditorWorld.IsOpen ? "editor" : _menuStep.IsSet ? null : Playing != null ? "match" : _ownMap); }
            catch (Exception ex) { Smooth.Off = true; Fail("The mouse isn't measured any more: " + ex.Message); }
            using var _ = Smooth.Measure(Smooth.Part.Other);
            try { World.EditorWorld.Update(); }
            catch (Exception ex) { Fail("The map editor went wrong: " + ex); World.EditorWorld.Close("Something went wrong in the map editor."); }

            if (_menuStep.IsSet)
                try
                {
                    if (_menuStep.Passed) MenuStep();
                    if (Playing != null && Together == null && EditorWindow.CrossClicked) { Lobby.Stop(); SetPlaying(null); }
                    Lobby.Update();
                }
                catch (Exception ex) { _menuStep = default; Lobby.Stop(); Fail("The main menu part went wrong: " + ex); }

            if (_menuStep.IsSet && _boardFaults < 5)
                try { Board.Update(); }
                catch (Exception ex) { _boardFaults++; Fail("CHECK BAD the pin for custom maps: " + ex); }

            if (_compare.Passed)
                try { _compare = Board.Compare() ? Moment.In(1f, 1) : default; }
                catch (Exception ex) { _compare = default; Fail("Comparing the houses went wrong: " + ex); }

            if (_loaded.Passed)
                try
                {
                    var (done, who) = GameAccess.WhoHasLoaded();
                    _loaded = done || --_loadedLeft <= 0 ? default : Moment.In(10f);
                    Log((done ? "CHECK OK  everybody has loaded: " : "CHECK BAD the game still waits for a player: ") + who);
                }
                catch (Exception ex) { _loaded = default; Fail("Who has loaded isn't known: " + ex.Message); }

            if (_light.Passed)
            {
                _light = default;
                try { LightFix.Apply(); }
                catch (Exception ex) { Fail("The light couldn't be set: " + ex); }
            }

            if (_power.Passed)
            {
                _power = default;
                try { MissedPower.Give(); }
                catch (Exception ex) { Fail("CHECK BAD things that need the breaker stay without power until it is switched: " + ex); }
            }

            try { StuckLamps.Follow(); }
            catch (Exception ex) { StuckLamps.Forget(); Fail("Watching for lamps that stay on stopped: " + ex); }

            try { OtherLamps.Follow(); }
            catch (Exception ex) { OtherLamps.Forget(); Fail("The lamps of other maps stopped: " + ex); }

            if (_watch.Passed)
                try { _watch = Moment.In(0.25f, 1); SelfCheck.Watch(); }
                catch (Exception ex) { _watch = default; Fail("Watching the hunts went wrong: " + ex); }

            if (!_check.Passed) return;
            _check = --_checksLeft > 0 ? Moment.In(30f) : default;
            try { SelfCheck.Run(Playing == null ? 0 : System.Linq.Enumerable.Count(Data.Shape.Mains(Playing))); }
            catch (Exception ex) { Fail("The self-check went wrong: " + ex); }
            Build.TruckMap.Check();
            try { Truck.Check(Playing); }
            catch (Exception ex) { Fail("Checking the truck went wrong: " + ex); }
            try { HidingCheck.Run(); }
            catch (Exception ex) { Fail("Checking the hiding places went wrong: " + ex); }
        }

        public override void OnLateUpdate()
        {
            Smooth.ScriptsDone();
            using var _ = Smooth.Measure(Smooth.Part.Late);
            GpuOcclusion.Follow();
            ShadowPictures.Follow();
            try { Occlusion.Follow(); }
            catch (Exception ex) { Occlusion.GiveUp(); Fail("Everything is drawn again, also what can't be seen: " + ex); }
            try { LightFix.Follow(); }
            catch (Exception ex) { LightFix.Forget(); Fail("The light of the night stopped: " + ex); }
            try { Build.Rain.Follow(); }
            catch (Exception ex) { Build.Rain.Stop(); Fail("The rain is the game's own again: " + ex); }
            try { Moonlight.Follow(); }
            catch (Exception ex) { Moonlight.Forget(); Fail("The light by the windows stopped: " + ex); }
            try { Reflections.Follow(); }
            catch (Exception ex) { Reflections.Forget(); Fail("The reflections stopped: " + ex); }
        }

        public override void OnApplicationQuit() => MousePump.Stop();

        public override void OnDeinitializeMelon()
        {
            MousePump.Stop();
            MapSwitch.Restore();
        }
    }
}
