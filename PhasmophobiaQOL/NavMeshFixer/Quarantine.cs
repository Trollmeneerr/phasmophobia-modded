using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.Rendering;

namespace NavMeshFixer
{
    /// <summary>
    /// A normal ("None") map scene that is only loaded for its navmesh must not do anything else. Unity runs Awake and
    /// OnEnable of its objects while loading, before a mod can switch them off, so those are skipped here for the scripts
    /// in these scenes: the old fixer let them run, which replaced the game's LevelValues, swapped the lighting and added
    /// a second navmesh. Start never runs: the scene's objects are switched off right after it loads.
    /// </summary>
    public static class Quarantine
    {
        private static readonly HashSet<string> Scenes = new(StringComparer.OrdinalIgnoreCase);

        public static void Add(string scene) => Scenes.Add(scene);

        public static void Remove(string scene) => Scenes.Remove(scene);

        public static bool Contains(string scene) => Scenes.Contains(scene);

        /// <summary>
        /// Whether the scripts are really held back. Without that, the normal map's LevelValues would replace the current
        /// game's, so then the normal map must not be loaded.
        /// </summary>
        public static bool Works() =>
            new[] { "Awake", "Start" }.All(name =>
            {
                MethodInfo method = AccessTools.Method(typeof(LevelValues), name);
                return method != null && HarmonyLib.Harmony.GetPatchInfo(method)?.Prefixes.Any(p => p.PatchMethod.DeclaringType == typeof(QuarantinePatches)) == true;
            });

        public static bool Holds(Component component)
        {
            if (Scenes.Count == 0 || component == null) return false;
            try
            {
                return Scenes.Contains(component.gameObject.scene.name);
            }
            catch
            {
                return false;
            }
        }
    }

    [HarmonyPatch]
    internal static class QuarantinePatches
    {
        private static readonly (Type Type, string Method)[] Targets =
        {
            (typeof(LevelValues), "Awake"),
            (typeof(LevelValues), "Start"),
            (typeof(NavMeshAdder), "OnEnable"),
            (typeof(NavMeshAdder), "OnDisable"),
            (typeof(NavMeshSurface), "OnEnable"),
            (typeof(NavMeshSurface), "OnDisable"),
            (typeof(NavMeshModifierVolume), "OnEnable"),
            (typeof(NavMeshModifierVolume), "OnDisable"),
            (typeof(ProbeVolumePerSceneData), "OnEnable"),
            (typeof(ProbeVolumePerSceneData), "OnDisable"),
            (typeof(ProbeVolume), "Awake"),
            (typeof(ProbeAdjustmentVolume), "Awake"),
            (typeof(RuntimeBakingSetLoader), "Start"),
            (typeof(APVWeatherIntensityController), "Start"),
        };

        private static IEnumerable<MethodBase> TargetMethods() =>
            Targets.Select(Find).Where(m => m != null);

        private static MethodBase Find((Type Type, string Method) target)
        {
            MethodBase method = AccessTools.Method(target.Type, target.Method);
            if (method == null)
                ModLog.Error($"The game no longer has {target.Type.Name}.{target.Method}, so the normal map's {target.Type.Name} may run while its navmesh loads.");
            return method;
        }

        private static bool Prefix(Component __instance) => !Quarantine.Holds(__instance);
    }
}
