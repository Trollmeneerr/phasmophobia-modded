using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MapMaker.Build
{
    /// <summary>The main parts of the game's Test_Level, as they are right after its Awake.</summary>
    internal sealed class Level
    {
        public const string Base = "Test_Level";

        public readonly Scene Scene;
        public readonly Dictionary<string, Transform> Roots = new();
        public readonly Transform Zones, Systems, Inside, TruckArea;

        public Level(string sceneName)
        {
            Scene = SceneManager.GetSceneByName(sceneName);
            foreach (GameObject root in Scene.GetRootGameObjects()) Roots[root.name] = root.transform;
            (Zones, Systems) = (Roots["---ZONES---"], Roots["---SYSTEMS---"]);
            (Inside, TruckArea) = (Need(Zones, "ZONE_Interior"), Need(Zones, "ZONE_OutsideMap/ROOM_TruckTestLvl"));
        }

        /// <summary>What is left of the old houses around the truck.</summary>
        public IEnumerable<Transform> OldBitsByTruck()
        {
            foreach (Transform parent in new[] { TruckArea, TruckArea.Find("_Structure") })
                foreach (Transform t in Children(parent))
                    if (t.name.StartsWith("Perimeter_Walls") || t.name == "Front Door TGL") yield return t;
        }

        public Transform NewRoot(string name)
        {
            var root = new GameObject(name);
            SceneManager.MoveGameObjectToScene(root, Scene);
            return root.transform;
        }

        public static Transform Need(Transform parent, string path) =>
            parent.Find(path) ?? throw new InvalidOperationException($"{Base} has no \"{path}\" in \"{parent.name}\"");

        private static List<Transform> Children(Transform parent)
        {
            var list = new List<Transform>();
            for (int i = 0; parent != null && i < parent.childCount; i++) list.Add(parent.GetChild(i));
            return list;
        }
    }
}
