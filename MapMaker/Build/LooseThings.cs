using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MapMaker.Build
{
    /// <summary>
    /// Things that can be picked up leave their house as soon as the level wakes up (the game's Prop.Awake). They are
    /// put back in it here, so that they can be found and copied, and go away together with the old houses.
    /// </summary>
    internal sealed class LooseThings
    {
        private const float HousesFrom = 7f; // the truck's things, the cursed items and the bone are all west of this
        // Pairs that belong in one holder; the catalogue has the pair.
        private static readonly Dictionary<string, string> Holders = new()
        {
            ["BootsLeft"] = "Boots", ["BootsRight"] = "Boots", ["HeelLeft"] = "Heels", ["HeelRight"] = "Heels"
        };
        private readonly Transform _inside, _holder;

        public int Found { get; }

        public LooseThings(Scene scene, Transform inside, Transform props)
        {
            _inside = inside;
            _holder = new GameObject("MapMaker Loose").transform;
            _holder.SetParent(props, false);
            var loose = new List<Transform>();
            Transform dumbbell = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.transform.position.x < HousesFrom) continue;
                // Spare equipment and the breaker's door can be here too, and have to stay.
                if (root.GetComponent<Prop>() == null || root.GetComponent<Equipment>() != null)
                {
                    if (!root.name.StartsWith("---")) Core.Log($"Left alone: {root.name}");
                    continue;
                }
                loose.Add(root.transform);
                if (root.name == "Dumbell TGL") dumbbell = root.transform;
            }
            foreach (Transform one in loose)
            {
                Transform to = Holders.TryGetValue(one.name, out string pair) ? props.Find("Row_1/" + pair) : null;
                if (to == null && dumbbell != null && one != dumbbell && one.name.StartsWith("Weight")
                    && Vector3.Distance(one.position, dumbbell.position) < 0.3f) to = dumbbell;
                one.SetParent(to != null ? to : _holder, true);
            }
            Found = loose.Count;
        }

        /// <summary>The original at a path of the catalogue; when it had left, by its name.</summary>
        public Transform Find(string path) => _inside.Find(path) ?? _holder.Find(path.Substring(path.LastIndexOf('/') + 1));
    }
}
