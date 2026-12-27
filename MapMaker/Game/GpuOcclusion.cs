using System;
using Il2CppInterop.Runtime;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace MapMaker.Game
{
    /// <summary>
    /// Lets the graphics card skip what is hidden behind walls and other things. The game has this in its engine but leaves it off,
    /// as its own houses come with a list, made beforehand, of what is seen from where. A custom map has no such list. The game's
    /// own maps get their setting back.
    /// </summary>
    internal static class GpuOcclusion
    {
        public const string ToggleId = "MapMakerHiddenSkip", ToggleName = "Skip what is hidden (custom maps)";

        private static UniversalRenderPipelineAsset _changed;
        private static bool _wanted, _inMap;
        private static RenderPipelineAsset _seen;
        private static float _lookAgain;

        public static void Set(bool on)
        {
            _wanted = on;
            if (_inMap) Apply();
        }

        /// <summary>Before the map is built: the engine then takes in everything once.</summary>
        public static void Begin()
        {
            _inMap = true;
            Apply();
        }

        /// <summary>For the menu and the game's own maps.</summary>
        public static void Stop()
        {
            _inMap = false;
            Apply();
        }

        /// <summary>Another graphics quality has a setting of its own: looked at once a second.</summary>
        public static void Follow()
        {
            if (!_inMap || !_wanted || UnityEngine.Time.realtimeSinceStartup < _lookAgain) return;
            _lookAgain = UnityEngine.Time.realtimeSinceStartup + 1f;
            if (GraphicsSettings.currentRenderPipeline != _seen) Apply();
        }

        private static void Apply()
        {
            try
            {
                _seen = GraphicsSettings.currentRenderPipeline;
                if (_inMap && _wanted) SwitchOn(); else SwitchOff();
            }
            catch (Exception ex)
            {
                Core.Fail("CHECK BAD the graphics card draws hidden things too: " + ex);
                try { SwitchOff(); } catch (Exception again) { Core.Fail("The game's own graphics setting couldn't be put back: " + again.Message); }
            }
        }

        private static void SwitchOn()
        {
            var asset = GraphicsSettings.currentRenderPipeline?.TryCast<UniversalRenderPipelineAsset>();
            if (_changed != null && _changed == asset) return;
            SwitchOff(); // the player chose another graphics quality since then
            string not = asset == null ? "another render pipeline is used"
                : !GPUResidentDrawer.IsEnabled() ? "the engine's fast drawing is off with these graphics settings"
                : GraphicsSettings.GetRenderPipelineSettings<RenderGraphSettings>() is { enableRenderCompatibilityMode: true } ? "the engine draws in its old way" : null;
            if (not != null) { Core.Log("CHECK      hidden things aren't skipped by the graphics card: " + not); return; }
            if (asset.m_GPUResidentDrawerEnableOcclusionCullingInCameras) { Core.Log("CHECK OK  the game itself already skips hidden things on the graphics card"); return; }
            // The field, and not its property: that would build the whole render pipeline again.
            asset.m_GPUResidentDrawerEnableOcclusionCullingInCameras = true;
            _changed = asset;
            GPUResidentDrawer.Reinitialize();
            if (GPUResidentDrawer.IsInstanceOcclusionCullingEnabled()) { Core.Log("CHECK OK  the graphics card skips what is hidden"); return; }
            Core.Fail("CHECK BAD the graphics card draws hidden things too: the engine didn't accept the setting");
            SwitchOff();
        }

        private static void SwitchOff()
        {
            if (_changed is not { } asset) return;
            _changed = null;
            if (asset == null) return; // Unity's way: it is gone
            asset.m_GPUResidentDrawerEnableOcclusionCullingInCameras = false;
            GPUResidentDrawer.Reinitialize();
            Core.Log("The graphics card's setting is the game's own again");
        }
    }
}
