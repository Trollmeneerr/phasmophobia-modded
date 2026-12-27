using System;
using Il2Cpp;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Events;

namespace MapMaker.Game
{
    internal static partial class GameAccess
    {
        public static AudioMixerGroup GroupOf(SoundController sound, int floor) => sound.field_Public_Il2CppReferenceArray_1_FloorMixer_0[floor + 1].audioMixerGroup;

        /// <summary>Amplifiers and pedals call one function, and only of a guitar (read in Edgefield). An amplifier or a pedal forgets the guitar of its own map. Its click, light and hum stay.</summary>
        public static void TellNoGuitar(GameObject thing) => Tell(thing, null);

        /// <returns>False when it has no such button.</returns>
        public static bool TellGuitar(GameObject thing, InteractEffectsAudioController guitar, bool effects) =>
            Tell(thing, effects ? guitar.ToggleSecondarySourceEffects : guitar.ToggleSecondarySource);

        private static bool Tell(GameObject thing, Action what)
        {
            bool found = false;
            foreach (InteractEffects2 button in thing.GetComponentsInChildren<InteractEffects2>(true))
            {
                var actions = button.field_Public_List_1_InteractableAction_0;
                if (actions == null) continue;
                for (int a = 0; a < actions.Count; a++)
                {
                    UnityEvent calls = actions[a]?.TryCast<InteractEffects2.CallFunction>()?.function;
                    if (calls == null) continue;
                    // If this fails, the old one only talks to an unseen guitar on the shelf.
                    try { for (int n = 0; n < calls.GetPersistentEventCount(); n++) calls.SetPersistentListenerState(n, UnityEventCallState.Off); }
                    catch (Exception ex) { Core.Fail($"\"{thing.name}\" keeps its old guitar too: {ex.Message}"); }
                    if (what != null) calls.AddListener((UnityAction)what);
                    found = true;
                }
            }
            return found;
        }
    }
}
