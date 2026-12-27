using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Il2CppPhoton.Pun;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Cameras = Il2CppSystem.Collections.Generic.List<UnityEngine.Camera>;

namespace CameraScreens
{
    /// <summary>Whether the game could be followed. Without the last two a saved photo or video could lose quality.</summary>
    internal static class Patches
    {
        public static bool CanPace => Has(DrawAll.Target, typeof(DrawAll));
        public static bool CanResize => Has(AccessTools.Method(typeof(Camera), nameof(Camera.Render)), typeof(DrawOne))
            && VideoStill.Targets().Any() && VideoStill.Targets().All(m => Has(m, typeof(VideoStill)));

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

    /// <summary>A photo: the game draws the camera once by itself, and then saves the picture in the size it has.</summary>
    [HarmonyPatch(typeof(Camera), nameof(Camera.Render))]
    internal static class DrawOne
    {
        private static void Prefix(Camera __instance)
        {
            if (!Feeds.AnySmall) return;
            try { Feeds.BeforePhoto(__instance); }
            catch (Exception ex) { Feeds.Stop(ex); }
        }
    }

    /// <summary>
    /// The picture of a video for the journal. The player who owns the camera draws it in a texture of its own; for the others
    /// the game takes what is on the screen. The method has no name of its own, but no other method of CCTV gives a picture;
    /// the game also has copies of it that it never uses.
    /// </summary>
    [HarmonyPatch]
    internal static class VideoStill
    {
        public static IEnumerable<MethodBase> Targets() =>
            typeof(CCTV).GetProperty("field_Public_Camera_0")?.PropertyType != typeof(Camera) ? Enumerable.Empty<MethodBase>()
            : typeof(CCTV).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(m =>
                m.ReturnType == typeof(Texture2D) && m.GetParameters() is { Length: 1 } p && p[0].ParameterType == typeof(bool));
        private static IEnumerable<MethodBase> TargetMethods() => Targets();

        private static void Prefix(CCTV __instance)
        {
            if (!Feeds.AnySmall) return;
            try { Feeds.BeforeStill(__instance.field_Public_Camera_0, __instance.GetComponentInParent<PhotonView>() is { } view && view.IsMine); }
            catch (Exception ex) { Feeds.Stop(ex); }
        }
    }
}
