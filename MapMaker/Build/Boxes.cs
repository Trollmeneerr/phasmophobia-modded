using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace MapMaker.Build
{
    /// <summary>What a wall, floor or ceiling looks like and how the game treats it (layer, and tag for footsteps).</summary>
    internal sealed class Look
    {
        public Material Material;
        public int Layer;
        public string Tag = "Untagged";
        /// <summary>How often the texture repeats in a metre.</summary>
        public float PerMetre = 0.5f; // measured on most of the game's walls and floors
        /// <summary>How big the maker of the map wants the pattern; 1 is as in the game.</summary>
        public float Size = 1f;
    }

    /// <summary>Own meshes for the building: any size, textured per metre, and readable, which the navmesh needs.</summary>
    internal static class Boxes
    {
        public static GameObject Add(Transform parent, string name, Vector3 min, Vector3 max, Look look, float foot = 0f)
        {
            var box = new GameObject(name) { layer = look.Layer, tag = look.Tag };
            box.transform.SetParent(parent, false);
            box.transform.position = (min + max) / 2f;
            Vector3 size = max - min;
            box.AddComponent<MeshFilter>().sharedMesh = Mesh(min, size, look.PerMetre, look.Size, foot);
            box.AddComponent<MeshRenderer>().sharedMaterial = look.Material;
            box.AddComponent<BoxCollider>().size = size;
            Game.LightFix.NotTheTrucks(box);
            return box;
        }

        private static Mesh _unit;
        /// <summary>A block of one metre around its own middle, shared by all that use it. Without a collider.</summary>
        public static Mesh Unit
        {
            get
            {
                if (_unit == null) (_unit = Mesh(Vector3.one / -2f, Vector3.one, 1f)).hideFlags = HideFlags.HideAndDontSave;
                return _unit;
            }
        }

        /// <summary>The texture follows the place in the world: it goes on over a door and in the next piece, and a painted lower half stays low.</summary>
        /// <param name="big">How big the pattern is. It grows up from "foot", the height of the floor, so that a skirting board stays down there.</param>
        private static Mesh Mesh(Vector3 min, Vector3 size, float perMetre, float big = 1f, float foot = 0f)
        {
            Vector3 h = size / 2f, place = min + h;
            var points = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            foreach (Vector3 n in new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
            {
                Vector3 up = n.y != 0f ? Vector3.forward : Vector3.up, right = Vector3.Cross(n, up);
                float w = Mathf.Abs(Vector3.Dot(right, size)), t = Mathf.Abs(Vector3.Dot(up, size));
                Vector3 middle = Vector3.Scale(n, h);
                int first = points.Count;
                foreach (var (x, y) in new[] { (-1, -1), (-1, 1), (1, 1), (1, -1) })
                {
                    Vector3 point = middle + right * (x * w / 2f) + up * (y * t / 2f);
                    points.Add(point);
                    normals.Add(n);
                    float across = Vector3.Dot(right, place + point), high = Vector3.Dot(up, place + point), from = n.y == 0f ? foot : 0f;
                    uv.Add(new Vector2(across / big, from + (high - from) / big) * perMetre);
                }
                // Unity shows the side from which the corners go clockwise.
                triangles.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
            }
            var mesh = new Mesh { name = "MapMaker box" };
            mesh.vertices = new Il2CppStructArray<Vector3>(points.ToArray());
            mesh.normals = new Il2CppStructArray<Vector3>(normals.ToArray());
            mesh.uv = new Il2CppStructArray<Vector2>(uv.ToArray());
            mesh.triangles = new Il2CppStructArray<int>(triangles.ToArray());
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
