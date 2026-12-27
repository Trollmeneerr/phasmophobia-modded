using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace MapMaker.Build
{
    /// <summary>
    /// Gives a light shadows that take a fair part of the picture that all of them share. A light without the engine's own extra script
    /// asks for 1024 pixels on each side, and then the shadows of all lamps get half as sharp.
    /// </summary>
    internal static class Shadows
    {
        private const int Small = 0, Middle = 1; // 256 and 512 pixels; the game's ceiling lamps are Middle

        public static void Give(Light light, bool soft = true, bool small = false)
        {
            light.shadows = soft ? LightShadows.Soft : LightShadows.Hard;
            light.shadowStrength = 1f; // less lets light through the walls
            UniversalAdditionalLightData more = More(light);
            more.m_AdditionalLightsShadowResolutionTier = small ? Small : Middle;
            more.m_SoftShadowQuality = SoftShadowQuality.Low;
        }

        /// <summary>The narrowest soft edge. A wider one mixes in more of what is beside a wall, and costs more.</summary>
        public static void Narrow(Light light) => More(light).m_SoftShadowQuality = SoftShadowQuality.Low;

        private static UniversalAdditionalLightData More(Light light)
        {
            var more = light.GetComponent<UniversalAdditionalLightData>();
            return more != null ? more : light.gameObject.AddComponent<UniversalAdditionalLightData>();
        }

        /// <summary>How many pictures the shadows of these lights take when all of them are on.</summary>
        public static int Sides(Transform all)
        {
            int sides = 0;
            foreach (Light light in all.GetComponentsInChildren<Light>(true))
                if (light.shadows != LightShadows.None) sides += light.type == LightType.Point ? 6 : light.type == LightType.Spot ? 1 : 0;
            return sides;
        }
    }
}
