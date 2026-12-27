using System.Linq;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.AI;

namespace MapMaker.Game
{
    /// <summary>Hiding places; read from Tanglewood's, Edgefield's and Willow's scene data.</summary>
    internal static partial class GameAccess
    {
        /// <summary>As the doors of the game's blocked closets: 3 is "permanent". Before the door wakes up.</summary>
        public static void LockForGood(Door door)
        {
            door.field_Public_Boolean_0 = true;
            door.field_Public_EnumPublicSealedvaNoMaSePe5vUnique_0 = (EnumPublicSealedvaNoMaSePe5vUnique)3;
        }

        public static void WireObstacle(DynamicNavMeshObstacle keeper, NavMeshObstacle hole)
        {
            keeper.navMeshObstacle = hole;
            keeper.targetActivity = true;
            DebouncerFilter wait = keeper.keepAvailable;
            wait.delay = 1.0;
            keeper.keepAvailable = wait;
        }

        /// <summary>A place without doors.</summary>
        public static void WireSpot(HidingSpot spot, DynamicNavMeshObstacle keeper) => spot.field_Public_List_1_DynamicNavMeshObstacle_0.Add(keeper);

        /// <param name="open">Goes when the place is blocked.</param>
        /// <param name="shut">Comes instead.</param>
        public static void WireZone(BlockedZone zone, GameObject open, GameObject shut)
        {
            zone.randomBlocker = true;
            zone.randomCover = false;
            zone.field_Public_Il2CppReferenceArray_1_Block_0 = GameArray.Of<BlockedZone.Block>(new[] { Part(shut) });
            zone.field_Public_Il2CppReferenceArray_1_Block_1 = GameArray.Of<BlockedZone.Block>(new[] { Part(open) });
            // Only for the monkey paw's wish, with which a blocked place slowly fades away. It copies this one.
            Renderer look = shut.GetComponentInChildren<MeshRenderer>(true);
            if (look == null) look = open.GetComponentInChildren<MeshRenderer>(true);
            if (look == null) look = zone.transform.parent.GetComponentInChildren<MeshRenderer>(); // an own place can have nothing but invisible walls
            if (look != null) zone.fadeMaterial = look.sharedMaterial;
        }

        private static BlockedZone.Block Part(GameObject of)
        {
            Renderer[] looks = of.GetComponentsInChildren<MeshRenderer>(true).Select(r => (Renderer)r).ToArray();
            return new BlockedZone.Block { clutterObject = of, allRenderers = GameArray.Of<Renderer>(looks) };
        }

        /// <summary>One of the game's places has a second, empty one.</summary>
        public static bool CanBlock(BlockedZone zone) =>
            (zone.field_Public_Il2CppReferenceArray_1_Block_0?.Length ?? 0) + (zone.field_Public_Il2CppReferenceArray_1_Block_1?.Length ?? 0) > 0;

        /// <summary>What it needs to be blocked is still there; without that the game would stop at this one, and block none after it.</summary>
        public static bool IsWhole(BlockedZone zone)
        {
            foreach (Il2CppReferenceArray<BlockedZone.Block> parts in new[] { zone.field_Public_Il2CppReferenceArray_1_Block_0, zone.field_Public_Il2CppReferenceArray_1_Block_1 })
            {
                if (parts == null) return false;
                for (int n = 0; n < parts.Length; n++) if (parts[n] == null || parts[n].clutterObject == null) return false;
            }
            return true;
        }

        public static void Block(BlockedZone zone) => zone.BlockZone(0, 0);

        public static bool IsBlocked(BlockedZone zone) => zone.field_Public_Boolean_0;

        public static void WireHiding(LevelController level, BlockedZone[] zones, (int high, int medium, int low) blocked)
        {
            level.field_Public_Il2CppReferenceArray_1_BlockedZone_0 = GameArray.Of<BlockedZone>(zones);
            level.intermediateZonesBlocked = blocked.high;
            level.proZonesBlocked = blocked.medium;
            level.nightmareZonesBlocked = blocked.low;
        }

        /// <summary>The chosen difficulty's "amount of hiding places": 0 none, 1 low, 2 medium, 3 high, 4 very high; -1 when it isn't known.</summary>
        public static int HidingSetting
        {
            get
            {
                Difficulty chosen = LevelValues.field_Private_Static_LevelValues_0?.field_Public_Difficulty_0;
                return chosen == null ? -1 : (int)chosen.amountOfHidingPlaces;
            }
        }
    }
}
