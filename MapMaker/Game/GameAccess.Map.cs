using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace MapMaker.Game
{
    /// <summary>The truck's map.</summary>
    internal static partial class GameAccess
    {
        /// <param name="plans">The game's number of each floor, 0 for the basement and 1 for the ground floor, and its plan.</param>
        public static void SetFloors(MapController map, List<(int number, Transform plan)> plans) =>
            map.allFloors = GameArray.Of<MapController.Floor>(plans.Select(p => Plan(p.number, p.plan)).ToArray());

        /// <summary>Where the game puts a place of the world, measured from the middle of a floor's plan.</summary>
        public static Vector3 OnTruckMap(MapController map, Vector3 place, int number) =>
            map.WorldMapPosToUILocalMapPos(place, (LevelRoom.EnumNPublicSealedvabafisethfosifieiseUnique)number);
    }
}
