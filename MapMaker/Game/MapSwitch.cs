using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using UnityEngine;

namespace MapMaker.Game
{
    /// <summary>Lets the game's own maps point to Test_Level for a while. Only in memory: nothing is saved.</summary>
    internal static class MapSwitch
    {
        private static readonly Dictionary<int, (Map map, string scene)> Original = new();

        public static void Apply()
        {
            Map[] maps = Resources.FindObjectsOfTypeAll<Map>().Where(m => m != null && !string.IsNullOrEmpty(m.sceneName)).ToArray();
            int changed = 0;
            foreach (Map map in maps)
            {
                if (map.sceneName.EndsWith(Build.MapBuilder.BaseScene)) continue;
                Original.TryAdd(map.GetInstanceID(), (map, map.sceneName));
                int slash = map.sceneName.LastIndexOf('/'); // the game writes "Scenes/Name"
                map.sceneName = map.sceneName[..(slash + 1)] + Build.MapBuilder.BaseScene;
                changed++;
            }
            if (changed > 0) Core.Log($"{changed} map(s) now load the custom map");
        }

        /// <summary>The scene a map really belongs to.</summary>
        public static string SceneOf(Map map) => Original.TryGetValue(map.GetInstanceID(), out var old) ? old.scene : map.sceneName;

        public static void Restore()
        {
            foreach (var (map, scene) in Original.Values)
                if (map != null) map.sceneName = scene;
            if (Original.Count > 0) Core.Log("The game's own maps are back");
            Original.Clear();
        }
    }
}
