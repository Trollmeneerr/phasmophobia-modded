using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MapMaker.Data;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.World
{
    /// <summary>The pictures of the assets, made from the file in the mod when they are first shown; the ones not used longest go first.</summary>
    internal static class Pictures
    {
        private const int Most = 400, PerFrame = 8, MostFaults = 5;
        private sealed class Made { public string Id; public Texture2D Picture; public int Used; }

        private static readonly Dictionary<string, LinkedListNode<Made>> ById = new(StringComparer.Ordinal);
        private static readonly LinkedList<Made> Order = new(); // last used at the end
        private static readonly HashSet<string> None = new(StringComparer.Ordinal);
        private static PictureFile _file;
        private static bool _opened;
        private static int _frame, _thisFrame, _faults;

        private static readonly Dictionary<string, Texture2D> Icons = new(StringComparer.Ordinal);
        private static PictureFile _icons;
        private static bool _noIcons;

        /// <summary>One of the white icons in Data/ui. They are small and few, so they stay.</summary>
        public static Texture2D Icon(string name)
        {
            if (Icons.TryGetValue(name, out Texture2D icon) && (icon is null || icon != null)) return icon;
            if (_noIcons) return null;
            try
            {
                _icons ??= new PictureFile(typeof(Pictures).Assembly.GetManifestResourceStream("MapMaker.icons.bin"));
                byte[] png = _icons.Get("icon." + name) ?? throw new InvalidDataException("it isn't in the mod");
                icon = new Texture2D(2, 2, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                if (!ImageConversion.LoadImage(icon, new Il2CppStructArray<byte>(png), true)) throw new InvalidDataException("the engine can't read it");
            }
            catch (Exception ex)
            {
                icon = null;
                _noIcons = _icons == null;
                Core.Fail($"CHECK BAD the icon \"{name}\" doesn't work: {ex.Message}");
            }
            return Icons[name] = icon;
        }

        /// <summary>The mod has a picture with this name.</summary>
        public static bool Has(string id)
        {
            if (!_opened) Open();
            return _file != null && _file.Has(id) && !None.Contains(id);
        }

        /// <returns>Null when there is no picture of it, or not yet.</returns>
        public static Texture2D Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (Maps.TryGetValue(id, out Made map)) { map.Used = Time.frameCount; return map.Picture; }
            if (id.StartsWith(Editor.EditorSession.PhotoId, StringComparison.Ordinal)) return EditorWorld.PhotoOf(id);
            if (id == Editor.EditorSession.TruckMapId) return Build.TruckMap.Shown;
            if (!_opened) Open();
            if (_file == null || None.Contains(id)) return null;
            if (ById.TryGetValue(id, out var node))
            {
                if (node.Value.Picture != null)
                {
                    node.Value.Used = Time.frameCount;
                    if (node.Next != null) { Order.Remove(node); Order.AddLast(node); }
                    return node.Value.Picture;
                }
                Order.Remove(node); // the engine threw it away
                ById.Remove(id);
            }
            if (_frame != Time.frameCount) (_frame, _thisFrame) = (Time.frameCount, 0);
            if (_thisFrame++ >= PerFrame) return null;
            Texture2D picture = Make(id);
            if (picture == null) return null;
            while (ById.Count >= Most && Order.First.Value.Used < _frame)
            {
                Made old = Order.First.Value;
                if (old.Picture != null) Object.Destroy(old.Picture);
                Order.RemoveFirst();
                ById.Remove(old.Id);
            }
            ById[id] = Order.AddLast(new Made { Id = id, Picture = picture, Used = _frame });
            return picture;
        }

        /// <returns>One that stays until the caller destroys it; null when there is no picture of it.</returns>
        public static Texture2D Lasting(string id) => Has(id) ? Make(id) : null;

        // ── Of maps, for the list in the lobby ──
        private const int MostMaps = 60; // about 20 MB; a screen shows 12
        private static readonly Dictionary<string, Made> Maps = new(StringComparer.Ordinal);

        public static bool HasMap(string id) => Maps.ContainsKey(id);

        /// <summary>Stays until <see cref="ForgetMaps"/>, or until there are too many and it wasn't shown for the longest time.</summary>
        public static void AddMap(string id, MapImage image)
        {
            if (Maps.ContainsKey(id)) return;
            if (Maps.Count >= MostMaps)
            {
                Made old = null;
                foreach (Made made in Maps.Values) if (old == null || made.Used < old.Used) old = made;
                if (old.Picture != null) Object.Destroy(old.Picture);
                Maps.Remove(old.Id);
            }
            Maps[id] = new Made { Id = id, Picture = Build.TruckMap.Texture(image), Used = Time.frameCount };
        }

        public static void ForgetMaps()
        {
            foreach (Made map in Maps.Values) if (map.Picture != null) Object.Destroy(map.Picture);
            Maps.Clear();
        }

        private static void Open()
        {
            _opened = true;
            try
            {
                Stream stream = typeof(Pictures).Assembly.GetManifestResourceStream("MapMaker.pictures.bin");
                if (stream == null) { Core.Log("There are no pictures of the assets in this version"); return; }
                _file = new PictureFile(stream);
                Core.Log($"CHECK {(_file.Count > 0 ? "OK " : "BAD")} pictures of assets: {_file.Count} in the mod");
            }
            catch (Exception ex) { Core.Fail("CHECK BAD the pictures of the assets can't be read: " + ex.Message); }
        }

        private static Texture2D Make(string id)
        {
            Texture2D picture = null;
            try
            {
                byte[] jpg = _file.Get(id);
                if (jpg == null) { None.Add(id); return null; }
                // Kept out of the scenes, or the next one to load would take it away.
                picture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                if (ImageConversion.LoadImage(picture, new Il2CppStructArray<byte>(jpg), true))
                {
                    if (ById.Count == 0) Core.Log($"CHECK {(picture.width > 8 ? "OK " : "BAD")} first picture of an asset: \"{id}\", {picture.width} x {picture.height}");
                    return picture;
                }
                throw new InvalidDataException("the engine can't read it");
            }
            catch (Exception ex)
            {
                None.Add(id);
                if (picture != null) Object.Destroy(picture);
                if (++_faults <= MostFaults) Core.Fail($"CHECK BAD the picture of \"{id}\" doesn't work: {ex.Message}");
                if (_faults == MostFaults && ById.Count == 0) _file = null;
                return null;
            }
        }
    }
}
