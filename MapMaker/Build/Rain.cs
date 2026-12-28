using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MapMaker.Data;
using UnityEngine;
using UnityEngine.VFX;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// Test_Level's rain and snow still know the house and the truck of Tanglewood, so it rained in the rooms of a custom map
    /// and in its truck. They get a picture of this house instead, see <see cref="DryPlaces"/>, and fall over this house and
    /// its truck, as close together as in the game's maps. Tools/HOW-OUTSIDE.md
    /// </summary>
    internal static class Rain
    {
        // The truck's cargo space in Test_Level: as in Edgefield, where the truck stands the same way.
        private static readonly Vector3 TruckMiddle = new(-3.17f, 2.13f, 11.42f), TruckSize = new(6.39f, 2.87f, 2.69f);
        private const float High = 50f; // half of it is under the ground, as in the game's maps
        private const float Every = 1f, Settled = 6f; // seconds

        private sealed class Kind { public VisualEffect Effect; public string Name; public bool Counts, On; public uint Set; public float Since; public bool Told; }

        private static readonly List<Kind> Kinds = new();
        private static (int id, Vector3 value)[] _values;
        private static Texture3D _picture;
        private static int _texture, _amount, _size, _turn;
        private static Vector3 _turnedSize;
        private static float _more, _next;

        public static void KeepOut(Level level, MapData map)
        {
            Forget();
            try
            {
                var dry = new DryPlaces(map);
                _picture = new Texture3D(DryPlaces.Side, DryPlaces.Side, DryPlaces.Side, TextureFormat.RHalf, false) { name = "MapMaker dry places", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontUnloadUnusedAsset };
                _picture.SetPixels(new Il2CppStructArray<Color>(Array.ConvertAll(dry.Far, v => new Color(v, 0f, 0f, 1f))), 0);
                _picture.Apply();
                var (x, z, wide, deep, more) = Surroundings.WeatherOf(map);
                (_texture, _amount, _more) = (Shader.PropertyToID("3D Texture (collision)"), Shader.PropertyToID("SpawnAmount"), more);
                (_size, _turn) = (Shader.PropertyToID("3D Texture Size"), Shader.PropertyToID("3D Texture Rotation"));
                var (sx, sy, sz) = dry.SizeFor(true);
                _turnedSize = new Vector3(sx, sy, sz);
                var values = new[] { ("3D Texture Size", Vector3.one * dry.Size), ("3D Texture Center", new Vector3(dry.X, dry.Y, dry.Z)), ("3D Texture Rotation", Vector3.zero), ("Truck Collision Center", TruckMiddle), ("Truck Collision Size", TruckSize),
                    ("Area Center", new Vector3(x, 0f, z)), ("Area Size", new Vector3(wide, High, deep)) };
                TruckPlace truck = TruckPlace.Of(map);
                if (!truck.IsUsual)
                {
                    var (tx, tz) = truck.At(TruckMiddle.x, TruckMiddle.z);
                    var (tw, td) = truck.Sized(TruckSize.x, TruckSize.z);
                    (values[3].Item2, values[4].Item2) = (new Vector3(tx, TruckMiddle.y, tz), new Vector3(tw, TruckSize.y, td));
                }
                _values = values.Select(v => (Shader.PropertyToID(v.Item1), v.Item2)).ToArray();

                int done = 0;
                foreach (VisualEffect effect in level.Roots.Values.Where(r => r != null).SelectMany(r => r.GetComponentsInChildren<VisualEffect>(true)))
                {
                    if (!effect.HasTexture(_texture)) continue;
                    Kinds.Add(new Kind { Effect = effect, Name = effect.name, Counts = effect.HasUInt(_amount) }); // one of the five has no amount, and the engine calls asking for it an error
                    if (Give(effect) >= _values.Length - 1) done++;
                }
                Core.Log($"CHECK {(Kinds.Count > 0 && done == Kinds.Count ? "OK " : "BAD")} rain and snow stay outside: {done} of {Kinds.Count} kinds of weather know the house; they fall on {wide:0} x {deep:0} m around ({x:0.0}, {z:0.0}), {more:0.00} x the usual drops");
            }
            catch (Exception ex) { Core.Fail("CHECK BAD it can rain in the house: " + ex); }
        }

        /// <summary>The snow has no rotation to set, but a half turn of its own.</summary>
        private static Vector3 For(VisualEffect effect, int id, Vector3 value) => id == _size && !effect.HasVector3(_turn) ? _turnedSize : value;

        /// <returns>How many of the values it has.</returns>
        private static int Give(VisualEffect effect)
        {
            int has = 0;
            effect.SetTexture(_texture, _picture);
            foreach (var (id, value) in _values) if (effect.HasVector3(id)) { effect.SetVector3(id, For(effect, id, value)); has++; }
            return has;
        }

        /// <summary>
        /// Each frame, after the game's own scripts: they set the number of drops for 50 x 50 metres in every picture, so on a
        /// bigger place it has to be raised after them. Once a second it looks which weather there is and if it still knows this house.
        /// </summary>
        public static void Follow()
        {
            if (Kinds.Count == 0) return;
            bool look = Time.time >= _next;
            if (look) _next = Time.time + Every;
            foreach (Kind kind in Kinds)
            {
                if (look) Look(kind);
                if (!kind.On || !kind.Counts || _more <= 1.01f || kind.Effect == null) continue;
                uint now = kind.Effect.GetUInt(_amount);
                if (now == kind.Set) continue; // still ours
                kind.Set = (uint)(now * _more);
                kind.Effect.SetUInt(_amount, kind.Set);
            }
        }

        private static void Look(Kind kind)
        {
            bool on = kind.Effect != null && kind.Effect.isActiveAndEnabled;
            if (on != kind.On) (kind.On, kind.Since, kind.Told) = (on, Time.time, false);
            if (!on || kind.Told || Time.time < kind.Since + Settled) return;
            kind.Told = true;
            int lost = 0;
            foreach (var (id, value) in _values) if (kind.Effect.HasVector3(id) && (kind.Effect.GetVector3(id) - For(kind.Effect, id, value)).sqrMagnitude > 0.0001f) lost++;
            Texture picture = kind.Effect.GetTexture(_texture);
            if (picture == null || picture.Pointer != _picture.Pointer) lost++;
            if (lost > 0) Give(kind.Effect);
            Core.Log($"CHECK {(lost == 0 ? "OK " : "BAD")} weather \"{kind.Name}\": {(kind.Counts ? kind.Effect.GetUInt(_amount) : 0)} drops wanted, {kind.Effect.aliveParticleCount} in the air{(lost == 0 ? "" : $", {lost} values were the old house's and are set again")}");
        }

        /// <summary>Something went wrong: the picture of the house stays, the rest is left to the game.</summary>
        public static void Stop() => Kinds.Clear();

        /// <summary>The match is over.</summary>
        public static void Forget()
        {
            Kinds.Clear();
            if (_picture != null) Object.Destroy(_picture);
            (_picture, _next) = (null, 0f);
        }
    }
}
