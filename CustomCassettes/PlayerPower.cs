using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;

namespace CustomCassettes
{
    /// <summary>
    /// A cassette player only plays with power. The breaker tells that when it is switched, and once at the start of the
    /// level when it is already on. A player that wakes up after that moment, as on a map of the Map Maker, never hears it
    /// and stays silent, so it gets the breaker's state here.
    /// </summary>
    internal sealed class PlayerPower
    {
        private const float LookEvery = 0.5f;

        private sealed class State { public CassettePlayer Player; public bool Open, Powered, HasTape, Playing, Told; }

        private readonly List<State> _states = new();
        private float _nextLook;

        // The game's names for these are scrambled. In the order of the class: open, powered, has a tape.
        private static bool IsOpen(CassettePlayer player) => player.field_Private_Boolean_0;
        private static bool IsPowered(CassettePlayer player) => player.field_Private_Boolean_1;
        private static bool HasTape(CassettePlayer player) => player.field_Private_Boolean_2;

        private static bool IsBreakerOn
        {
            get
            {
                LevelController level = LevelController.field_Public_Static_LevelController_0;
                FuseBox breaker = level != null ? level.field_Public_FuseBox_0 : null;
                return breaker != null && breaker.field_Public_Boolean_0;
            }
        }

        /// <summary>Call when the level has started: the breaker is on, off or broken by then.</summary>
        public void Use(List<CassettePlayer> players)
        {
            _states.Clear();
            bool on = IsBreakerOn;
            foreach (CassettePlayer player in players)
            {
                bool missed = on && !IsPowered(player);
                if (missed) SwitchOn(player);
                ModLog.Msg($"Cassette player {TapeSpawner.IdOf(player)}: the breaker is {(on ? "on" : "off")}{(missed ? "; the player had missed that and has power now" : "")}.");
                _states.Add(new State { Player = player, Powered = IsPowered(player) });
            }
        }

        public void Forget() => _states.Clear();

        /// <summary>What the game's own answer to "the power is on" does.</summary>
        private static void SwitchOn(CassettePlayer player)
        {
            player.field_Private_Boolean_1 = true;
            AudioSource source = player.cassetteAudioSource;
            if (source == null) return;
            source.enabled = true;
            CassetteTape tape = player.field_Private_CassetteTape_0;
            if (HasTape(player) && !IsOpen(player) && tape != null)
            {
                source.clip = tape.audioTrack;
                source.time = 0f;
                source.Play();
            }
            player.field_Public_UnityEvent_1_Boolean_0?.Invoke(true);
        }

        /// <returns>A message for the player, or null.</returns>
        public string Update()
        {
            if (_states.Count == 0 || Time.unscaledTime < _nextLook) return null;
            _nextLook = Time.unscaledTime + LookEvery;
            string message = null;
            foreach (State state in _states)
            {
                CassettePlayer player = state.Player;
                if (player == null) continue;
                AudioSource source = player.cassetteAudioSource;
                bool open = IsOpen(player), powered = IsPowered(player), tape = HasTape(player), playing = source != null && source.isPlaying;
                bool silent = tape && !open && !powered;
                if (silent && !state.Told) message = "The cassette player has no power: switch on the breaker";
                state.Told = silent;
                if (open == state.Open && powered == state.Powered && tape == state.HasTape && playing == state.Playing) continue;
                (state.Open, state.Powered, state.HasTape, state.Playing) = (open, powered, tape, playing);
                if (ModLog.On) ModLog.Msg($"Cassette player: {(open ? "open" : "closed")}, power {(powered ? "on" : "off")}, {(tape ? "tape in" : "no tape")}, {(playing ? $"plays '{source.clip?.name}' at volume {source.volume:0.00}" : "silent")}.");
            }
            return message;
        }
    }
}
