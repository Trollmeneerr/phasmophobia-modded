using System;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SmootherFrames
{
    /// <summary>
    /// Lets the graphics card skip what is hidden behind other things. The engine can do it, but the game leaves it off. Map Maker
    /// does the same on its own maps; when it is on already, this leaves it alone.
    /// </summary>
    internal static class HiddenSkip
    {
        private static UniversalRenderPipelineAsset _changed;
        private static RenderPipelineAsset _seen;

        public static bool On => _changed != null;

        /// <summary>Once a second at most: another graphics quality has a setting of its own.</summary>
        public static void Follow(bool wanted)
        {
            if (!wanted)
            {
                _seen = null;
                PutBack();
                return;
            }
            RenderPipelineAsset now = GraphicsSettings.currentRenderPipeline;
            if (now == null || _seen != null && now == _seen) return;
            _seen = now;
            PutBack();
            SwitchOn(now.TryCast<UniversalRenderPipelineAsset>());
        }

        private static void SwitchOn(UniversalRenderPipelineAsset asset)
        {
            string not = asset == null ? "the game draws in another way"
                : !GPUResidentDrawer.IsEnabled() ? "the engine's fast drawing is off with these graphics settings"
                : GraphicsSettings.GetRenderPipelineSettings<RenderGraphSettings>() is { enableRenderCompatibilityMode: true } ? "the engine draws in its old way"
                : asset.m_GPUResidentDrawerEnableOcclusionCullingInCameras ? "that is on already" : null;
            if (not != null)
            {
                ModLog.Msg("Skipping hidden things isn't switched on: " + not);
                return;
            }
            // The field, and not its property: that would build the whole render pipeline again.
            asset.m_GPUResidentDrawerEnableOcclusionCullingInCameras = true;
            _changed = asset;
            GPUResidentDrawer.Reinitialize();
            if (GPUResidentDrawer.IsInstanceOcclusionCullingEnabled()) ModLog.Msg("The graphics card skips hidden things");
            else
            {
                ModLog.Error("Hidden things can't be skipped: the engine didn't accept the setting.");
                PutBack();
            }
        }

        public static void PutBack()
        {
            if (_changed is not { } asset) return;
            _changed = null;
            if (asset == null) return; // Unity's way: it is gone
            asset.m_GPUResidentDrawerEnableOcclusionCullingInCameras = false;
            GPUResidentDrawer.Reinitialize();
            ModLog.Msg("The graphics card draws as in the normal game again");
        }
    }
}
