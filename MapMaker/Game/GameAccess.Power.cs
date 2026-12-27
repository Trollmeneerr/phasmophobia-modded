using Il2Cpp;
using UnityEngine;

namespace MapMaker.Game
{
    internal static partial class GameAccess
    {
        public static bool IsPowerOn
        {
            get
            {
                LevelController level = LevelController.field_Public_Static_LevelController_0;
                FuseBox breaker = level != null ? level.field_Public_FuseBox_0 : null;
                return breaker != null && breaker.field_Public_Boolean_0;
            }
        }

        /// <summary>What the player's own answer to "the power is on" does: without it no tape plays. (Custom Cassettes has the same for maps without this mod.)</summary>
        /// <returns>False when it has power already.</returns>
        public static bool GivePower(CassettePlayer player)
        {
            // Its three switches, in the order of the class: open, powered, has a tape. There is no tape in it at the start.
            if (player.field_Private_Boolean_1) return false;
            player.field_Private_Boolean_1 = true;
            if (player.cassetteAudioSource != null) player.cassetteAudioSource.enabled = true;
            player.field_Public_UnityEvent_1_Boolean_0?.Invoke(true);
            return true;
        }

        public static void GivePower(ReactToFuseboxState thing)
        {
            if (thing.events == null) return;
            foreach (var answer in thing.events) answer?.Invoke(true);
        }
    }
}
