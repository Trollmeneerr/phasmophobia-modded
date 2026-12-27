using System;
using MapMaker.Data;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using ShadowResolution = UnityEngine.Rendering.Universal.ShadowResolution;

namespace MapMaker.Game
{
    /// <summary>
    /// Light came through our walls because the pictures of the shadows were too small. All lamps share one, whose size is the game's
    /// setting "Shadow resolution"; on the lowest it is 256 pixels, so eleven lamps have 16 pixels for each side, and a wall is thinner
    /// than what that can show. The game's own houses get by with hidden blocks up to a metre thick, and less lamps in sight.
    /// On our maps the pictures are never smaller than walls of 0.2 m need. What is drawn in them stays the same.
    /// </summary>
    internal static class ShadowPictures
    {
        private const int Moon = 4096; // 171 metres wide, for the whole surroundings

        private sealed class Picture { public int Own, Set; }

        private static readonly Picture _lamps = new(), _moon = new();
        private static UniversalRenderPipelineAsset _asset;
        private static int _sides, _least;
        private static bool _inMap;
        private static float _lookAgain;

        /// <param name="sides">How many pictures the lamps of the map take; see <see cref="ShadowSize"/>.</param>
        public static void Begin(int sides)
        {
            Stop(); // a map before this one could need another size
            (_inMap, _sides, _least) = (true, sides, ShadowSize.For(sides));
            Look();
        }

        /// <summary>For the menu and the game's own maps.</summary>
        public static void Stop()
        {
            _inMap = false;
            try { PutBack(); }
            catch (Exception ex) { _asset = null; Core.Fail("The game's own shadow setting couldn't be put back: " + ex.Message); }
        }

        /// <summary>The player can change the graphics while playing, and the game then writes its own size again: looked at once a second.</summary>
        public static void Follow()
        {
            if (!_inMap || Time.realtimeSinceStartup < _lookAgain) return;
            Look();
        }

        private static void Look()
        {
            _lookAgain = Time.realtimeSinceStartup + 1f;
            try
            {
                var asset = GraphicsSettings.currentRenderPipeline?.TryCast<UniversalRenderPipelineAsset>();
                if (asset != _asset) { PutBack(); _asset = asset; }
                if (asset == null) { _inMap = false; Core.Fail("CHECK BAD shadows: another render pipeline is used, so light can come through walls"); return; }
                // The fields, as the game itself does it: the engine makes the picture anew when its size is another one.
                int lamps = (int)asset.m_AdditionalLightsShadowmapResolution, moon = (int)asset.m_MainLightShadowmapResolution;
                if (lamps == _lamps.Set && moon == _moon.Set) return;
                if (Raise(_lamps, lamps, _least)) asset.m_AdditionalLightsShadowmapResolution = (ShadowResolution)_lamps.Set;
                if (Raise(_moon, moon, Moon)) asset.m_MainLightShadowmapResolution = (ShadowResolution)_moon.Set;
                Tell(asset);
            }
            catch (Exception ex) { _inMap = false; Core.Fail("CHECK BAD shadows: their size can't be set, so light can come through walls: " + ex); }
        }

        /// <returns>True when it has to be written.</returns>
        private static bool Raise(Picture picture, int now, int least)
        {
            if (now == picture.Set) return false;
            (picture.Own, picture.Set) = (now, Math.Max(now, least));
            return picture.Set != now;
        }

        private static void Tell(UniversalRenderPipelineAsset asset)
        {
            int side = ShadowSize.Side((int)asset.m_AdditionalLightsShadowmapResolution, _sides), was = ShadowSize.Side(_lamps.Own, _sides);
            bool good = (int)asset.m_AdditionalLightsShadowmapResolution == _lamps.Set && (int)asset.m_MainLightShadowmapResolution == _moon.Set && asset.supportsAdditionalLightShadows && side >= ShadowSize.Enough;
            Core.Log($"CHECK {(good ? "OK " : "BAD")} shadows: lamps {_lamps.Set} (the game's setting {_lamps.Own}), {_sides} sides of lamps with at least {side} pixels each (else {was}), walls hold the light for {ShadowSize.Holds(side):0.0} m (else {ShadowSize.Holds(was):0.0}); moon {_moon.Set} ({_moon.Own}); soft {asset.supportsSoftShadows}, as far as {asset.shadowDistance:0} m");
        }

        private static void PutBack()
        {
            if (_asset != null) // Unity's way: it can be gone
            {
                // Only what is still ours: the player may have chosen something else since.
                if (_lamps.Set != _lamps.Own && (int)_asset.m_AdditionalLightsShadowmapResolution == _lamps.Set) _asset.m_AdditionalLightsShadowmapResolution = (ShadowResolution)_lamps.Own;
                if (_moon.Set != _moon.Own && (int)_asset.m_MainLightShadowmapResolution == _moon.Set) _asset.m_MainLightShadowmapResolution = (ShadowResolution)_moon.Own;
                Core.Log($"The size of the shadows is the game's own again: {(int)_asset.m_AdditionalLightsShadowmapResolution} and {(int)_asset.m_MainLightShadowmapResolution}");
            }
            _asset = null;
            (_lamps.Own, _lamps.Set, _moon.Own, _moon.Set) = (0, 0, 0, 0);
        }
    }
}
