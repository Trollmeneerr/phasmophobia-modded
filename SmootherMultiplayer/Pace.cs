extern alias unity;
using System;
using Il2CppPhoton.Pun;
using Time = unity::UnityEngine.Time;

namespace SmootherMultiplayer
{
    /// <summary>
    /// What a player does (doors, switches, equipment) waits for the next moment to send: every 33 ms in the game, 16 with this on.
    /// How often movement is sent isn't changed, 10 times per second: more is work for the host with every shared object.
    /// </summary>
    internal static class Pace
    {
        private const int FastSends = 60;
        private const float LookAgain = 2f;

        private static int _gameSends;
        private static float _next;

        public static bool FastActions;

        /// <summary>Right away: after a change of the settings.</summary>
        public static void Again() => _next = 0f;

        public static void Update(bool on)
        {
            float now = Time.unscaledTime;
            if (now < _next) return;
            _next = now + LookAgain;
            int current = PhotonNetwork.SendRate;
            if (_gameSends == 0) _gameSends = current;
            int wanted = on && FastActions ? Math.Max(FastSends, _gameSends) : _gameSends;
            // The game keeps whole milliseconds, so 60 comes back as 62: compare those.
            if (1000 / current != 1000 / wanted) PhotonNetwork.SendRate = wanted;
        }

        /// <summary>As the game had it.</summary>
        public static void PutBack()
        {
            if (_gameSends != 0) PhotonNetwork.SendRate = _gameSends;
        }
    }
}
