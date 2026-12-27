using System;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Unity.Services.Vivox;

namespace PrivateServer.Voice
{
    /// <summary>
    /// Keeps the microphone in the game's audio settings working without Vivox's login. Vivox still knows the microphones, but
    /// the game skips three things when it isn't logged in: filling the list (in a room), using a new choice, and using the
    /// saved choice when a player appears. So the login looks fine during those methods, and only then. When this no longer
    /// fits after a game update, voice goes on with the microphone that was saved.
    /// </summary>
    internal static class MicrophoneSetting
    {
        private static int _asLoggedIn;
        private static GameMyAudioManager _tab;

        public static void Install()
        {
            var harmony = new HarmonyLib.Harmony("PrivateServer.Microphone");
            try
            {
                // The delayed way to apply is a coroutine with a scrambled name; it is the only one in the audio tab.
                Type delayed = null;
                foreach (Type type in typeof(GameMyAudioManager).GetNestedTypes(AccessTools.all))
                    if (AccessTools.DeclaredMethod(type, "MoveNext") != null) delayed = type;

                Patch(harmony, typeof(VivoxServiceInternal), "get_" + nameof(VivoxServiceInternal.IsLoggedIn), nameof(IsLoggedIn), null);
                Patch(harmony, typeof(GameMyAudioManager), nameof(GameMyAudioManager.Start), nameof(Enter), nameof(TabStarted));
                Patch(harmony, typeof(GameMyAudioManager), nameof(GameMyAudioManager.ApplyButton), nameof(Enter), nameof(Leave));
                Patch(harmony, delayed, "MoveNext", nameof(Enter), nameof(Leave));
                Patch(harmony, typeof(PlayerAudio), nameof(PlayerAudio.Start), nameof(Enter), nameof(Leave));
                Patch(harmony, typeof(VivoxServiceInternal), nameof(VivoxServiceInternal.OnInputDevicesChanged), nameof(DevicesChanging), nameof(DevicesChanged));
                Patch(harmony, typeof(PlayerAudio), nameof(PlayerAudio.SetMicrophone), null, nameof(Chosen));
            }
            catch (Exception ex)
            {
                harmony.UnpatchSelf();
                _asLoggedIn = 0;
                ModLog.Error($"Voice: the microphone can't be changed in the game's settings: {ex}");
            }
        }

        private static void Patch(HarmonyLib.Harmony harmony, Type type, string name, string before, string after)
        {
            MethodInfo target = type == null ? null : AccessTools.Method(type, name);
            if (target == null) throw new MissingMethodException(type?.Name ?? nameof(GameMyAudioManager), name);
            // A finalizer also runs when the game's method fails, so the login never stays "fine".
            harmony.Patch(target, Mine(before), finalizer: Mine(after));
        }

        private static HarmonyMethod Mine(string name) => name == null ? null : new HarmonyMethod(AccessTools.DeclaredMethod(typeof(MicrophoneSetting), name));

        /// <summary>The microphone saved in the game's settings; empty when the player never chose one.</summary>
        public static string Saved => ObjectPublicBoObGaXbPCVRNeGrAuOtUnique.prop_AudioSettings_0?.microphoneDevice;

        /// <summary>The microphone the game itself listens with (speech recognition, voice bar); null while Vivox isn't ready.</summary>
        public static string Effective
        {
            get
            {
                try
                {
                    return VivoxService.Instance?.EffectiveInputDevice?.DeviceName;
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        private static bool IsLoggedIn(ref bool __result)
        {
            if (_asLoggedIn == 0) return true;
            __result = true;
            return false;
        }

        private static void Enter() => _asLoggedIn++;

        private static void Leave() => _asLoggedIn--;

        private static void TabStarted(GameMyAudioManager __instance)
        {
            _asLoggedIn--;
            _tab = __instance;
            Show(__instance);
        }

        /// <summary>A microphone was plugged in or out: the open audio tab fills its list again.</summary>
        private static void DevicesChanging(out int __state)
        {
            _asLoggedIn++;
            __state = _tab ? _tab.field_Private_List_1_VivoxInputDevice_0?._version ?? 0 : 0;
        }

        private static void DevicesChanged(int __state)
        {
            _asLoggedIn--;
            if (_tab && _tab.field_Private_List_1_VivoxInputDevice_0 is { } list && list._version != __state) Show(_tab);
        }

        private static void Chosen() => VoiceChat.MicrophoneChosen();

        /// <summary>
        /// Without a saved microphone, or when it is unplugged, the game shows the first of the list, whatever it uses. This
        /// shows the one in use. The arrows also go on from the one shown instead of from the first.
        /// </summary>
        private static void Show(GameMyAudioManager tab)
        {
            var list = tab.field_Private_List_1_VivoxInputDevice_0;
            if (list == null || list.Count == 0) return;
            int at = IndexOf(list, Saved);
            if (at < 0) at = IndexOf(list, Effective);
            if (at < 0) return;
            tab.field_Private_Int32_2 = at;
            tab.field_Private_VivoxInputDevice_0 = list[at];
            tab.UpdateUI();
        }

        private static int IndexOf(Il2CppSystem.Collections.Generic.List<VivoxInputDevice> list, string name)
        {
            if (string.IsNullOrEmpty(name)) return -1;
            for (int i = 0; i < list.Count; i++)
                if (list[i].DeviceName == name) return i;
            return -1;
        }
    }
}
