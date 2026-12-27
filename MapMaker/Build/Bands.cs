using System;
using System.Collections.Generic;
using Il2Cpp;
using MapMaker.Data;
using MapMaker.Game;
using UnityEngine;
using UnityEngine.Audio;

namespace MapMaker.Build
{
    /// <summary>
    /// Ties amplifiers and pedal boards to the guitar they stand with, as in Edgefield. A guitar plays the same tune three
    /// times at once: plain, loud and with effects. The amplifier and the pedal only tell it which of those is heard. A copy
    /// still tells the guitar of its own map, so it gets the one of <see cref="Works.Bands"/> instead. Each PC does this
    /// for itself; the game already sends every click to all players.
    /// </summary>
    internal sealed class Bands
    {
        private readonly Dictionary<ItemData, GameObject> _placed = new();

        public void Add(ItemData item, GameObject copy)
        {
            if (Works.IsBand(item.Asset)) _placed[item] = copy;
        }

        /// <summary>After all furniture, while the scripts haven't started yet.</summary>
        public void Connect(MapData map, HashSet<ItemData> works, SoundController sound)
        {
            var failed = new List<string>();
            foreach (var (item, copy) in _placed)
                if (!Works.IsGuitar(item.Asset) && works.Contains(item))
                    try { GameAccess.TellNoGuitar(copy); }
                    catch (Exception ex) { failed.Add($"{item.Asset} ({ex.Message})"); }

            int guitars = 0, amps = 0, pedals = 0;
            foreach (Works.Band band in Works.Bands(map, works))
            {
                if (!_placed.TryGetValue(band.Guitar, out GameObject copy)) continue;
                try
                {
                    InteractEffectsAudioController guitar = copy.GetComponentInChildren<InteractEffectsAudioController>(true) ?? throw new InvalidOperationException("it has no sounds");
                    guitars++;
                    // The one with a single sound with effects makes the game fail on nearly every tune, also in Edgefield.
                    if (band.Guitar.Asset == Works.NoPedalGuitar) guitar.secondarySourceHasEffects = false;
                    if (band.Amp != null && _placed.TryGetValue(band.Amp, out GameObject amp))
                    {
                        if (!GameAccess.TellGuitar(amp, guitar, false)) throw new InvalidOperationException("the amplifier has nothing to switch");
                        AudioMixerGroup group = sound == null ? null : GameAccess.GroupOf(sound, band.Amp.Floor);
                        FromAmp(guitar.secondarySoundSource, copy, amp, group);
                        FromAmp(guitar.tertiarySoundSource, copy, amp, group);
                        amps++;
                    }
                    if (band.Pedal != null && _placed.TryGetValue(band.Pedal, out GameObject pedal))
                    {
                        if (!GameAccess.TellGuitar(pedal, guitar, true)) throw new InvalidOperationException("the pedal has nothing to switch");
                        pedals++;
                    }
                }
                catch (Exception ex) { failed.Add($"{band.Guitar.Asset} ({ex.Message})"); }
            }
            if (guitars + failed.Count == 0) return;
            string text = $"electric guitars: {guitars}, {amps} with an amplifier, {pedals} with a pedal board";
            if (failed.Count == 0) Core.Log("CHECK OK  " + text); else Core.Fail($"CHECK BAD {text}; not joined: {World.Packs.Some(failed)}");
        }

        /// <summary>The loud sound comes out of the amplifier, and sounds as the floor that one is on. It stays a part of the guitar, as in the game.</summary>
        private static void FromAmp(Noise noise, GameObject guitar, GameObject amp, AudioMixerGroup group)
        {
            if (noise == null || noise.transform == guitar.transform || !noise.transform.IsChildOf(guitar.transform)) return;
            noise.transform.position = amp.transform.position + new Vector3(0f, 0.25f, 0f);
            AudioSource source = noise.GetComponent<AudioSource>();
            if (source != null && group != null) source.outputAudioMixerGroup = group;
        }
    }
}
