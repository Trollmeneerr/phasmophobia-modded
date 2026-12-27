using Il2Cpp;
using MapMaker.Game;
using UnityEngine;

namespace MapMaker.Build
{
    /// <summary>
    /// The breaker says once, in its own Start, that the power is on. The things of a custom map start later than the
    /// breaker and miss that, so a cassette player or a humming fridge would stay dead until somebody switches the breaker
    /// off and on. They are told here, once, when everything has started.
    /// </summary>
    internal static class MissedPower
    {
        private static Transform _house;

        public static void Built(Transform house) => _house = house;
        public static void Forget() => _house = null;

        public static void Give()
        {
            Transform house = _house;
            _house = null;
            if (house == null) return;
            CassettePlayer[] players = house.GetComponentsInChildren<CassettePlayer>(true);
            ReactToFuseboxState[] others = house.GetComponentsInChildren<ReactToFuseboxState>(true);
            if (players.Length + others.Length == 0) return;
            bool on = GameAccess.IsPowerOn;
            int given = 0;
            if (on)
            {
                foreach (CassettePlayer player in players) if (GameAccess.GivePower(player)) given++;
                foreach (ReactToFuseboxState other in others) GameAccess.GivePower(other);
            }
            Core.Log($"CHECK OK  power at the start is {(on ? "on" : "off")}: {players.Length} cassette player(s), {given} had missed it; {others.Length} other thing(s) told");
        }
    }
}
