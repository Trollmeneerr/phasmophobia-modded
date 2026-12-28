using System;
using Il2Cpp;
using MapMaker.Data;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>Hangs a curtain at a window. It is only seen: players, the ghost and clicks go through it.</summary>
    internal static class CurtainLook
    {
        private const int Fingerprints = 7;
        private const float OffWall = Layout.Half + 0.01f, Furthest = Layout.Half + 0.1f;

        /// <param name="window">In its place already, as big as asked for, and with its look.</param>
        /// <param name="piece">The curtain, on the shelf. It can stand in the house as furniture too, so it stays as it is.</param>
        /// <param name="faces">Which way the inside is.</param>
        public static void Hang(Cloner cloner, GameObject window, WallPart part, CurtainStyle curtain, GameObject piece, float faces)
        {
            Asset asset = curtain.Asset;
            CurtainSize size = Curtains.SizeAt(curtain, part);
            Quaternion upright = asset.Upright is { } u ? new Quaternion(u.X, u.Y, u.Z, u.W) : piece.transform.rotation;
            GameObject look = cloner.Place(piece, asset.Id, upright, new Vector3(asset.MidX, asset.Bottom, asset.MidZ), Vector3.zero, 0f, 1f, true);
            // What makes it rustle goes too, and before the sound it needs.
            foreach (NoiseTrigger own in look.GetComponentsInChildren<NoiseTrigger>(true)) Object.DestroyImmediate(own);
            foreach (Noise own in look.GetComponentsInChildren<Noise>(true)) Object.DestroyImmediate(own);
            foreach (AudioSource own in look.GetComponentsInChildren<AudioSource>(true)) Object.DestroyImmediate(own);
            foreach (Collider own in look.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(own);
            foreach (Transform one in look.GetComponentsInChildren<Transform>(true)) one.gameObject.layer = 0;

            Vector3 inward = Quaternion.Euler(0f, faces, 0f) * Vector3.forward, middle = new(part.X, Layout.BaseOf(part.Floor), part.Z);
            float back = Mathf.Max(BeforeTheFrame(window, middle, inward) + part.CurtainOut, 0.02f); // never through the glass
            var holder = new GameObject("Curtain");
            look.transform.SetParent(holder.transform, true);
            Vector3 stretched = window.transform.lossyScale; // it is a part of the window, but has a size of its own
            holder.transform.SetParent(window.transform, false);
            // At angle 0 it looks south, with its back to the north.
            holder.transform.SetPositionAndRotation(middle + inward * (back + size.Depth / 2f) + Vector3.up * size.Bottom, Quaternion.Euler(0f, faces + 180f, 0f));
            holder.transform.localScale = new Vector3(size.Width / asset.Width / stretched.x, size.Height / asset.Height / stretched.y, size.Depth / asset.Depth / stretched.z);

            // The ghost's print is on the glass: it goes to where the curtain is open, or on a closed one.
            Fingerprint print = window.GetComponentInChildren<Fingerprint>(true);
            if (print == null) return;
            if (curtain.Gap is { } gap) print.transform.position += holder.transform.rotation * new Vector3(gap * size.Width, 0f, 0f);
            else print.transform.position += inward * (back + size.Depth + 0.01f - Vector3.Dot(print.transform.position - middle, inward));
        }

        /// <summary>How far from the middle of the wall it can hang: most frames stick out a little.</summary>
        private static float BeforeTheFrame(GameObject window, Vector3 middle, Vector3 inward)
        {
            float back = OffWall;
            foreach (MeshRenderer frame in window.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!frame.enabled || !frame.gameObject.activeInHierarchy || frame.gameObject.layer == Fingerprints || frame.GetComponentInParent<WeatherObject>(true) != null) continue;
                Bounds around = frame.bounds;
                back = Mathf.Max(back, Vector3.Dot(around.center - middle, inward) + Mathf.Abs(Vector3.Dot(around.extents, inward)));
            }
            return Mathf.Min(back, Furthest);
        }
    }
}
