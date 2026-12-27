using System.Collections.Generic;
using Il2CppPhoton.Pun;
using UnityEngine;
using Hashtable = Il2CppExitGames.Client.Photon.Hashtable;

namespace CustomGhosts
{
    /// <summary>
    /// The added ghosts only exist in games that have this mod, so the host only draws them when everyone in the lobby
    /// has it. Each player says so in a player property; only that it is there counts.
    /// </summary>
    public static class Lobby
    {
        private const string Key = "customGhosts";
        private static float _nextAnnounce;

        public static void Update()
        {
            if (!PhotonNetwork.InRoom || Time.unscaledTime < _nextAnnounce) return;
            _nextAnnounce = Time.unscaledTime + 2f;
            var me = PhotonNetwork.LocalPlayer;
            if (me == null) return;
            var props = me.CustomProperties;
            if (props != null && props.ContainsKey((Il2CppSystem.String)Key)) return;
            var changes = new Hashtable();
            changes[(Il2CppSystem.String)Key] = (Il2CppSystem.String)"0.6.0";
            me.SetCustomProperties(changes, null, null);
        }

        /// <summary>The names of the players in the lobby who don't have this mod.</summary>
        public static List<string> WithoutMod()
        {
            var without = new List<string>();
            if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode) return without;
            foreach (var player in PhotonNetwork.PlayerList)
            {
                if (player == null || player.IsLocal) continue;
                var props = player.CustomProperties;
                if (props == null || !props.ContainsKey((Il2CppSystem.String)Key)) without.Add(string.IsNullOrEmpty(player.NickName) ? "a player" : player.NickName);
            }
            return without;
        }
    }
}
