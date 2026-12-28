using System;
using System.Collections.Generic;
using Il2Cpp;
using MapMaker.Data;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// Doors, drawers and lids that the game only has as a model. Each gets an unseen working one of another thing in its place, as
    /// big as itself, and hangs on that: it does the clicking, the swinging, the sound and the network. See <see cref="Leaves"/>.
    /// </summary>
    internal sealed class LentLeaves
    {
        private const int Fingerprints = 7;
        private const float Near = 0.06f; // from where a part should be
        private readonly HouseParts _parts;
        private readonly List<string> _failed = new();
        private int _made;

        public LentLeaves(HouseParts parts) => _parts = parts;

        /// <param name="copy">The thing in the house, in its place.</param>
        public void Join(ItemData item, GameObject copy)
        {
            foreach (Leaf one in Leaves.Of(item.Asset))
            {
                GameObject template = null;
                try
                {
                    Leaf leaf = item.Mirror ? one.Mirrored() : one, lender = Leaves.LenderFor(leaf.Kind);
                    var foot = new Vector3(item.X, item.Y + Layout.BaseOf(item.Floor), item.Z);
                    Quaternion turned = Quaternion.Euler(0f, item.Angle, 0f);
                    Transform part = Find(copy.transform, leaf.Part, foot + turned * V(leaf.Pivot) * item.Size, Near * Mathf.Max(1f, item.Size));
                    if (part == null) { _failed.Add($"{item.Asset}: no {leaf.Part}"); continue; }
                    Asset like = Catalog.Get(lender.Asset);
                    if (World.Packs.Get(like) is not { } piece) { _failed.Add($"{item.Asset}: no {lender.Asset}"); continue; }

                    Leaves.Fit fit = Leaves.FitOf(leaf, lender, item.Size);
                    Quaternion upright = like.Upright is { } u ? new Quaternion(u.X, u.Y, u.Z, u.W) : throw new InvalidOperationException(like.Id + " has no angle"), turn = new(fit.Turn.X, fit.Turn.Y, fit.Turn.Z, fit.Turn.W);
                    template = _parts.Cloner.Spare(piece);
                    Transform door = OnlyTheLeaf(template, lender.Part, V(lender.Pivot) + new Vector3(like.MidX, like.Bottom, like.MidZ), upright);
                    if (door == null) { _failed.Add($"{lender.Asset} has no {lender.Part}"); continue; }
                    // Its size along its own axes. They are square to the thing's, so this skews nothing.
                    Quaternion own = upright * (Quaternion.Inverse(template.transform.rotation) * door.rotation);
                    Vector3 Along(Vector3 axis) { Vector3 way = own * axis; return new Vector3(Mathf.Abs(way.x), Mathf.Abs(way.y), Mathf.Abs(way.z)); }
                    var grow = new Vector3(Vector3.Dot(Along(Vector3.right), V(fit.Grow)), Vector3.Dot(Along(Vector3.up), V(fit.Grow)), Vector3.Dot(Along(Vector3.forward), V(fit.Grow)));
                    door.localScale = Vector3.Scale(door.localScale, grow);
                    // As a lid it would fall shut as soon as it is let go; now it stays where it was left, as doors do.
                    if (leaf.Kind == LeafKind.Lid && door.GetComponent<HingeDoor>() is { } hinge && hinge != null) hinge.useGravityForDoorMovement = false;
                    // The hinge is made when it wakes up, so its size has to be right by then.
                    Vector3 middle = turn * new Vector3(like.MidX, like.Bottom, like.MidZ) - V(fit.Move);
                    GameObject working = _parts.Cloner.Place(template, "Lent to " + item.Asset, turn * upright, middle, foot, item.Angle, 1f);
                    if (Handling.Goes(item)) Solids.GoThrough(working);
                    Transform carrier = Inside(working.transform, lender.Part);

                    foreach (Collider hard in part.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(hard);
                    var holder = new GameObject("Leaf");
                    holder.transform.SetParent(carrier, false);
                    holder.transform.localScale = new Vector3(1f / grow.x, 1f / grow.y, 1f / grow.z);
                    part.SetParent(holder.transform, true);
                    _made++;
                }
                catch (Exception ex) { _failed.Add($"{item.Asset} {one.Part} ({ex.Message})"); }
                finally { if (template != null) Object.DestroyImmediate(template); }
            }
        }

        public void Tell()
        {
            if (_made + _failed.Count == 0) return;
            string text = $"doors, drawers and lids that the game never made open: {_made}, {_failed.Count} stay shut";
            if (_failed.Count == 0) Core.Log("CHECK OK  " + text); else Core.Fail($"CHECK BAD {text}: {World.Packs.Some(_failed)}");
        }

        private static Vector3 V(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

        /// <summary>By its name and its zero point, as a thing can have four of the same.</summary>
        public static Transform Find(Transform top, string name, Vector3 at, float near)
        {
            Transform best = null;
            foreach (Transform t in top.GetComponentsInChildren<Transform>(true))
            {
                if (t == top || !Called(t.name, name) || (t.position - at).magnitude is var away && away >= near) continue;
                (best, near) = (t, away);
            }
            return best;
        }

        private static bool Called(string name, string wanted) => name == wanted || name.StartsWith(wanted, StringComparison.Ordinal) && (name[wanted.Length] is ' ' or '.' or '(');

        private static Transform Inside(Transform top, string name)
        {
            foreach (Transform t in top.GetComponentsInChildren<Transform>(true)) if (t != top && Called(t.name, name) && Works(t)) return t;
            throw new InvalidOperationException("the working door is gone");
        }

        private static bool Works(Transform t) => t.GetComponent<HingeDoor>() != null || t.GetComponent<Drawer>() != null;

        /// <summary>Takes everything off a lender but the one part, and hides that.</summary>
        private static Transform OnlyTheLeaf(GameObject template, string name, Vector3 pivot, Quaternion upright)
        {
            Transform top = template.transform;
            Vector3 at = top.position + top.rotation * (Quaternion.Inverse(upright) * pivot);
            Transform door = Find(top, name, at, Near);
            if (door == null || !Works(door)) return null;
            foreach (Transform t in top.GetComponentsInChildren<Transform>(true))
            {
                if (t == null || t == door || t.IsChildOf(door)) continue;
                if (!door.IsChildOf(t)) { Object.DestroyImmediate(t.gameObject); continue; }
                foreach (Collider hard in t.GetComponents<Collider>()) Object.DestroyImmediate(hard);
                foreach (LODGroup group in t.GetComponents<LODGroup>()) Object.DestroyImmediate(group);
                foreach (Renderer look in t.GetComponents<Renderer>()) look.enabled = false;
            }
            foreach (Renderer look in door.GetComponentsInChildren<Renderer>(true)) if (look.gameObject.layer != Fingerprints) look.enabled = false;
            return door;
        }
    }
}
