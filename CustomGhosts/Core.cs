using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Il2Cpp;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(CustomGhosts.Core), "Custom Ghosts", CustomGhosts.Core.Version, "TheFridge")]
[assembly: MelonGame("Kinetic Games", "Phasmophobia")]
[assembly: HarmonyDontPatchAll] // Core.PatchAll does it, so one hook that fails doesn't stop the whole mod

namespace CustomGhosts
{
    /// <summary>
    /// Adds ghost types to the game (GhostTypes.All): Hundun, Jibakurei, Dybbuk and any others listed there. They work like the game's own: drawn as
    /// a contract's ghost, found with their own evidence, picked in the journal and shown at the end. Everyone in the
    /// lobby needs this mod.
    /// </summary>
    public class Core : MelonMod
    {
        public const string Version = PackVersion.Number, ModId = "CustomGhosts", ModName = "Custom Ghosts";

        public static bool Enabled { get; private set; } = true;
        private float _nextJournalCheck;

        public static void Log(string text) => ModLog.Msg(text);
        /// <summary>Unusual, but everything still works.</summary>
        public static void Warn(string text) => ModLog.Warning(text);
        /// <summary>Something doesn't work: also written when the player has logging off.</summary>
        public static void Fail(string text) => ModLog.Error(text);

        private static readonly HashSet<string> _warned = new();

        /// <summary>For things that can go wrong every frame: only the first time is logged.</summary>
        public static void FailOnce(string key, string text)
        {
            if (_warned.Add(key)) Fail(text + " (logged once)");
        }

        /// <summary>What doesn't work in this version of the game; empty when all is well.</summary>
        public static readonly List<string> NotWorking = new();

        public override void OnInitializeMelon()
        {
            ModLog.Start(LoggerInstance);
            PatchAll();
            CheckGhosts();
            Settings.Load();
            Enabled = ModToggles.ModToggleHelper.IsEnabled(ModId, true);
            ModToggles.ModToggleHelper.Register(ModId, ModName, true, on => Enabled = on);
        }

        // What players notice when a hook isn't there.
        private static readonly (Type hook, Func<bool> found, string lost)[] Hooks =
        {
            (typeof(HuntSpeedPatch), () => HuntCode.Speed.Count > 0, "the added ghosts' hunt speeds, Hundun's kill distance and where Hundun and an angry Dybbuk walk"),
            (typeof(SightPatch), () => HuntCode.Sight.Count > 0, "Hundun being blind and Dybbuk not seeing who smudged it"),
            (typeof(VoiceAndElectronicsPatch), () => HuntCode.Voice.Count + HuntCode.Electronics.Count > 0, "Hundun not hearing voices and electronics"),
            (typeof(HearingSensorPatch), null, "Hundun not hearing footsteps"),
            (typeof(SmudgeInHuntPatch), null, "Dybbuk getting angry when smudged"),
            (typeof(SmudgeTimerPatch), null, "the log line about smudges"),
            (typeof(FavouriteRoomPatch), null, "Jibakurei staying in its room"),
            (typeof(KillAttemptPatch), () => HuntCode.Kill.Count > 0, "Dybbuk sparing who smudged it"),
            (typeof(WeightedListPatch), null, "drawing the added ghosts for a contract"),
            (typeof(JournalAwakePatch), null, "the added ghosts' buttons in the journal"),
            (typeof(LocalisedValuePatch), null, "the added ghosts' names"),
            (typeof(TryLocalisedValuePatch), null, "the added ghosts' names in some places"),
            (typeof(DifficultyGhostsPatch), null, "choosing an added ghost in a Custom difficulty"),
        };

        /// <summary>Hooks the game, each part on its own: when a game update breaks one, only that part is off.</summary>
        private void PatchAll()
        {
            try { HuntCode.Find(); }
            catch (Exception ex) { Fail("Looking up the game's hunt steps went wrong: " + ex); }

            foreach (var (hook, found, lost) in Hooks.Concat(Kikimora.Hooks).Concat(WeepingAngel.Hooks).Concat(Echo.Hooks))
            {
                string why = null;
                try
                {
                    if (found != null && !found()) why = "that part of the game wasn't found";
                    else HarmonyInstance.CreateClassProcessor(hook).Patch();
                }
                catch (Exception ex) { why = ex.GetBaseException().Message; }
                if (why == null) continue;
                NotWorking.Add(lost);
                Fail($"Not working in this version of the game: {lost} ({why}). The rest of the mod still works.");
            }
            if (HuntCode.Voice.Count == 0 != (HuntCode.Electronics.Count == 0))
            {
                string lost = HuntCode.Voice.Count == 0 ? "Hundun not hearing voices" : "Hundun not hearing electronics";
                NotWorking.Add(lost);
                Fail($"Not working in this version of the game: {lost}. The rest of the mod still works.");
            }
            if (!HuntCode.KilledListKnown) Fail("The list of killed players wasn't found: Hundun and Dybbuk may go to players who are already dead.");
            if (NotWorking.Count == 0) Log("Everything the added ghosts need was found in this version of the game.");
        }

        /// <summary>Points out mistakes in GhostTypes.All (see ADD-A-GHOST.md).</summary>
        private static void CheckGhosts()
        {
            foreach (CustomGhost ghost in GhostTypes.All)
            {
                string name = $"{ghost.Name ?? "A ghost"} ({ghost.Id}) in GhostTypes.cs";
                if (ghost.Id < GhostTypes.FirstId) Fail($"{name}: Id must be {GhostTypes.FirstId} or higher; lower numbers are the game's own ghosts.");
                if (string.IsNullOrEmpty(ghost.Key) || string.IsNullOrEmpty(ghost.Name)) Fail($"{name}: Key and Name must be filled in.");
                if (ghost.Evidence == null || ghost.Evidence.Distinct().Count() != 3) { Fail($"{name}: Evidence must be three different kinds."); continue; }
                foreach (CustomGhost other in GhostTypes.All.TakeWhile(g => g != ghost))
                {
                    if (other.Id == ghost.Id || other.Key == ghost.Key) Fail($"{name}: {other.Name} already has this Id or Key.");
                    if (other.Evidence != null && !other.Evidence.Except(ghost.Evidence).Any()) Fail($"{name}: has the same evidence as {other.Name}, so players can't tell them apart by evidence.");
                }
            }
        }

        public override void OnLateInitializeMelon() => Settings.Register();

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            if (sceneName.StartsWith("Main") && _leftMapAt >= 0f)
            {
                Log($"Back in the lobby {Time.realtimeSinceStartup - _leftMapAt:0.0} s after leaving {_leftMap}");
                _leftMapAt = -1f;
            }
            if (_onMap == null && !string.IsNullOrEmpty(sceneName) && !sceneName.StartsWith("Main") && !sceneName.StartsWith("Splash")) _onMap = sceneName;
            if (sceneName.StartsWith("Main")) _onMap = null;
            _watch.Restart();
            GhostCatalog.Inject();
            Behaviours.Reset();
            if (_watch.Elapsed.TotalMilliseconds > 15) Warn($"Adding the ghosts on loading {sceneName} took {_watch.Elapsed.TotalMilliseconds:0} ms");
            _nextJournalCheck = 0f;
        }

        // Timing, to find what makes the way back to the lobby slow: when the map was left, and any slow frame of this mod.
        private static readonly System.Diagnostics.Stopwatch _watch = new();
        private static float _leftMapAt = -1f;
        private static string _leftMap, _onMap;

        public override void OnSceneWasUnloaded(int buildIndex, string sceneName)
        {
            JournalGhosts.KeepNames(); // lets go of that map's texts, or they keep it in memory
            if (sceneName != _onMap || _leftMapAt >= 0f) return;
            _leftMapAt = Time.realtimeSinceStartup;
            _leftMap = sceneName;
            Log($"Left the map ({sceneName} unloaded)");
        }

        public override void OnUpdate()
        {
            _watch.Restart();
            try { Lobby.Update(); }
            catch (Exception ex) { FailOnce("lobby", "Telling the lobby that you have this mod went wrong, so the host may leave the added ghosts out: " + ex); }
            try { if (Enabled) Behaviours.Update(); }
            catch (Exception ex) { FailOnce("behaviours", "An added ghost's abilities went wrong: " + ex); }
            double ghosts = _watch.Elapsed.TotalMilliseconds;
            if (Time.unscaledTime >= _nextJournalCheck)
            {
                _nextJournalCheck = Time.unscaledTime + 3f;
                try
                {
                    JournalGhosts.KeepNames();
                    GhostReport.Update();
                }
                catch (Exception ex)
                {
                    FailOnce("journal", "Keeping the added ghosts' names in the journal went wrong: " + ex);
                }
            }
            double total = _watch.Elapsed.TotalMilliseconds;
            if (total > 15) Warn($"Slow frame in this mod: {total:0} ms (ghosts {ghosts:0} ms, journal {total - ghosts:0} ms)");
        }
    }

    /// <summary>Logs the contract's ghost once, for testing.</summary>
    internal static class GhostReport
    {
        private static GhostAI _reported;

        public static void Update()
        {
            GhostAI ghost = LevelController.field_Public_Static_LevelController_0?.field_Public_GhostAI_0;
            if (ghost == null || ghost == _reported || ghost.field_Public_GhostInfo_0 == null) return;
            _reported = ghost;
            var traits = ghost.field_Public_GhostInfo_0.field_Public_ValueTypePublicSealedObLiOb1InLi1BoStObUnique_0;
            var type = traits.field_Public_EnumNPublicSealedvaSpWrPhPoBaJiMaReShUnique_0;
            var evidence = traits.field_Public_List_1_EnumPublicSealedvaNoEMSpulGhTeGhDo9vUnique_0;
            string list = "";
            if (evidence != null) for (int i = 0; i < evidence.Count; i++) list += evidence[i] + " ";
            Core.Log($"Contract ghost: {(GhostTypes.Get(type)?.Name ?? type.ToString())} ({(int)type}), evidence {(list == "" ? "none (the difficulty hides it)" : list)}");
        }
    }
}
