using System;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Unity.Services.Vivox;

namespace PrivateServer.Voice
{
    /// <summary>
    /// One player in the game. The game wants a Vivox participant per channel before it sets up a voice; these are empty
    /// stand-ins that never touch Vivox. The patches recognise them by their address.
    /// </summary>
    internal sealed class VoiceTalker
    {
        public readonly PlayerAudio Audio;
        public readonly IntPtr Pointer;
        public int Actor;
        public bool Mine, Attached;

        /// <summary>What the game last asked for: a dead player is muted for the living, for example.</summary>
        public bool Muted;
        public bool Blocked;

        public readonly VivoxParticipant[] Participants = new VivoxParticipant[2]; // nearby, walkie-talkie
        public readonly VoiceOutlet[] Outlets = new VoiceOutlet[2];

        public bool Audible => !Muted && !Blocked;

        public VoiceTalker(PlayerAudio audio) => (Audio, Pointer) = (audio, audio.Pointer);

        /// <summary>Creates the stand-in without its constructor, which would ask Vivox for a real participant.</summary>
        public VivoxParticipant AddParticipant(int channel) =>
            Participants[channel] = new VivoxParticipant(IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<VivoxParticipant>.NativeClassPtr));

        public int ChannelOf(IntPtr participant)
        {
            for (int i = 0; i < Participants.Length; i++)
                if (Participants[i] is { } p && p.Pointer == participant) return i;
            return -1;
        }

        public void Destroy()
        {
            for (int i = 0; i < Outlets.Length; i++)
            {
                Outlets[i]?.Destroy();
                Outlets[i] = null;
            }
        }
    }
}
