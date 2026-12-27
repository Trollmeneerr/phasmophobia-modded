using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppPhoton.Pun;
using MapMaker.Data;
using MapMaker.Game;
using UnityEngine;
using UnityEngine.Rendering;

namespace MapMaker.Build
{
    /// <summary>
    /// The inside of the truck: its walls, shelves, screens and lamps. They have no lamps of their own that shine, only the
    /// light probes of the level, and those hold the night while the player is away from the truck. Then these parts get the
    /// light they had as numbers of their own, so that the truck doesn't go dark for who looks at it from outside.
    /// </summary>
    internal static class TruckShell
    {
        private static readonly string[] Names = { "unity_SHAr", "unity_SHAg", "unity_SHAb", "unity_SHBr", "unity_SHBg", "unity_SHBb", "unity_SHC" };

        private sealed class Part { public Renderer Look; public float[] Light; public bool Ours, Quick; }

        private static readonly List<Part> Parts = new();
        private static MaterialPropertyBlock _block;
        private static int[] _ids;
        private static int _shadow;
        private static bool _kept, _onlyMiddle;

        public static int Count => Parts.Count;

        /// <summary>When a match begins, with the truck's own light in the probes.</summary>
        public static void Find(Transform truck)
        {
            Parts.Clear();
            _kept = _onlyMiddle = false;
            if (truck != null) Look(truck);
        }

        /// <summary>Not what can be used, picked up or hangs on the wall as equipment: that takes the light of where the player is.</summary>
        private static void Look(Transform at)
        {
            if (at.GetComponent<Rigidbody>() != null || at.GetComponent<PhotonObjectInteract>() != null || at.GetComponent<ItemSpawner>() != null || at.GetComponent<Prop>() != null) return;
            Renderer look = at.GetComponent<Renderer>();
            // A script beside it can have its own numbers for it.
            if (look != null && look.lightProbeUsage == LightProbeUsage.BlendProbes && !look.HasPropertyBlock() && at.GetComponent<MonoBehaviour>() == null) Parts.Add(new Part { Look = look });
            for (int n = 0; n < at.childCount; n++) Look(at.GetChild(n));
        }

        /// <summary>Just before the night goes in the probes: every part keeps what it has now.</summary>
        /// <param name="middle">The average light, for when the light of one place can't be asked.</param>
        public static void Keep(float[] middle)
        {
            if (_kept || Parts.Count == 0) return;
            try { Give(middle); }
            catch (Exception ex)
            {
                Core.Fail("CHECK BAD the inside of the truck goes dark when the player leaves it: " + ex.Message);
                Forget();
            }
        }

        private static void Give(float[] middle)
        {
            if (_block == null)
            {
                _block = new MaterialPropertyBlock();
                _ids = Array.ConvertAll(Names, Shader.PropertyToID);
                _shadow = Shader.PropertyToID("unity_ProbesOcclusion");
                _block.SetVector(_shadow, Vector4.one);
            }
            _kept = true;
            foreach (Part part in Parts)
            {
                if (part.Look == null || part.Look.HasPropertyBlock()) continue;
                part.Light ??= TruckLight.Shader(LightOf(part.Look) ?? middle);
                for (int n = 0; n < Names.Length; n++) _block.SetVector(_ids[n], new Vector4(part.Light[4 * n], part.Light[4 * n + 1], part.Light[4 * n + 2], part.Light[4 * n + 3]));
                part.Ours = true;
                part.Quick = part.Look.allowGPUDrivenRendering;
                part.Look.allowGPUDrivenRendering = false; // Unity's quick way of drawing doesn't know these numbers
                part.Look.SetPropertyBlock(_block);
                part.Look.lightProbeUsage = LightProbeUsage.CustomProvided;
            }
        }

        private static unsafe float[] LightOf(Renderer look)
        {
            if (_onlyMiddle) return null;
            try
            {
                LightProbes.GetInterpolatedProbe(look.bounds.center, look, out SphericalHarmonicsL2 light);
                return new ReadOnlySpan<float>(&light, TruckLight.Numbers).ToArray();
            }
            catch (Exception ex)
            {
                _onlyMiddle = true;
                Core.Warn("The light of one place in the truck can't be asked, so all of it gets the average: " + ex.Message);
                return null;
            }
        }

        /// <summary>When the truck's own light is in the probes again.</summary>
        public static void Release()
        {
            if (!_kept) return;
            _kept = false;
            try
            {
                foreach (Part part in Parts)
                {
                    if (!part.Ours) continue;
                    part.Ours = false;
                    if (part.Look == null) continue;
                    part.Look.lightProbeUsage = LightProbeUsage.BlendProbes;
                    part.Look.SetPropertyBlock(null);
                    part.Look.allowGPUDrivenRendering = part.Quick;
                }
            }
            catch (Exception ex)
            {
                Core.Fail("CHECK BAD the inside of the truck couldn't get its own light back: " + ex.Message);
                Parts.Clear();
            }
        }

        public static void Forget()
        {
            Release();
            Parts.Clear();
        }
    }
}
