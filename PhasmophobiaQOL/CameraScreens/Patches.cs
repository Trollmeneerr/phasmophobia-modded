using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Cameras = Il2CppSystem.Collections.Generic.List<UnityEngine.Camera>;

namespace CameraScreens
{
    /// <summary>Whether the game could be followed.</summary>
    internal static class Patches
    {
        public static bool CanPace => Has(DrawAll.Target, typeof(DrawAll));
        public static bool CanPaceTruck => Has(AccessTools.Method(typeof(CCTVGridUI), "LateUpdate"), typeof(TruckGrid))
            && Has(AccessTools.Method(typeof(CCTVMultiscreen), "LateUpdate"), typeof(TruckWall)) && Has(AccessTools.Method(typeof(Camera), nameof(Camera.Render)), typeof(DrawOne));

        private static bool Has(MethodBase method, Type patch) =>
            method != null && HarmonyLib.Harmony.GetPatchInfo(method)?.Prefixes.Any(p => p.PatchMethod.DeclaringType == patch) == true;
    }

    /// <summary>
    /// The game draws all cameras that are on, from a list made for this one frame. A camera that is taken off that list isn't
    /// drawn, and its screen keeps the last picture. The camera itself isn't changed, so nothing has to be put back.
    /// </summary>
    [HarmonyPatch]
    internal static class DrawAll
    {
        public static MethodBase Target => AccessTools.Method(typeof(UniversalRenderPipeline), "Render", new[] { typeof(ScriptableRenderContext), typeof(Cameras) });
        private static MethodBase TargetMethod() => Target;

        private static void Prefix(Cameras __1)
        {
            // An error that gets out of here would leave the whole screen black.
            try { Feeds.BeforeDrawing(__1); }
            catch (Exception ex) { Feeds.Stop(ex); }
        }

        private static void Postfix()
        {
            try { Feeds.AfterDrawing(); }
            catch (Exception ex) { Feeds.Stop(ex); }
        }
    }

    /// <summary>The grid of cameras in the truck: in each frame it switches the next camera on, and the others off.</summary>
    [HarmonyPatch(typeof(CCTVGridUI), "LateUpdate")]
    internal static class TruckGrid
    {
        private static bool Prefix()
        {
            try { return Feeds.MayGoOn(); }
            catch (Exception ex)
            {
                Feeds.Stop(ex);
                return true;
            }
        }
    }

    /// <summary>The wall of screens: in each frame it draws the next camera by itself.</summary>
    [HarmonyPatch(typeof(CCTVMultiscreen), "LateUpdate")]
    internal static class TruckWall
    {
        private static bool Prefix()
        {
            try
            {
                bool may = Feeds.MayGoOn();
                Feeds.Wall(may);
                return may;
            }
            catch (Exception ex)
            {
                Feeds.Stop(ex);
                return true;
            }
        }

        private static void Postfix() => Feeds.Wall(false);
    }

    /// <summary>One camera that the game draws by itself: of the wall of screens, or a photo.</summary>
    [HarmonyPatch(typeof(Camera), nameof(Camera.Render))]
    internal static class DrawOne
    {
        private static void Prefix(Camera __instance)
        {
            try { Feeds.BeforeOne(__instance); }
            catch (Exception ex) { Feeds.Stop(ex); }
        }
    }
}
