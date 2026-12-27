using System.Linq;
using HarmonyLib;
using Il2Cpp;

namespace CustomGhosts
{
    /// <summary>The game looks every text up by key; this answers for the added ghosts' names, in every language.</summary>
    public static class GhostText
    {
        public static string Find(string key)
        {
            if (string.IsNullOrEmpty(key) || !key.StartsWith("Journal_")) return null;
            return GhostTypes.All.FirstOrDefault(g => g.TitleKey == key || key == $"Journal_{g.Id}Title")?.Name;
        }
    }

    [HarmonyPatch(typeof(LocalisationSystem), nameof(LocalisationSystem.GetLocalisedValue), typeof(string), typeof(bool))]
    internal static class LocalisedValuePatch
    {
        private static bool Prefix(string __0, ref string __result)
        {
            string text = GhostText.Find(__0);
            if (text == null) return true;
            __result = text;
            return false;
        }
    }

    [HarmonyPatch(typeof(LocalisationSystem), nameof(LocalisationSystem.TryGetLocalisedValue))]
    internal static class TryLocalisedValuePatch
    {
        private static bool Prefix(string __0, ref string __1, ref bool __result)
        {
            string text = GhostText.Find(__0);
            if (text == null) return true;
            __1 = text;
            __result = true;
            return false;
        }
    }
}
