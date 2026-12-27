using System;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MapMaker.Build;
using MapMaker.Data;
using UnityEngine;
using UnityEngine.Rendering;
using AzureThunderEffect = UnityEngine.AzureSky.AzureThunderEffect;

namespace MapMaker.Game
{
    /// <summary>
    /// The night in a custom map. Real houses have it baked; Test_Level only has baked light in its truck, and gives that to
    /// everything on the map. So the house takes the light that is everywhere, which is set here to a dark night in
    /// the colour of the weather, and things that move take the truck's light only near the truck.
    /// </summary>
    internal static class LightFix
    {
        /// <summary>False: the light as it was until 0.5.2.</summary>
        public static readonly bool LikeTheHouses = true;

        private const float CheckAfter = 15f, FoundWithin = 90f; // in seconds: by then the others are there too
        private static readonly Color OldDim = new(0.09f, 0.095f, 0.12f);

        private static bool _on, _byTruck, _probesFailed, _changed;
        private static float _nextLook, _checkAt;
        private static Color _night, _darkIs;
        private static LocalPlayer _me;
        private static Player _body;
        private static Light _moon;
        private static float _moonIs;
        private static LightProbes _probes; // those of the level
        private static float[] _middle; // the average light in the truck
        private static Il2CppStructArray<SphericalHarmonicsL2> _own, _truck, _dark; // as the game made them; the truck's, where it stands now; the night

        /// <summary>Where the player of this PC is, on their feet; null when there is none (yet).</summary>
        public static Vector3? PlayerAt => _on && _body != null ? _body.transform.position : null;

        /// <summary>The light that is everywhere, in the colour of the moon.</summary>
        public static Color Night => _night;
        /// <summary>The part of the night's light that the maker of this map left.</summary>
        public static float Left => RoomLight.NightLeft(Core.Playing);
        /// <summary>The part of all light.</summary>
        public static float Whole => RoomLight.Whole(Core.Playing);
        /// <summary>How strong the lightning is right now, 0 to 1. The game's own mark for it stays set until the sound of the thunder ends, and
        /// even in the next match when this one was left during a flash.</summary>
        public static float Flash { get; private set; }

        /// <summary>Own things and copies: not lit by the truck's baked light, wherever they stand.</summary>
        public static void NotTheTrucks(GameObject thing)
        {
            if (!LikeTheHouses) return;
            foreach (Renderer look in thing.GetComponentsInChildren<Renderer>(true)) look.lightProbeUsage = LightProbeUsage.Off;
        }

        /// <summary>When the game itself has tried to load the light of the map, which Test_Level doesn't have.</summary>
        public static void Apply()
        {
            RandomWeather weather = RandomWeather.field_Public_Static_RandomWeather_0;
            string before = $"{RenderSettings.ambientMode} {RenderSettings.ambientLight}";
            Light moonLight = weather != null ? weather.directionalLight : null;
            // The game stops at the missing light and never gets to this next step of its own.
            if (weather != null) weather.SetAliveProfile();
            Forget();
            (_on, _byTruck, _checkAt) = (true, true, Time.time + FoundWithin); // a match begins in the truck
            _moon = LikeTheHouses ? moonLight : null;
            if (moonLight != null) Shadows.Narrow(moonLight);
            _night = LikeTheHouses ? NightNow() : OldDim;
            Set(_night);
            if (LikeTheHouses)
                try { Read(); }
                catch (Exception ex) { Core.Fail("The truck's light probes can't be read: " + ex.Message); }
            bool leftDark = _truck is { Length: > 0 } && TruckLight.IsEven(NumbersOf(_own));
            bool good = weather != null && (!LikeTheHouses || _truck is { Length: > 0 }) && !leftDark;
            Core.Log($"CHECK {(good ? "OK " : "BAD")} light: {(weather != null ? "sky set again" : "no weather found")}, light everywhere was {before} and is {_night}, brightness of the whole map {Whole * 100f:0} %, moon {(moonLight != null ? moonLight.intensity : 0f):0.00}, {_truck?.Length ?? 0} light probes in the truck{(leftDark ? " that still hold the night of the last match" : "")} with a brightness of {(_middle != null ? TruckLight.Brightness(_middle) : 0f):0.000}, {TruckShell.Count} parts of the truck keep it, {Reflections.Count} room(s) with a reflection probe");
        }

        private static void Read()
        {
            _probes = LightmapSettings.lightProbes;
            _own = _truck = _probes?.bakedProbes;
            if (_own is not { Length: > 0 }) return;
            _middle = TruckLight.Middle(NumbersOf(_own));
            if (!TruckPlace.Of(Core.Playing).IsUsual)
            {
                // The probes can't come along with a truck that was moved, so there all of them hold the middle of its light.
                _truck = All(_own.Length, _middle);
                _changed = true;
                _probes.bakedProbes = _truck;
            }
            TruckShell.Find(Truck.InMatch);
        }

        public static void Forget()
        {
            // The probes can outlive the level. The next match has to find the truck's own light in them.
            try
            {
                if (TruckLight.PutBack(_own != null, _changed, _probes != null)) _probes.bakedProbes = _own;
            }
            catch (Exception ex) { Core.Fail("CHECK BAD the truck's own light couldn't be put back: " + ex.Message); }
            TruckShell.Forget();
            (_on, _probesFailed, _changed, _nextLook, _checkAt) = (false, false, false, 0f, 0f);
            (_me, _body) = (null, null);
            (_moon, _moonIs, Flash) = (null, -1f, 0f);
            (_probes, _middle, _own, _truck, _dark) = (null, null, null, null, null);
        }

        /// <summary>Each frame, after the game's own scripts: a weather change and each flash of lightning set the light again.</summary>
        public static void Follow()
        {
            if (!_on) return;
            Flash = Lightning();
            if (Time.time >= _nextLook)
            {
                _nextLook = Time.time + 0.25f;
                if (LikeTheHouses) _night = NightNow();
                Move();
            }
            Moon();
            // By the truck a flash lights up everything. In the house it only comes in by the windows: see Moonlight.
            if (_byTruck && Flash > 0f) return;
            // Things that lie still only look for new light when the light everywhere changes, so by the truck it is a tiny bit different.
            Color wanted = _byTruck && LikeTheHouses ? _night + new Color(0f, 0f, 0.004f, 0f) : _night;
            if (RenderSettings.ambientMode != AmbientMode.Flat || RenderSettings.ambientLight != wanted || RenderSettings.ambientIntensity != 1f) Set(wanted);
        }

        private static float Lightning()
        {
            if (!AzureThunderEffect.s_ambientSettingsCached) return 0f;
            Light light = AzureThunderEffect.s_lastThunderLight;
            RandomWeather weather = RandomWeather.field_Public_Static_RandomWeather_0;
            if (light == null || weather == null) return 0f;
            float now = light.intensity;
            return now > GameAccess.FlashFrom(weather) ? Mathf.Clamp01(now) : 0f;
        }

        /// <summary>The game sets how strong the moon is in each picture, from the weather. This comes after it.</summary>
        private static void Moon()
        {
            if (_moon == null) return;
            float now = _moon.intensity;
            if (now != _moonIs) _moon.intensity = _moonIs = now * Whole;
        }

        private static void Set(Color light)
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = light;
            RenderSettings.ambientIntensity = 1f;
        }

        private static Color NightNow()
        {
            RandomWeather weather = RandomWeather.field_Public_Static_RandomWeather_0;
            Color moon = weather != null && weather.directionalLight != null ? weather.directionalLight.color : Color.black;
            var (r, g, b) = RoomLight.NightColour(moon.r, moon.g, moon.b, Left);
            return new Color(r, g, b);
        }

        /// <summary>The player's hands, what they hold, the ghost: lit by the truck near the truck, and by the night elsewhere.</summary>
        private static void Move()
        {
            Find();
            if (_truck is not { Length: > 0 } || _probesFailed || Eyes() is not { } at) return;
            bool byTruck = RoomLight.ByTruck(TruckPlace.Of(Core.Playing), at.x, at.z, _byTruck), otherNight = !byTruck && _darkIs != _night;
            if (byTruck == _byTruck && !otherNight) return;
            try
            {
                if (!byTruck && (_dark == null || otherNight))
                {
                    _dark = All(_truck.Length, TruckLight.Even(RoomLight.Linear(_night.r), RoomLight.Linear(_night.g), RoomLight.Linear(_night.b)));
                    _darkIs = _night;
                }
                if (!byTruck) TruckShell.Keep(_middle);
                if (LightmapSettings.lightProbes is { } now && now != null) _probes = now;
                _changed = true;
                _probes.bakedProbes = byTruck ? _truck : _dark;
                if (byTruck) TruckShell.Release();
                if (byTruck != _byTruck && ModLog.On) Core.Log($"light: the player went {(byTruck ? "to the truck, so its light is back" : "away from the truck, so it is night")}, at ({at.x:0.0}, {at.z:0.0})");
                _byTruck = byTruck;
            }
            catch (Exception ex) { _probesFailed = true; Core.Fail("CHECK BAD the light on moving things can't be changed: " + ex.Message); }
        }

        /// <summary>The player of this PC, and never one of the others: the light is only for this screen.</summary>
        private static void Find()
        {
            if (_me == null || _body == null)
            {
                Network network = Network.field_Private_Static_Network_0;
                if (network != null) (_me, _body) = (network.field_Public_LocalPlayer_0, network.field_Public_Player_0);
                if (_body == null && _me != null) _body = _me.field_Public_Player_0;
                if (_checkAt > 0f && _body != null) _checkAt = Mathf.Min(_checkAt, Time.time + CheckAfter);
            }
            if (_checkAt <= 0f || Time.time < _checkAt) return;
            _checkAt = -1f; // once
            if (ModLog.On) Check();
        }

        /// <summary>Where the light is seen from: the camera, also of a player who is dead and walks on. Otherwise the body. Null: nobody yet.</summary>
        private static Vector3? Eyes()
        {
            Camera camera = _me != null ? _me.field_Public_Camera_0 : null;
            return camera != null && camera.isActiveAndEnabled ? camera.transform.position : PlayerAt;
        }

        private static void Check()
        {
            Player any = UnityEngine.Object.FindObjectOfType<Player>();
            bool eyes = _me != null && _me.field_Public_Camera_0 != null;
            string text = $"light follows the player of this PC: {(_body != null ? "found" : "not found")}, camera {(eyes ? "found" : "not found, so their body")}, "
                + $"{Network.field_Private_Static_Network_0?.field_Public_List_1_PlayerSpot_0?.Count ?? 0} player(s); until test26 it would have followed {(any == _body ? "the same one" : "somebody else")}";
            if (_body != null) Core.Log("CHECK OK  " + text); else Core.Fail("CHECK BAD " + text);
        }

        /// <summary>So many probes, all the same.</summary>
        private static Il2CppStructArray<SphericalHarmonicsL2> All(int count, float[] one)
        {
            var probes = new Il2CppStructArray<SphericalHarmonicsL2>(count);
            TruckLight.Fill(NumbersOf(probes), one);
            return probes;
        }

        private static unsafe Span<float> NumbersOf(Il2CppStructArray<SphericalHarmonicsL2> probes) =>
            new((byte*)probes.Pointer + 4 * IntPtr.Size, probes.Length * TruckLight.Numbers); // after the head of the array
    }
}
