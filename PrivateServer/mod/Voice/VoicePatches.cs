using System;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Unity.Services.Vivox;
using Unity.Services.Vivox.AudioTaps;
using UnityEngine;

namespace PrivateServer.Voice
{
    /// <summary>
    /// Takes Vivox out from under the game's voice code. Applied by hand and not by PatchAll: when one of these no longer fits
    /// after a game update, only voice is off.
    /// </summary>
    internal static class VoicePatches
    {
        public static void Apply(HarmonyLib.Harmony harmony)
        {
            // No Vivox login and channels. This is also where the warning "can't connect to voice chat" came from.
            Patch(harmony, typeof(Il2Cpp.Network), nameof(Il2Cpp.Network.WaitForVivoxConnection), nameof(NoLogin));
            Patch(harmony, typeof(VivoxVoiceManager), nameof(VivoxVoiceManager.ConnectToChannels), nameof(Skip));

            // Players: when they appear, speak and go.
            Patch(harmony, typeof(PlayerAudio), nameof(PlayerAudio.Start), null, nameof(PlayerStarted));
            Patch(harmony, typeof(PlayerAudio), nameof(PlayerAudio.OnDestroy), nameof(PlayerGone));
            Patch(harmony, typeof(PlayerAudio), nameof(PlayerAudio.ToggleMute), nameof(ToggleMute));
            Patch(harmony, typeof(VivoxVoiceManager), nameof(VivoxVoiceManager.SetBlockVivoxCommunication), nameof(Block), null,
                typeof(Il2Cpp.Network.PlayerSpot), typeof(bool));

            // What the game asks a participant.
            Patch(harmony, typeof(VivoxParticipant), nameof(VivoxParticipant.CreateVivoxParticipantTap), nameof(CreateTap));
            Patch(harmony, typeof(VivoxParticipant), "get_" + nameof(VivoxParticipant.AudioEnergy), nameof(Energy));
            Patch(harmony, typeof(VivoxParticipant), nameof(VivoxParticipant.SetLocalVolume), nameof(SetLocalVolume));

            // The taps stay as a label on our objects; without this they would look for Vivox.
            foreach (string name in new[] { nameof(VivoxAudioTap.CheckVivoxService), nameof(VivoxAudioTap.RegisterTapCore), nameof(VivoxAudioTap.UnregisterTap), nameof(VivoxAudioTap.OnDestroy) })
                Patch(harmony, typeof(VivoxAudioTap), name, nameof(Skip));
        }

        private static void Patch(HarmonyLib.Harmony harmony, Type type, string name, string prefix, string postfix = null, params Type[] parameters)
        {
            MethodInfo target = AccessTools.Method(type, name, parameters.Length == 0 ? null : parameters)
                                ?? throw new MissingMethodException(type.Name, name);
            harmony.Patch(target, Mine(prefix), Mine(postfix));
        }

        private static HarmonyMethod Mine(string name) =>
            name == null ? null : new HarmonyMethod(typeof(VoicePatches).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static));

        private static bool Skip() => false;

        /// <summary>A list with nothing in it: whoever waits for the login goes on at once.</summary>
        private static bool NoLogin(ref Il2CppSystem.Collections.IEnumerator __result)
        {
            __result = new Il2CppSystem.Collections.ArrayList().GetEnumerator();
            return false;
        }

        private static void PlayerStarted(PlayerAudio __instance)
        {
            __instance.CancelInvoke(); // its only timer sends the player's position to Vivox
            VoiceChat.Add(__instance);
        }

        private static void PlayerGone(PlayerAudio __instance) => VoiceChat.Remove(VoiceChat.Find(__instance));

        private static bool ToggleMute(PlayerAudio __instance, bool __0, EnumPublicSealedvaPoNo3vUnique __1)
        {
            VoiceChat.ToggleMute(__instance, __0, (int)__1);
            return false;
        }

        private static bool Block(Il2Cpp.Network.PlayerSpot __0, bool __1)
        {
            if (__0?.photonPlayer is { } player) VoiceChat.SetBlocked(player.ActorNumber, __1);
            return false;
        }

        private static bool CreateTap(VivoxParticipant __instance, string __0, ref GameObject __result)
        {
            if (VoiceChat.Find(__instance, out int channel) is not { } talker) return true;
            __result = VoiceChat.CreateOutlet(talker, channel, __0);
            return false;
        }

        private static bool Energy(VivoxParticipant __instance, ref double __result)
        {
            if (VoiceChat.Find(__instance, out int channel) is not { } talker) return true;
            __result = VoiceChat.Energy(talker, channel);
            return false;
        }

        /// <summary>The game also sets the volume of the AudioSource; Vivox's extra volume isn't needed on top.</summary>
        private static bool SetLocalVolume(VivoxParticipant __instance) => VoiceChat.Find(__instance, out _) == null;
    }
}
