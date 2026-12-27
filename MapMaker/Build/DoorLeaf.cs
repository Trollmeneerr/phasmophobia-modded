using System;
using MapMaker.Data;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// Gives a door of Test_Level the look of another door of the game. Its own leaf stays and keeps doing everything: swinging,
    /// locking, stopping players and taking fingerprints; it only isn't seen any more. The other leaf hangs on the same hinge.
    /// </summary>
    internal static class DoorLeaf
    {
        private const int Fingerprints = 7;

        /// <param name="door">A copy of one of Test_Level's doors, closed.</param>
        /// <param name="piece">The other leaf, on the shelf.</param>
        /// <param name="own">The measures of the leaf the door has.</param>
        /// <param name="tint">A colour over the leaf, or nothing.</param>
        public static void Hang(Cloner cloner, GameObject door, GameObject piece, Asset leaf, Asset own, string tint)
        {
            Transform hinge = Level.Need(door.transform, "Mesh Manager/Hinges");
            // The usual leaf is what players and the ghost bump into and click on.
            foreach (Collider hard in piece.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(hard);
            GameObject look = cloner.Place(piece, leaf.Id, Turned(leaf), new Vector3(leaf.MidX, leaf.Bottom, leaf.MidZ), Vector3.zero, 0f, 1f, tint: tint);
            foreach (Renderer old in hinge.GetComponentsInChildren<Renderer>(true)) if (old.gameObject.layer != Fingerprints) old.enabled = false;

            // The middle of the underside of both leaves in one place, and the new one as wide and high as the hole.
            var holder = new GameObject("Leaf");
            look.transform.SetParent(holder.transform, true);
            holder.transform.localScale = new Vector3(own.Width / leaf.Width, own.Height / leaf.Height, 1f);
            Quaternion way = hinge.rotation * Quaternion.Inverse(Turned(own));
            if (door.transform.localScale.x < 0f)
            {
                // A mirrored door: the same place and angle as seen from its hinge, which mirrors the leaf too.
                holder.transform.SetParent(hinge, false);
                holder.transform.localRotation = Quaternion.Inverse(Turned(own));
                holder.transform.localPosition = holder.transform.localRotation * new Vector3(own.MidX, own.Bottom, own.MidZ);
                return;
            }
            holder.transform.SetPositionAndRotation(hinge.position + way * new Vector3(own.MidX, own.Bottom, own.MidZ), way);
            holder.transform.SetParent(hinge, true);
        }

        private static Quaternion Turned(Asset leaf) => leaf.Upright is { } u ? new Quaternion(u.X, u.Y, u.Z, u.W) : throw new InvalidOperationException(leaf.Id + " has no angle");
    }
}
