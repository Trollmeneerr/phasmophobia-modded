using System;
using Il2Cpp;
using MapMaker.Data;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// A garage door that opens. The game only has them as a model, so one of Test_Level's working doors is laid on its side: its
    /// hinge is at the top of the hole then, and its leaf as wide and high as the garage door. Dragging, the lock, the sound, the ghost
    /// and the network stay those of the game. See Tools/HOW-DOORS.md
    /// </summary>
    internal static class GarageDoor
    {
        private const int Fingerprints = 7;
        private const float Slit = 0.01f, Post = 0.0615f, PrintHigh = 1.1f;
        private static readonly Quaternion OnItsSide = Quaternion.Euler(0f, 0f, 90f), Upright = Quaternion.Euler(0f, 0f, -90f);
        private static float Wide => Doors.GarageWide - 2f * Slit;
        private static float High => Layout.DoorHeight - 2f * Slit;

        /// <summary>Changes a door that isn't awake yet: its hinge is made when it wakes up.</summary>
        /// <param name="door">A copy of one of Test_Level's doors, closed.</param>
        public static void LayDown(GameObject door)
        {
            Transform moving = Level.Need(door.transform, "Mesh Manager"), hinge = Level.Need(moving, "Hinges"), solid = Level.Need(door.transform, "Collider Manager");
            BoxCollider leaf = hinge.GetComponent<BoxCollider>();
            if (leaf == null) throw new InvalidOperationException("the door has no leaf");
            Vector3 middle = leaf.center, size = leaf.size, at = hinge.localPosition;
            Vector3 grow = new(High / size.x, Wide / size.y, 1f);
            foreach (Renderer look in moving.GetComponentsInChildren<Renderer>(true)) if (look.gameObject.layer != Fingerprints) look.enabled = false;
            // A house number on the leaf, and so on. What only touches, such as its noise, stays.
            foreach (Collider hard in hinge.GetComponentsInChildren<Collider>(true))
                if (hard.transform != hinge && !hard.isTrigger && hard.gameObject.layer != Fingerprints && hard.name != "Hunt Collider") Object.DestroyImmediate(hard);

            Transform left = Level.Need(solid, "Colliders.1"), right = Level.Need(solid, "Colliders");
            float centre = (left.localPosition.x + right.localPosition.x) / 2f, side = Doors.GarageWide / 2f + Post;
            // Its own x, that went along the wall, goes up now; and its y, that went up, along the wall.
            var pivot = new Vector3(solid.localPosition.x + centre + middle.y * grow.y, Slit + High / 2f - middle.x * grow.x, moving.localPosition.z + at.z);
            moving.localPosition = pivot - OnItsSide * at;
            moving.localRotation = OnItsSide;
            hinge.localScale = Vector3.Scale(hinge.localScale, grow);
            // Now that its hinge lies down it would fall shut.
            if (hinge.GetComponent<HingeDoor>() is { } swing && swing != null) swing.useGravityForDoorMovement = false;

            // The posts, the beam over it and the strips of floor in it.
            left.localPosition = new Vector3(centre - side, left.localPosition.y, left.localPosition.z);
            right.localPosition = new Vector3(centre + side, right.localPosition.y, right.localPosition.z);
            foreach (string name in new[] { "Colliders.2", "Colliders.3", "Colliders.4" })
                if (solid.Find(name) is { } strip && strip != null)
                {
                    strip.localScale = Vector3.Scale(strip.localScale, new Vector3(1f, Doors.GarageWide, 1f)); // it lies on its side, and is a metre long
                    if (name == "Colliders.2") strip.localPosition = new Vector3(strip.localPosition.x, Layout.DoorHeight + Post, strip.localPosition.z);
                }

            // Fingerprints upright and as big as they were, on the middle of the leaf.
            if (hinge.Find("Fingerprint") is not { } print || print == null) return;
            var holder = new GameObject("Prints");
            holder.transform.SetParent(hinge, false);
            Straight(holder.transform, new Vector3((PrintHigh - pivot.y) / grow.x, middle.y, 0f), grow, 1f, 1f);
            Vector3 off = new(0f, 0f, print.localPosition.z), own = print.localScale;
            Quaternion turn = print.localRotation;
            print.SetParent(holder.transform, false);
            (print.localPosition, print.localRotation, print.localScale) = (off, turn, own);
        }

        /// <summary>Hangs what is seen on it.</summary>
        /// <param name="look">Without colliders, with the middle of its underside at 0,0,0 and its width along x.</param>
        /// <param name="wide">How wide it is itself, and how high.</param>
        public static void Hang(GameObject door, GameObject look, float wide, float high)
        {
            Transform hinge = Level.Need(door.transform, "Mesh Manager/Hinges");
            BoxCollider leaf = hinge.GetComponent<BoxCollider>();
            Vector3 middle = leaf != null ? leaf.center : Leaf.middle, size = leaf != null ? leaf.size : Leaf.size;
            var holder = new GameObject("Leaf");
            look.transform.SetParent(holder.transform, true);
            holder.transform.SetParent(hinge, false);
            Straight(holder.transform, new Vector3(middle.x - size.x / 2f, middle.y, middle.z), new Vector3(High / size.x, Wide / size.y, 1f), Wide / wide, High / high);
        }

        /// <summary>The leaf of both doors, for the editor: its copies have no colliders.</summary>
        private static readonly (Vector3 middle, Vector3 size) Leaf = (new(-0.3802f, -0.12f, 0.0261f), new(0.7521f, 1.9795f, 0.0555f));

        /// <summary>Upright again under the hinge, and in metres, but for its own "wide" and "high". Quarter turns only, so nothing is skewed.</summary>
        private static void Straight(Transform part, Vector3 at, Vector3 grow, float wide, float high)
        {
            part.localPosition = at;
            part.localRotation = Upright;
            part.localScale = new Vector3(wide / grow.y, high / grow.x, 1f);
        }
    }
}
