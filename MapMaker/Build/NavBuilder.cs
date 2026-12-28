using Il2Cpp;
using MapMaker.Data;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace MapMaker.Build
{
    /// <summary>Builds where the ghost can walk and where the bone can lie, with the settings of Test_Level's own two surfaces.</summary>
    internal static class NavBuilder
    {
        private const int GhostAgent = 0, BoneAgent = 1479372276, BoneArea = 3, NotWalkable = 1;
        /// <summary>Higher than this above the floor of a room is no floor: furniture, or what stands on it.</summary>
        public const float OffTheFloor = 0.3f;
        public const int GhostLayers = 100675585;
        private const int BoneLayers = 930099207;

        /// <summary>Only what is part of the house counts, so the ground outside is never a place to walk or to lie.</summary>
        public static void Build(Transform house, MapData map)
        {
            Physics.SyncTransforms(); // the building was made just now
            // The top of a ceiling is as flat as a floor: in a match the ghost hunted up there, and the bone could lie there.
            for (int n = 0; n < house.childCount; n++)
            {
                GameObject part = house.GetChild(n).gameObject;
                if (part.name != nameof(BlockKind.Ceiling)) continue;
                NavMeshModifier off = part.AddComponent<NavMeshModifier>();
                off.overrideArea = true;
                off.area = NotWalkable;
            }
            // The same for all that is higher than a floor, such as the seat of a couch: the game puts the ghost on the nearest place
            // it could walk, also when there is no way from there.
            var above = new GameObject("Above the floor");
            above.transform.SetParent(house, false);
            foreach (RoomData room in map.Rooms)
            {
                if (Stairs.IsBeside(map, room)) continue; // its steps are higher too, and its furniture has its own
                float low = Layout.BaseOf(room.Floor) + OffTheFloor, high = Layout.BaseOf(room.Floor) + Layout.Height;
                Close(above, above.transform.InverseTransformPoint(new Vector3(room.MiddleX, (low + high) / 2f, room.MiddleZ)), new Vector3(room.Width, high - low, room.Depth));
            }
            Surface(house, "Ghost navmesh", GhostAgent, 0, GhostLayers, 0.05f);
            foreach (ItemData item in map.Items)
            {
                // The bone may not lie where players hide, or in what comes when the game blocks that, or unseen in something without colliders.
                if (!(Handling.Goes(item) && item.Y < OffTheFloor) && !Hideout.Is(item) && (item.Only == HideState.Always || item.Y > Solid.OverHead)) continue;
                var (w, _, d) = Layout.SizeOf(item);
                var place = new GameObject("No bone");
                place.transform.SetParent(above.transform, false);
                place.transform.SetPositionAndRotation(new Vector3(item.X, Layout.BaseOf(item.Floor), item.Z), Quaternion.Euler(0f, item.Angle, 0f));
                Close(place, new Vector3(0f, Layout.Height / 2f - 0.1f, 0f), new Vector3(w, Layout.Height, d));
            }
            Surface(house, "Bone navmesh", BoneAgent, BoneArea, BoneLayers, 0.083f);
            Object.DestroyImmediate(above);
        }

        /// <summary>Nothing in this box can be walked on. A collider alone is hollow for the engine: inside a big one it found floor again.</summary>
        public static void Close(GameObject on, Vector3 middle, Vector3 size)
        {
            NavMeshModifierVolume closed = on.AddComponent<NavMeshModifierVolume>();
            closed.center = middle;
            closed.size = size;
            closed.area = NotWalkable;
        }

        /// <summary>A hole in the walking area while it is there, with the numbers of the game's hiding places.</summary>
        public static NavMeshObstacle Carve(GameObject on, Vector3 middle, Vector3 size)
        {
            NavMeshObstacle hole = on.AddComponent<NavMeshObstacle>();
            hole.shape = NavMeshObstacleShape.Box;
            hole.center = middle;
            hole.size = size;
            hole.carving = true;
            hole.carveOnlyStationary = true;
            hole.carvingMoveThreshold = 0.1f;
            hole.carvingTimeToStationary = 0.5f;
            return hole;
        }

        /// <summary>Rooms with something to walk on above their ceiling.</summary>
        public static string AboveCeilings(MapData map) => string.Join(", ", map.Rooms.FindAll(r =>
            Layout.RoomAt(map, r.MiddleX, r.MiddleZ, r.Floor + 1) == null // or that is the floor of the next storey
            && NavMesh.SamplePosition(new Vector3(r.MiddleX, Layout.BaseOf(r.Floor) + Layout.Height + 0.1f, r.MiddleZ), out NavMeshHit hit, 1f, NavMesh.AllAreas) && hit.position.y > Layout.BaseOf(r.Floor) + Layout.Height - 0.5f
            && Layout.RoomAt(map, hit.position.x, hit.position.z, r.Floor + 1) == null).ConvertAll(r => r.Name));

        private static void Surface(Transform house, string name, int agent, int area, int layers, float voxel)
        {
            NavMeshSurface surface = house.gameObject.AddComponent<NavMeshSurface>();
            surface.agentTypeID = agent;
            surface.defaultArea = area;
            surface.layerMask = layers;
            surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
            surface.collectObjects = CollectObjects.Children;
            surface.overrideVoxelSize = true;
            surface.voxelSize = voxel;
            surface.BuildNavMesh();
            if (surface.navMeshData == null) Core.Fail($"{name}: nothing was built");
        }

        /// <summary>Test_Level None brings the navmesh of the houses that aren't there any more.</summary>
        public static void SwitchOffGameNavMesh(string sceneName)
        {
            int off = 0;
            foreach (GameObject root in SceneManager.GetSceneByName(sceneName).GetRootGameObjects())
            {
                foreach (NavMeshAdder adder in root.GetComponentsInChildren<NavMeshAdder>(true)) { adder.enabled = false; off++; }
                foreach (NavMeshSurface surface in root.GetComponentsInChildren<NavMeshSurface>(true)) { surface.enabled = false; off++; }
            }
            Core.Log($"Switched off {off} navmesh part(s) of {sceneName}");
        }
    }
}
