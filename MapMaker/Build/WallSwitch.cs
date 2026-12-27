using System.Linq;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MapMaker.Data;
using MapMaker.Game;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// Makes a light switch that clicks and whose lever goes up and down. Test_Level's own wall switch does neither: it
    /// has no sounds and is one solid model. Its floor lamp has a complete switch, so that is the base; the model
    /// comes from the wall switch, cut into a plate and a lever.
    /// </summary>
    internal static class WallSwitch
    {
        private const int Points = 44, LeverPoints = 32, LeverCorners = 54; // the model in 0.21.1.0
        private const int Default = 0, Fingerprints = 7, Noise = 16;
        private const float OffWall = 0.009f; // the usual one hangs a centimetre before the wall; one with a thick plate would float
        // Where the lever turns, in the model: the middle of its foot, on the plate.
        private static readonly Vector3 Pivot = new(0f, -0.0006f, 0.0094f);

        /// <returns>An original to copy, turned as Test_Level's: it faces east.</returns>
        public static GameObject Make(Cloner cloner, Transform wallSwitch, Transform floorLamp)
        {
            GameObject made = cloner.Spare(floorLamp.gameObject);
            made.name = "LightSwitch";
            made.layer = Default;
            made.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            made.transform.localScale = Vector3.one;
            Transform sound = Level.Need(made.transform, "Noise Cube");
            for (int n = made.transform.childCount - 1; n >= 0; n--)
                if (made.transform.GetChild(n) is { } child && child != sound) Object.DestroyImmediate(child.gameObject);
            sound.gameObject.layer = Noise;
            foreach (LightSource light in made.GetComponents<LightSource>()) Object.DestroyImmediate(light);
            foreach (Evidence photo in made.GetComponents<Evidence>()) Object.DestroyImmediate(photo);

            BoxCollider plateSize = wallSwitch.GetComponent<BoxCollider>(), hard = made.GetComponent<BoxCollider>();
            (hard.center, hard.size) = (plateSize.center, plateSize.size);

            Mesh model = wallSwitch.GetComponent<MeshFilter>().sharedMesh;
            Material material = wallSwitch.GetComponent<MeshRenderer>().sharedMaterial;
            made.GetComponent<MeshRenderer>().sharedMaterial = material;
            var lever = new GameObject("Switch_lever") { layer = Default };
            lever.transform.SetParent(made.transform, false);
            lever.transform.localPosition = Pivot;
            bool cut = model.isReadable && model.vertexCount == Points;
            if (cut)
            {
                made.GetComponent<MeshFilter>().sharedMesh = Part(model, "MapMaker switch plate", LeverPoints, Points, Vector3.zero, false);
                lever.AddComponent<MeshFilter>().sharedMesh = Part(model, "MapMaker switch lever", 0, LeverPoints, Pivot, true);
                lever.AddComponent<MeshRenderer>().sharedMaterial = material;
            }
            else made.GetComponent<MeshFilter>().sharedMesh = model;

            Transform print = wallSwitch.Find("Small Fingerprint");
            Fingerprint fingerprint = null;
            if (print != null)
            {
                GameObject own = cloner.Spare(print.gameObject);
                own.name = print.name;
                own.transform.SetParent(made.transform, false);
                (own.transform.localPosition, own.transform.localRotation, own.transform.localScale) = (print.localPosition, print.localRotation, print.localScale);
                fingerprint = own.GetComponent<Fingerprint>();
            }

            AudioClip[] clicks = Resources.FindObjectsOfTypeAll<AudioClip>().Where(c => c != null && c.name.StartsWith("Lightswitch ")).ToArray();
            int sounds = GameAccess.SetUpSwitch(made.GetComponent<LightSwitch>(), made.GetComponent<PhotonObjectInteract>(), lever.transform, sound, fingerprint, clicks);
            Core.Log($"CHECK {(cut && sounds > 0 && fingerprint != null ? "OK " : "BAD")} light switch: {(cut ? "the lever moves" : "the model is another one, so the lever doesn't move")}, {clicks.Length} of the game's clicks, {sounds} sound(s) in use{(fingerprint == null ? ", no fingerprint" : "")}");
            return made;
        }

        /// <summary>
        /// The same switch with the look of another map's: that hangs over it and moves its own lever. The scripts and network IDs
        /// stay those of the usual one, and so does everything the game does with it.
        /// </summary>
        /// <param name="usual">What <see cref="Make"/> made.</param>
        /// <param name="piece">On the shelf.</param>
        public static GameObject Dress(Cloner cloner, GameObject usual, GameObject piece, SwitchStyle style)
        {
            Asset asset = style.Asset;
            Quaternion upright = asset.Upright is { } u ? new Quaternion(u.X, u.Y, u.Z, u.W) : throw new System.InvalidOperationException("it has no angle");
            foreach (Collider own in piece.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(own); // the usual one is clicked
            // The middle of its back at 0,0,0; it looks north, as the usual one does before that is turned.
            GameObject look = cloner.Place(piece, "Look", upright, new Vector3(asset.MidX, asset.Bottom + asset.Height / 2f, asset.MidZ + asset.Depth / 2f), Vector3.zero, 180f, 1f);
            GameObject made = cloner.Spare(usual);
            made.name = usual.name;
            foreach (MeshRenderer old in made.GetComponentsInChildren<MeshRenderer>(true)) if (old.gameObject.layer != Fingerprints) old.enabled = false;
            Transform at = made.transform;
            look.transform.SetPositionAndRotation(at.position + at.rotation * (look.transform.position + Vector3.back * OffWall), at.rotation * look.transform.rotation);
            look.transform.SetParent(at, true);

            Transform lever = Level.Need(look.transform, style.Lever);
            lever.localRotation = Quaternion.Euler(style.Off, 0f, 0f);
            GameAccess.SetLever(made.GetComponent<LightSwitch>(), lever, new Vector3(style.Off, 0f, 0f), new Vector3(style.On, 0f, 0f));
            BoxCollider hard = made.GetComponent<BoxCollider>();
            (hard.center, hard.size) = (new Vector3(0f, 0f, asset.Depth / 2f - OffWall), new Vector3(asset.Width, asset.Height, asset.Depth));

            // The fingerprint goes where the other model has its own, or it would be behind the plate.
            Transform print = made.GetComponentInChildren<Fingerprint>(true)?.transform, its = null;
            for (int n = 0; n < look.transform.childCount; n++) if (look.transform.GetChild(n) is var child && child.name.EndsWith("Fingerprint")) its = child;
            if (print == null || its == null) return made;
            print.SetPositionAndRotation(its.position, its.rotation);
            print.localScale = its.localScale;
            for (int n = 0; n < print.childCount; n++)
                if (print.GetChild(n) is var part && its.Find(part.name) is { } like && like != null) (part.localPosition, part.localRotation, part.localScale) = (like.localPosition, like.localRotation, like.localScale);
            return made;
        }

        /// <summary>The model's lever comes first in its lists, the plate after it.</summary>
        private static Mesh Part(Mesh model, string name, int from, int to, Vector3 middle, bool lever)
        {
            Vector3[] points = model.vertices, normals = model.normals;
            Vector4[] tangents = model.tangents;
            Vector2[] uv = model.uv;
            int[] corners = model.triangles;
            var mesh = new Mesh { name = name };
            mesh.vertices = new Il2CppStructArray<Vector3>(points[from..to].Select(p => p - middle).ToArray());
            if (normals.Length == points.Length) mesh.normals = new Il2CppStructArray<Vector3>(normals[from..to]);
            if (tangents.Length == points.Length) mesh.tangents = new Il2CppStructArray<Vector4>(tangents[from..to]);
            if (uv.Length == points.Length) mesh.uv = new Il2CppStructArray<Vector2>(uv[from..to]);
            mesh.triangles = new Il2CppStructArray<int>((lever ? corners[..LeverCorners] : corners[LeverCorners..]).Select(c => c - from).ToArray());
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
