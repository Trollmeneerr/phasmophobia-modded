extern alias unity;
using System;
using System.Diagnostics;
using HarmonyLib;
using Il2CppPhoton.Pun;
using Time = unity::UnityEngine.Time;

namespace SmootherMultiplayer
{
    /// <summary>What multiplayer costs this PC, for the log.</summary>
    internal static class Meter
    {
        private const float TellEvery = 10f;

        private static long _packing; // in ticks of the stopwatch
        private static int _packed, _frames;
        private static float _since;

        public static void Packed(long ticks)
        {
            _packing += ticks;
            _packed++;
        }

        /// <summary>After a change or a new level: what came before says nothing about it.</summary>
        public static void Clear()
        {
            (_packing, _packed, _frames, _since) = (0, 0, 0, Time.unscaledTime);
            Resting.Moved = Resting.Skipped = 0;
        }

        public static void Update(bool on)
        {
            _frames++;
            float seconds = Time.unscaledTime - _since;
            if (seconds < TellEvery) return;
            int players = ModLog.On && PhotonNetwork.CurrentRoom is { } room ? room.PlayerCount : 0;
            double packing = _packed == 0 ? 0 : _packing * 1000.0 / Stopwatch.Frequency / _packed;
            if (players > 1)
                ModLog.Msg($"Multiplayer: {_frames / seconds:0} FPS, ping {PhotonNetwork.GetPing()} ms, {players} players{(PhotonNetwork.IsMasterClient ? ", you are the host" : "")}, packing up what moved {packing:0.00} ms each time and {_packed / seconds:0} times per second, "
                    + $"things put in place per frame: {Resting.Moved / (double)_frames:0}, skipped because they rest: {Resting.Skipped / (double)_frames:0}, mod {(on ? "on" : "off")}");
            Clear();
        }
    }

    /// <summary>The game goes through everything this PC has to share. Only with others in the room.</summary>
    [HarmonyPatch(typeof(PhotonNetwork), "RunViewUpdate")]
    internal static class Packing
    {
        private static void Prefix(out long __state) => __state = Stopwatch.GetTimestamp();
        private static void Postfix(long __state) => Meter.Packed(Stopwatch.GetTimestamp() - __state);
    }
}
