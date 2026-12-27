using Il2Cpp;
using UnityEngine;
using UnityEngine.Audio;

namespace MapMaker.Game
{
    /// <summary>What the ghost hears and does.</summary>
    internal static partial class GameAccess
    {
        /// <summary>The group for sounds in the truck.</summary>
        public static AudioMixerGroup GroupTruck(SoundController sound) => sound.field_Public_AudioMixerGroup_0;

        public static void SetSoundPlace(AudioGroupOverride place, BoxCollider box, AudioMixerGroup group)
        {
            place.boxCollider = box;
            place.field_Public_AudioMixerGroup_0 = group;
            place.field_Public_EnumNPublicSealedvabafisethfosifieiseUnique_0 = (LevelRoom.EnumNPublicSealedvabafisethfosifieiseUnique)1;
        }

        /// <summary>What the ghost is busy with, as the game calls it.</summary>
        public static string Doing(GhostAI ghost) => ghost.field_Public_EnumNPublicSealedvaidwahufalidothfuapUnique_0.ToString();
    }
}
