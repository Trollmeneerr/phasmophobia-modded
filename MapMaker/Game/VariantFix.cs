using HarmonyLib;
using Il2Cpp;
using Il2CppMapVariants;

namespace MapMaker.Game
{
    /// <summary>
    /// During an event (Holiday, Halloween, Easter) the game asks every map for its event version. Test_Level only has the
    /// version "None"; without this the game finds nothing, never reports that loading is done, and stays on the loading screen.
    /// </summary>
    [HarmonyPatch(typeof(MapVariantController), nameof(MapVariantController.LoadMapVariant))]
    internal static class VariantFix
    {
        private static void Prefix(MapVariantController __instance, ref string __0)
        {
            if (Core.Playing == null) return;
            var variants = __instance.field_Public_Il2CppReferenceArray_1_MapVariantData_0;
            if (variants == null) return;
            string plain = null;
            foreach (MapVariantData variant in variants)
            {
                if (variant == null) continue;
                if (variant.variantName == __0) return;
                plain ??= variant.variantName;
            }
            if (plain == null) return;
            Core.Log($"This map has no \"{__0}\" version, so \"{plain}\" is loaded");
            __0 = plain;
        }
    }
}
