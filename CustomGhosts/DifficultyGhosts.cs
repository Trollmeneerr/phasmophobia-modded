using System;
using HarmonyLib;
using Il2Cpp;
using MelonLoader;

namespace CustomGhosts
{
    /// <summary>
    /// The Custom difficulty's "Ghost" choice (Random, then every ghost) lets you force the contract's ghost. The game
    /// lists the ghosts from its ghost collection, which already holds the added ghosts, but stops after a fixed number of
    /// choices that is set in the scene: Random plus the game's 30 ghosts. Raising that number to fit the whole collection
    /// adds Hundun, Jibakurei, Dybbuk and any later ghost to the choice; the game does the rest (name, saving the preset,
    /// spawning the chosen ghost).
    /// </summary>
    [HarmonyPatch(typeof(DifficultyUIManager), nameof(DifficultyUIManager.Start))]
    internal static class DifficultyGhostsPatch
    {
        private static void Prefix(DifficultyUIManager __instance)
        {
            try { Widen(__instance); }
            catch (Exception ex) { Core.Fail($"Difficulty ghost choice: {ex}"); }
        }

        private static void Postfix(DifficultyUIManager __instance)
        {
            try { __instance.ghostType?.ButtonCheck(); } catch { }
        }

        internal static void Widen(DifficultyUIManager ui)
        {
            GhostCatalog.Inject();
            DifficultyOption option = ui.ghostType;
            var ghosts = ui.allGhostsData?.ghosts;
            if (option == null || ghosts == null) return;
            int choices = ghosts.Count + 1; // "Random", then every ghost in the collection
            if (option.field_Public_Int32_1 >= choices) return;
            Core.Log($"Custom difficulty: ghost choice widened from {option.field_Public_Int32_1} to {choices} (Random + {ghosts.Count} ghosts).");
            option.field_Public_Int32_1 = choices;
        }
    }
}
