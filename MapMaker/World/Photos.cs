using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MapMaker.Data;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.World
{
    /// <summary>The pictures that the player took of the maps, read from the folder of each map.</summary>
    internal static class Photos
    {
        private const float Again = 2f; // seconds between two looks at the disk
        private sealed class Made { public string Path; public DateTime Written; public Texture2D Picture; public float LookAt; }

        private static readonly Dictionary<(string map, MapPhoto kind), Made> Known = new();
        private static int _loadedIn = -1, _faults;

        /// <summary>The player's own picture of a map; null when there is none, or not yet.</summary>
        public static Texture2D Get(string mapName, MapPhoto kind)
        {
            if (string.IsNullOrEmpty(mapName) || EditorWorld.Maps == null) return null;
            if (!Known.TryGetValue((mapName, kind), out Made made)) Known[(mapName, kind)] = made = new Made();
            float now = Time.realtimeSinceStartup;
            if (now < made.LookAt || _loadedIn == Time.frameCount) return made.Picture;
            made.LookAt = now + Again;
            try
            {
                made.Path ??= MapPhotos.PathOf(EditorWorld.Maps, mapName, kind);
                DateTime written = File.Exists(made.Path) ? File.GetLastWriteTimeUtc(made.Path) : default;
                if (written == made.Written && (written == default || made.Picture != null)) return made.Picture;
                Drop(made);
                made.Written = written; // also of one that can't be read, so it isn't tried again and again
                if (written == default) return null;
                _loadedIn = Time.frameCount;
                made.Picture = Load(File.ReadAllBytes(made.Path));
            }
            catch (Exception ex) { if (++_faults <= 5) Core.Fail($"CHECK BAD the picture {kind} of the map \"{mapName}\" can't be shown: {ex.Message}"); }
            return made.Picture;
        }

        /// <summary>Looks at the disk again the next time.</summary>
        public static void Changed(string mapName, MapPhoto kind)
        {
            if (Known.TryGetValue((mapName, kind), out Made made)) made.LookAt = 0f;
        }

        public static void Forget()
        {
            foreach (Made made in Known.Values) Drop(made);
            Known.Clear();
        }

        private static void Drop(Made made)
        {
            if (made.Picture != null) Object.Destroy(made.Picture);
            made.Picture = null;
        }

        private static Texture2D Load(byte[] jpg)
        {
            var picture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            if (ImageConversion.LoadImage(picture, new Il2CppStructArray<byte>(jpg), true)) return picture;
            Object.Destroy(picture);
            throw new InvalidDataException("the engine can't read it");
        }
    }
}
