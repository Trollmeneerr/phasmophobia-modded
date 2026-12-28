using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MapMaker.Data;
using MapMaker.Net;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.World
{
    /// <summary>
    /// The pictures that players took of the maps on the private server. The hash is that of <see cref="MapOffer"/>. They are known as soon
    /// as the lobby has the list of the server; <see cref="PictureCache"/> gets them in the background.
    /// </summary>
    internal static class ServerPhotos
    {
#if OFFLINE
        public static bool Has(string hash, MapPhoto kind) => false;
        public static Texture2D Get(string hash, MapPhoto kind) => null;
        public static void Want(string hash) { }
        public static byte[] Bytes(string hash, MapPhoto kind) => null;
        public static void Forget() { }
#else
        /// <summary>So many covers stay, and longer when they were asked for in the last seconds.</summary>
        private const int MostCovers = 60;
        private const float StillShown = 10f;
        private sealed class Made { public string Tag; public Texture2D Picture; public bool Bad; public float AskedAt; }

        private static readonly Dictionary<(string hash, MapPhoto kind), Made> Known = new();
        private static int _madeIn = -1, _faults;

        private static PictureCache Cache => ServerMaps.Latest?.Pictures;

        /// <summary>The server lists it, also of maps of other players.</summary>
        public static bool Has(string hash, MapPhoto kind) => Cache?.TagOf(hash, kind) != null;

        /// <summary>Null as long as it isn't here; the first question starts the download. Ask again now and then while a card is shown: a new picture then takes the place of the old one.</summary>
        public static Texture2D Get(string hash, MapPhoto kind)
        {
            if (Cache is not { } cache || cache.TagOf(hash, kind) is not { } tag) return null;
            if (!Known.TryGetValue((hash, kind), out Made made)) Known[(hash, kind)] = made = new Made();
            made.AskedAt = Time.realtimeSinceStartup;
            if (made.Tag == tag && (made.Bad || made.Picture != null) || _madeIn == Time.frameCount) return made.Picture;
            if (cache.Take(hash, kind) is not { } jpg) return made.Picture;
            _madeIn = Time.frameCount;
            Drop(made);
            made.Tag = tag;
            try { made.Picture = Load(jpg); }
            catch (Exception ex) { if (++_faults <= 5) Core.Fail($"CHECK BAD the {kind} picture of a map on the server can't be shown: {ex.Message}"); }
            made.Bad = made.Picture == null;
            DropUnseen();
            return made.Picture;
        }

        /// <summary>Fetches the pictures of the loading page to the disk, so they are here when the match loads.</summary>
        public static void Want(string hash)
        {
            if (Cache is not { } cache) return;
            cache.Want(hash, MapPhoto.Support);
            cache.Want(hash, MapPhoto.Loading);
        }

        /// <summary>From the disk, now, or null. Never waits for the network.</summary>
        public static byte[] Bytes(string hash, MapPhoto kind) => Cache?.Bytes(hash, kind);

        /// <summary>Destroys the textures.</summary>
        public static void Forget()
        {
            foreach (Made made in Known.Values) Drop(made);
            Known.Clear();
        }

        /// <summary>A server can have hundreds of maps; only when a picture was just made.</summary>
        private static void DropUnseen()
        {
            int covers = 0;
            (string, MapPhoto) oldest = default;
            float at = Time.realtimeSinceStartup - StillShown;
            bool any = false;
            foreach (var (key, made) in Known)
            {
                if (key.kind != MapPhoto.Cover || made.Picture == null) continue;
                covers++;
                if (made.AskedAt < at) (oldest, at, any) = (key, made.AskedAt, true);
            }
            if (covers <= MostCovers || !any) return;
            Drop(Known[oldest]);
            Known.Remove(oldest);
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
            return null;
        }
#endif
    }
}
