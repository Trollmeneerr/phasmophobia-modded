using System;
using System.Collections.Generic;
using Il2Cpp;
using MapMaker.Data;
using MapMaker.Editor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// Toilets, washing machines and so on that are only a model in every map of the game. A working one of another map is
    /// put in the same place and made invisible (see <see cref="Works.Lender"/>), with a click as big as the thing that is seen.
    /// </summary>
    internal sealed class Lent
    {
        private const float Around = 0.02f; // a click must hit this before the thing itself
        private const int Props = 21; // can be clicked, and doesn't stop players
        private readonly HouseParts _parts;
        private readonly List<Collider> _spots = new();
        private readonly List<string> _failed = new();

        public Lent(HouseParts parts) => _parts = parts;

        public void Join(ItemData item)
        {
            if (Works.LenderOf(item.Asset) is not { } by) return;
            try
            {
                var (w, h, d) = Layout.SizeOf(item);
                Asset like = Catalog.Get(by.Asset);
                float size = item.Size, top = by.Top > 0f ? by.Top * size : h;
                float wide = by.Wide > 0f ? by.Wide * size : w, deep = by.Deep > 0f ? by.Deep * size : d;
                // A basin hangs from its edge; a bath and everything else stands where the thing stands.
                float foot = by.Top > 0f ? top - like.Height : 0f;
                GameObject copy = _parts.Item(new ItemData { Asset = by.Asset, Floor = item.Floor, X = item.X, Y = item.Y + foot, Z = item.Z, Angle = item.Angle, Mirror = item.Mirror }, true);
                if (copy == null) { _failed.Add($"{item.Asset}: no {by.Asset}"); return; }
                if (by.Fit)
                {
                    // In a holder that is turned as the thing is, so that nothing gets skewed.
                    var holder = new GameObject("Lent to " + item.Asset);
                    holder.transform.SetParent(_parts.Cloner.Parent, false);
                    holder.transform.SetPositionAndRotation(new Vector3(item.X, item.Y + foot + Layout.BaseOf(item.Floor), item.Z), Quaternion.Euler(0f, item.Angle, 0f));
                    copy.transform.SetParent(holder.transform, true);
                    holder.transform.localScale = new Vector3(wide / like.Width, by.Top > 0f ? 1f : h / like.Height, deep / like.Depth);
                }
                Sink sink = copy.GetComponentInChildren<Sink>(true);
                PhotonObjectInteract click = copy.GetComponentInChildren<PhotonObjectInteract>(true);
                Transform water = sink == null ? null : sink.transform.parent;
                foreach (Renderer look in copy.GetComponentsInChildren<Renderer>(true))
                    if (water == null || !look.transform.IsChildOf(water)) look.enabled = false;
                foreach (Light light in copy.GetComponentsInChildren<Light>(true)) light.enabled = false;
                foreach (Rigidbody body in copy.GetComponentsInChildren<Rigidbody>(true)) body.isKinematic = true;
                BoxCollider spot = click == null ? null : click.GetComponent<BoxCollider>();
                foreach (Collider hard in copy.GetComponentsInChildren<Collider>(true))
                    if (spot == null || hard.Pointer != spot.Pointer)
                        if (hard.GetComponent<Noise>() == null && hard.GetComponent<Evidence>() == null && hard.GetComponent<SoundRecorderRecordable>() == null) Object.DestroyImmediate(hard);
                if (spot == null) { _failed.Add($"{item.Asset}: {by.Asset} has no click"); return; }
                spot.gameObject.layer = Props;
                if (Handling.Goes(item)) Solids.GoThrough(copy);
                Transform at = spot.transform;
                Quaternion turned = Quaternion.Euler(0f, item.Angle, 0f);
                // Dirty water has to stay in sight for a photo: of a basin only where its tap is, of a bath its sides.
                var (low, high, back) = sink == null ? (0f, h, 0f) : by.Top > 0f ? (top - 0.02f, top + 0.25f, deep * 0.3f) : (0f, h * 0.7f, 0f);
                float far = back > 0f ? deep * 0.4f : d;
                spot.center = at.InverseTransformPoint(new Vector3(item.X, item.Y + Layout.BaseOf(item.Floor) + (low + high) / 2f, item.Z) + turned * new Vector3(0f, 0f, back));
                Vector3 a = at.InverseTransformVector(turned * new Vector3((back > 0f ? wide : w) + 2f * Around, 0f, 0f)), b = at.InverseTransformVector(new Vector3(0f, high - low + 2f * Around, 0f)), c = at.InverseTransformVector(turned * new Vector3(0f, 0f, far + 2f * Around));
                spot.size = new Vector3(Mathf.Abs(a.x) + Mathf.Abs(b.x) + Mathf.Abs(c.x), Mathf.Abs(a.y) + Mathf.Abs(b.y) + Mathf.Abs(c.y), Mathf.Abs(a.z) + Mathf.Abs(b.z) + Mathf.Abs(c.z));
                spot.enabled = false; // until the ghost's walking area is made
                _spots.Add(spot);
            }
            catch (Exception ex) { _failed.Add($"{item.Asset} ({ex.Message})"); }
        }

        /// <summary>After the walking area is made.</summary>
        public void Done()
        {
            foreach (Collider spot in _spots) spot.enabled = true;
            if (_spots.Count + _failed.Count == 0) return;
            string text = $"things that work with the scripts of another one: {_spots.Count}, {_failed.Count} failed";
            if (_failed.Count == 0) Core.Log("CHECK OK  " + text); else Core.Fail($"CHECK BAD {text}: {World.Packs.Some(_failed)}");
        }
    }
}
