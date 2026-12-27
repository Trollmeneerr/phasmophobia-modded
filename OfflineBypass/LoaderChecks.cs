using System;
using System.Reflection;
using HarmonyLib;
using Checks = Il2Cpp.ObjectPrivateAbstractSealedBoStUnique;

namespace OfflineBypass
{
    /// <summary>
    /// Skips the game's own checks for a mod loader. The names are made up by the unscrambler and change with game
    /// updates: a missing one stops the build, or closes the game.
    /// </summary>
    internal static class LoaderChecks
    {
        private static readonly string[] Skipped =
        {
            nameof(Checks.Method_Internal_Static_Void_0),
            nameof(Checks.Method_Internal_Static_Void_PDM_0),
            nameof(Checks.Method_Private_Static_Void_PDM_0),
            nameof(Checks.Method_Private_Static_Void_PDM_1),
            nameof(Checks.Method_Private_Static_Void_PDM_3),
            nameof(Checks.Method_Private_Static_Void_PDM_4),
            nameof(Checks.Method_Private_Static_Void_PDM_5),
            nameof(Checks.Method_Private_Static_Void_PDM_6),
            nameof(Checks.Method_Private_Static_Void_PDM_7),
            nameof(Checks.BeforeSceneLoad),
        };

        /// <summary>These look up a part of the game by name. Only the loader's names are refused.</summary>
        private static readonly string[] Lookups =
        {
            nameof(Checks.Method_Private_Static_IntPtr_String_PDM_0),
            nameof(Checks.Method_Public_Static_Task_String_PDM_0),
        };

        public static void Install(HarmonyLib.Harmony harmony)
        {
            foreach (string name in Skipped) Patch(harmony, name, nameof(Skip));
            foreach (string name in Lookups) Patch(harmony, name, nameof(HideLoader));
        }

        /// <summary>Called every frame: empties what the game remembers about a found loader.</summary>
        public static void Clear()
        {
            if (Checks.field_Public_Static_Boolean_0) Checks.field_Public_Static_Boolean_0 = false;
            // Reading an empty string makes no new one, writing one every frame would.
            if (!string.IsNullOrEmpty(Checks.field_Public_Static_String_0)) Checks.field_Public_Static_String_0 = "";
        }

        private static void Patch(HarmonyLib.Harmony harmony, string target, string prefix)
        {
            MethodInfo method = typeof(Checks).GetMethod(target) ?? throw new MissingMethodException($"The game has no {target}");
            harmony.Patch(method, new HarmonyMethod(typeof(LoaderChecks), prefix));
        }

        private static bool Skip() => false;

        private static bool HideLoader(string __0) =>
            !(__0 == "MelonLoader" || __0 == "Bootstrap" || __0 != null && __0.Contains("mono"));
    }
}
