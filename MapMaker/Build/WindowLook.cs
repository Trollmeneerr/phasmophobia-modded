using System;
using Il2Cpp;
using MapMaker.Data;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// Gives a window of Test_Level another look: that of another window of the game, its own on its side, or with bars. Its own
    /// scripts stay and do everything: rain, the ghost's knocking, fingerprints and stopping players; only its frame and glass
    /// aren't seen any more.
    /// </summary>
    internal static class WindowLook
    {
        private const int Fingerprints = 7, Transparent = 2500;
        private static Material _iron;

        /// <summary>The look of another map's window, around its own middle.</summary>
        /// <param name="piece">On the shelf.</param>
        public static GameObject Of(Cloner cloner, GameObject piece, WindowData style)
        {
            Asset asset = style.Asset;
            Quaternion upright = asset.Upright is { } u ? new Quaternion(u.X, u.Y, u.Z, u.W) : throw new InvalidOperationException("it has no angle");
            // The usual window is what players bump into and what the ghost touches.
            foreach (Collider hard in piece.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(hard);
            GameObject look = cloner.Place(piece, asset.Id, upright, new Vector3(asset.MidX, asset.Bottom, asset.MidZ), Vector3.zero, 0f, 1f);
            foreach (MeshRenderer part in look.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!part.enabled && Windows.SwitchesOn(asset.Pack, part.name) && !OfShutters(part.transform, look.transform)) part.enabled = true;
                // The moon has to come through the glass.
                Material material = part.sharedMaterial;
                if (material != null && material.renderQueue > Transparent) part.shadowCastingMode = ShadowCastingMode.Off;
            }
            var holder = new GameObject("Look");
            holder.transform.position = new Vector3(0f, asset.Height / 2f, 0f);
            look.transform.SetParent(holder.transform, true);
            return holder;
        }

        /// <summary>Only what is seen of a working window, around its own middle.</summary>
        /// <param name="window">As big as in the game.</param>
        /// <param name="faces">How it is turned in its wall.</param>
        public static GameObject Twin(GameObject window, WindowData style, float faces)
        {
            var holder = new GameObject("Look");
            holder.transform.SetPositionAndRotation(window.transform.position + Vector3.up * (style.Height / 2f - style.Under), Quaternion.Euler(0f, faces, 0f));
            foreach (MeshRenderer own in window.GetComponentsInChildren<MeshRenderer>(true))
            {
                MeshFilter model = own.GetComponent<MeshFilter>();
                if (model == null || !own.enabled || !own.gameObject.activeSelf || own.gameObject.layer == Fingerprints || own.GetComponentInParent<WeatherObject>(true) != null) continue;
                var twin = new GameObject(own.name) { layer = own.gameObject.layer };
                twin.transform.SetPositionAndRotation(own.transform.position, own.transform.rotation);
                twin.transform.localScale = own.transform.lossyScale;
                twin.transform.SetParent(holder.transform, true);
                twin.AddComponent<MeshFilter>().sharedMesh = model.sharedMesh;
                MeshRenderer look = twin.AddComponent<MeshRenderer>();
                look.sharedMaterials = own.sharedMaterials;
                look.shadowCastingMode = own.shadowCastingMode;
            }
            Game.LightFix.NotTheTrucks(holder);
            return holder;
        }

        /// <param name="window">A working copy that is in its place already, as big as asked for.</param>
        /// <param name="look">From one of the two above; null: the window keeps its own, and only gets bars.</param>
        /// <param name="middle">Of the window in its wall.</param>
        /// <param name="paint">For bars that aren't iron; null when it has none.</param>
        public static void Hang(GameObject window, GameObject look, WindowData style, WallPart part, WindowSize size, Vector3 middle, float faces, Material paint)
        {
            bool side = part.Roll % 2 == 1;
            float width = side ? size.Height : size.Width, height = side ? size.Width : size.Height, border = style.Bars?.Border ?? 0f;
            var holder = new GameObject("Look");
            if (look != null)
            {
                // The same glass is in the same place when it is only turned, so the drops on it stay.
                foreach (MeshRenderer old in window.GetComponentsInChildren<MeshRenderer>(true)) if (old.gameObject.layer != Fingerprints && (style.Asset != null || old.GetComponentInParent<WeatherObject>(true) == null)) old.enabled = false;
                look.transform.SetParent(holder.transform, false);
                look.transform.localPosition = Vector3.zero;
                look.transform.localRotation = Quaternion.identity;
                look.transform.localScale = new Vector3((width - 2f * border) / (style.Width - 2f * border), (height - 2f * border) / (style.Height - 2f * border), 1f);
            }
            if (style.Bars is { } bars) Bars(holder.transform, bars, style, width, height, bars.Iron ? Iron(paint) : paint);

            // The window is stretched: on its side the look has the other one of the two against it.
            Vector3 stretched = window.transform.lossyScale;
            Quaternion turned = Quaternion.Euler(0f, faces, 0f) * Quaternion.Euler(0f, 0f, 90f * part.Roll) * Quaternion.Euler(0f, part.Back ? 180f : 0f, 0f);
            holder.transform.SetParent(window.transform, false);
            holder.transform.position = middle;
            holder.transform.rotation = turned;
            holder.transform.localScale = new Vector3((part.Mirror ? -1f : 1f) / (side ? stretched.y : stretched.x), 1f / (side ? stretched.x : stretched.y), 1f / stretched.z);
        }

        private static void Bars(Transform parent, WindowBars bars, WindowData style, float width, float height, Material material)
        {
            float edge = bars.Border, inWidth = width - 2f * edge, inHeight = height - 2f * edge, wider = inWidth / (style.Width - 2f * edge), higher = inHeight / (style.Height - 2f * edge);
            void Bar(float x, float y, float w, float h)
            {
                var bar = new GameObject("Bar");
                bar.transform.SetParent(parent, false);
                bar.transform.localPosition = new Vector3(x, y, 0f);
                bar.transform.localScale = new Vector3(w, h, bars.Depth);
                bar.AddComponent<MeshFilter>().sharedMesh = Boxes.Unit;
                bar.AddComponent<MeshRenderer>().sharedMaterial = material;
            }
            // A little shorter than the window: the ends stay inside its frame.
            foreach (var (at, wide) in bars.Upright) Bar(at * wider, 0f, wide, inHeight - 0.02f);
            foreach (var (at, wide) in bars.Level) Bar(0f, at * higher - inHeight / 2f, inWidth - 0.02f, wide);
            if (edge > 0f)
                foreach (int s in new[] { -1, 1 })
                {
                    Bar(s * (inWidth + edge) / 2f, 0f, edge, height);
                    Bar(0f, s * (inHeight + edge) / 2f, inWidth, edge);
                }
            Game.LightFix.NotTheTrucks(parent.gameObject);
        }

        /// <summary>Made once, and used by all bars of all houses.</summary>
        private static Material Iron(Material like)
        {
            if (_iron == null && like != null)
            {
                _iron = new Material(like) { name = "MapMaker iron", hideFlags = HideFlags.HideAndDontSave };
                foreach (string color in new[] { "_BaseColor", "_Color" }) if (_iron.HasProperty(color)) _iron.SetColor(color, new Color(0.06f, 0.06f, 0.065f));
            }
            return _iron;
        }

        /// <summary>A print in what hangs over a window would always be there, whatever the ghost is. The real one is on the window itself.</summary>
        public static bool HasPrint(GameObject window)
        {
            Transform look = window.transform.Find("Look");
            if (look == null) return false;
            foreach (MeshRenderer part in look.GetComponentsInChildren<MeshRenderer>(true)) if (part.enabled && part.name.Contains(Windows.Print)) return true;
            return false;
        }

        private static bool OfShutters(Transform part, Transform top)
        {
            for (Transform t = part; t != null && t != top; t = t.parent) if (t.name.Contains("Shutter")) return true;
            return false;
        }
    }
}
