using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using Il2CppPhoton.Pun;
using UnityEngine;

namespace MapMaker.Game
{
    internal static partial class GameAccess
    {
        // Added up over the switches that are on. 0.01 to 0.1 in nearly all rooms of the game; without a number it is the full strength.
        private const float ProbeStrength = 0.1f;

        /// <summary>
        /// The switches of one circuit, as the pairs in Edgefield: all have the same lamps, and the others point to the
        /// first. The game then passes on and off through to that one, so each of them turns the lamps over.
        /// </summary>
        public static void WireSwitches(List<LightSwitch> switches, List<LightSource> all)
        {
            foreach (LightSwitch one in switches)
            {
                var lamps = new Il2CppSystem.Collections.Generic.List<LightSource>();
                foreach (LightSource lamp in all) lamps.Add(lamp);
                one.field_Public_List_1_LightSource_0 = lamps;
                var linked = new Il2CppSystem.Collections.Generic.List<LightSwitch>();
                if (one == switches[0]) foreach (LightSwitch other in switches.Skip(1)) linked.Add(other);
                one.LinkedSwitches = linked;
                one.field_Public_LightSwitch_0 = one == switches[0] ? null : switches[0];
            }
        }

        /// <summary>A keyboard changes the picture on its own screen. In another house that is the screen it was put with, if it has the same picture.</summary>
        public static void ShowsOn(LightSwitch control, GameObject from, GameObject screen)
        {
            MeshRenderer now = control.meshRend;
            if (now != null && now.transform.IsChildOf(from.transform)) return;
            string off = control.offMaterial == null ? null : control.offMaterial.name, on = control.onMaterial == null ? null : control.onMaterial.name;
            control.meshRend = screen == null || off == null ? null : screen.GetComponentsInChildren<MeshRenderer>(true).FirstOrDefault(r => r.sharedMaterial != null && r.sharedMaterial.name is var name && (name == off || name == on));
        }

        public static LightSwitch MainOf(LightSwitch one) => one.field_Public_LightSwitch_0 is { } main && main != null ? main : one;

        /// <summary>Its switch, or the main one of its circuit, is on and the fuse is whole.</summary>
        public static bool IsOn(LightSwitch one) => one.prop_Boolean_0;
        /// <summary>How strong the light of the thunder has to be for the game to count it as a flash.</summary>
        public static float FlashFrom(RandomWeather weather) => weather.prop_Single_0;

        /// <returns>What is wrong with the switches, or nothing.</returns>
        public static string WrongWires(List<LightSwitch> all)
        {
            int gone = all.Count(s => s == null), same = all.Where(s => s != null).Select(s => s.GetInstanceID()).Distinct().Count();
            int loose = all.Count(s => s != null && (s.field_Public_LevelRoom_0 == null || MainOf(s) != s && MainOf(s).field_Public_LightSwitch_0 != null));
            int ids = all.Where(s => s != null).Select(s => s.GetComponent<PhotonView>()).Where(v => v != null).Select(v => v.sceneViewId).Distinct().Count();
            return gone > 0 ? $"{gone} switches are gone" : same != all.Count ? "a switch is in the list twice" : loose > 0 ? $"{loose} without a room or a main switch" : ids != all.Count ? $"only {ids} network IDs" : "";
        }

        public static void SetRoom(LightSwitch lightSwitch, LevelRoom room) => lightSwitch.field_Public_LevelRoom_0 = room;

        /// <summary>The game fades the probes with the switch. Both lists belong together, number by number.</summary>
        /// <param name="of">How many switches together give the strength.</param>
        public static void WireProbes(LightSwitch lightSwitch, List<ReflectionProbe> all, int of)
        {
            var probes = new Il2CppSystem.Collections.Generic.List<ReflectionProbe>();
            var strengths = new Il2CppSystem.Collections.Generic.List<float>();
            foreach (ReflectionProbe probe in all)
            {
                probes.Add(probe);
                strengths.Add(ProbeStrength / of);
            }
            lightSwitch.field_Public_List_1_ReflectionProbe_0 = probes;
            lightSwitch.field_Public_List_1_Single_0 = strengths;
        }
    }
}
