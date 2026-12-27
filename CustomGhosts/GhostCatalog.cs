using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Il2Cpp;
using MelonLoader;
using UnityEngine;
using GhostType = Il2Cpp.ValueTypePublicSealedObLiOb1InLi1BoStObUnique.EnumNPublicSealedvaSpWrPhPoBaJiMaReShUnique;

namespace CustomGhosts
{
    /// <summary>
    /// Puts the added ghosts in the game's list of ghost types, where the journal, the evidence and the end screen read
    /// them from, and in the weighted list the game draws the contract's ghost from.
    /// </summary>
    public static class GhostCatalog
    {
        /// <summary>Adds the ghosts to every ghost list that is loaded; safe to call again.</summary>
        public static void Inject()
        {
            foreach (GhostCollection collection in Resources.FindObjectsOfTypeAll<GhostCollection>())
            {
                var ghosts = collection.ghosts;
                if (ghosts == null) continue;
                foreach (CustomGhost ghost in GhostTypes.All)
                {
                    bool present = false;
                    for (int i = 0; i < ghosts.Count; i++)
                        if (ghosts[i] != null && (int)ghosts[i].type == ghost.Id) present = true;
                    if (present) continue;

                    GhostData data = ScriptableObject.CreateInstance<GhostData>();
                    data.name = ghost.Key;
                    data.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    data.type = ghost.Type;
                    data.ghostNameLocalisationKey = ghost.TitleKey;
                    data.evidence1 = ghost.Evidence[0];
                    data.evidence2 = ghost.Evidence[1];
                    data.evidence3 = ghost.Evidence[2];
                    ghosts.Add(data);
                    Core.Log($"Added {ghost.Name} ({ghost.Id}) to '{collection.name}', now {ghosts.Count} ghosts.");
                }
            }
        }

        /// <summary>How likely an added ghost is, compared with one of the game's own (whose weight is logged).</summary>
        public static int WeightFor(CustomGhost ghost, int usualWeight) => Math.Max(1, (int)Math.Round(usualWeight * Settings.ChanceMultiplier));
    }

    [HarmonyPatch(typeof(GhostCollection), nameof(GhostCollection.GetDefaultWeightedGhostList))]
    internal static class WeightedListPatch
    {
        private static void Postfix(Il2CppSystem.Collections.Generic.Dictionary<GhostType, int> __result)
        {
            try
            {
                if (__result == null) return;
                int usual = 0, count = 0;
                foreach (var pair in __result)
                    if (!GhostTypes.IsCustom(pair.Key)) { usual += pair.Value; count++; }
                usual = count > 0 ? usual / count : 1;

                List<string> without = Lobby.WithoutMod();
                bool allowed = Core.Enabled && without.Count == 0;
                foreach (CustomGhost ghost in GhostTypes.All)
                {
                    if (__result.ContainsKey(ghost.Type)) __result.Remove(ghost.Type);
                    if (allowed) __result.Add(ghost.Type, GhostCatalog.WeightFor(ghost, usual));
                }
                string left = !Core.Enabled ? "the mod is switched off" : "not everyone has this mod: " + string.Join(", ", without);
                Core.Log($"Ghost draw: {count} usual ghosts (weight {usual} each){(allowed ? ", plus " + string.Join(", ", GhostTypes.All.Select(g => g.Name)) : $"; added ghosts left out, because {left}")}.");
            }
            catch (Exception ex)
            {
                Core.Fail($"Weighted list: {ex}");
            }
        }
    }
}
