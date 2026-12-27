using System;
using System.Collections.Generic;
using Il2CppPhoton.Pun;

namespace PrivateServer
{
    /// <summary>The server address on the Mod Manager's Settings page, and the status under it. Without Mod Manager: UserData/PrivateServer.json.</summary>
    internal static class ServerSetting
    {
        public static void Register() => ModMenuLink.RegisterSettings(Core.ModId, () => new List<Dictionary<string, object>>
        {
            MenuRow.Text("Server address", Core.Settings.Server, Set, paste: true,
                note: "Type the address you got, like exampledomain.com:16311, and press Enter. Then restart the game. Empty: no online play"),
            MenuRow.Info("Status", Status(), "The game's official servers always stay blocked")
        });

        /// <summary>Short, because it has to fit in one field of the journal.</summary>
        private static string Status()
        {
            ServerEntry server = Core.Active;
            if (Core.Settings.Address != (server?.Name ?? "")) return "Restart to apply";
            if (server == null) return Core.Settings.Problem != null ? "Not usable: all blocked" : "Not set: all blocked";
            if (SteamOwnership.Refused) return "Blocked: Steam check failed";
            try
            {
                if (!PhotonNetwork.OfflineMode)
                {
                    if (PhotonNetwork.IsConnectedAndReady || PhotonNetwork.InRoom) return "Connected";
                    if (PhotonNetwork.IsConnected) return "Connecting...";
                }
            }
            catch (Exception ex)
            {
                if (!_statusFailed) ModLog.Error($"The server status can't be read, so the settings page shows \"Unknown\": {ex.Message}");
                _statusFailed = true;
                return "Unknown";
            }
            return NetworkGuard.LookupFailed(server.Host) ? "Server not found" : "Set, not connected";
        }

        private static bool _statusFailed;

        /// <summary>Throws when it can't be used: the Mod Manager shows the message on the page.</summary>
        private static void Set(string value)
        {
            string before = Core.Settings.Server;
            try
            {
                string error = Core.Settings.SetServer(value);
                if (error != null)
                {
                    ModLog.Warning($"Not saved: {error}.");
                    throw new InvalidOperationException($"Not saved: {error}");
                }
                Core.Settings.Save();
                ModLog.Msg($"Server set to \"{Core.Settings.Server}\". Restart the game to use it.");
            }
            catch (Exception ex) when (ex is not InvalidOperationException)
            {
                Core.Settings.Server = before;
                ModLog.Error($"Could not save the server: {ex.Message}");
                throw new InvalidOperationException($"Could not save the server: {ex.Message}");
            }
        }
    }
}
