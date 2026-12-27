using System;
using HarmonyLib;
using Il2Cpp;

namespace MapMaker.Game
{
    /// <summary>
    /// Putting equipment down, as read from Equipment.IsPlaceable: a line of sight finds the surface, whose layer has to be in
    /// the item's second mask, and then a box as big as the item may touch nothing of its first mask. The first mask stays as it
    /// is: with it the game also finds the slot for a tape in the cassette player, and nothing is put into something else.
    /// </summary>
    internal static partial class GameAccess
    {
        // "Default", and "Cabinets": small things that stand still. A camera may be put on both, a crucifix only on the first.
        private const int Furniture = 1 << 0, StandsStill = 1 << 29;

        /// <summary>For the check: equipment that can be put on more than the game says.</summary>
        public static int PlacedFreely { get; private set; }
        public static bool PlacingFailed { get; private set; }

        public static void ForgetEquipment() => (PlacedFreely, PlacingFailed) = (0, false);

        /// <summary>Once for each item, when its level loads. Only on custom maps.</summary>
        [HarmonyPatch(typeof(Equipment), nameof(Equipment.Awake))]
        private static class EquipmentWakes
        {
            private static void Postfix(Equipment __instance)
            {
                if (Core.Playing == null || PlacingFailed) return;
                try
                {
                    // Not for what can't be put down at all, or only on the floor, such as salt.
                    int on = __instance.field_Protected_LayerMask_1.value;
                    if ((on & Furniture) == 0 || (on & StandsStill) != 0) return;
                    __instance.field_Protected_LayerMask_1 = on | StandsStill;
                    PlacedFreely++;
                }
                catch (Exception ex)
                {
                    PlacingFailed = true;
                    Core.Fail("Equipment can't be placed on small things: " + ex.Message);
                }
            }
        }
    }
}
