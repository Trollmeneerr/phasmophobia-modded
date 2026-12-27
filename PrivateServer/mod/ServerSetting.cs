using System;
using System.Collections.Generic;
using Il2CppPhoton.Pun;
using PrivateServer.Secure;

namespace PrivateServer
{
    /// <summary>The server address on the Mod Manager's Settings page, and the status under it. Without Mod Manager: UserData/PrivateServer.json.</summary>
    internal static class ServerSetting
    {
        public static void Register() => ModMenuLink.RegisterSettings(Core.ModId, Rows);

        private static List<Dictionary<string, object>> Rows()
        {
            var rows = new List<Dictionary<string, object>>
            {
                MenuRow.Text("Server address", Core.Settings.Server, Set, paste: true,
                    note: "Paste the whole invite you got, like exampledomain.com:16311#password.code, and press Enter. Then restart the game. Empty: no online play"),
                MenuRow.Info("Status", Status(), "The game's official servers always stay blocked")
            };
            if (Core.Active is { Trust: { Refused: true } })
                rows.Add(MenuRow.Button("This is another server", "Trust it", TrustNew,
                    note: "The server's code has changed. Somebody may be posing as it. Only trust it when its owner says that the server is new"));
            return rows;
        }

        private static void TrustNew()
        {
            Core.Active.Trust.Forget();
            Core.Settings.Remember(Core.Active.Name, "");
            ModLog.Msg("The next server that answers is trusted.");
        }

        public static string Explain(RelayProblem problem) => problem switch
        {
            RelayProblem.WrongPassword => "The server's password is missing or wrong. Paste the whole invite in Mod Manager > Settings > Server address",
            RelayProblem.TooManyTries => "Too many wrong passwords, so the server refuses this address for a minute",
            RelayProblem.OtherServer => "Another server than before answers on this address, so nothing was sent to it. Ask its owner, then look in Mod Manager > Settings",
            RelayProblem.OldServer => "The server is too old for this version of the mods. Its owner has to update it",
            _ => "The private server can't be reached"
        };

        /// <summary>Short, because it has to fit in one field of the journal.</summary>
        private static string Status()
        {
            ServerEntry server = Core.Active;
            if (Core.Settings.Address != (server?.Name ?? "") || server != null && server.Key != KeyNow()) return "Restart to apply";
            if (server == null) return Core.Settings.Problem != null ? "Not usable: all blocked" : "Not set: all blocked";
            if (SteamOwnership.Refused) return "Blocked: Steam check failed";
            if (server.Trust.Refused) return "Blocked: another server";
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
            return server.Relay.Problem switch
            {
                RelayProblem.WrongPassword => "Wrong password",
                RelayProblem.TooManyTries => "Too many tries, wait a minute",
                RelayProblem.OldServer => "The server needs an update",
                _ => NetworkGuard.LookupFailed(server.Host) ? "Server not found" : "Set, not connected"
            };
        }

        private static string KeyNow() => Convert.ToHexString(Invite.KeyOf(Core.Settings.Password));

        private static bool _statusFailed;

        /// <summary>Throws when it can't be used: the Mod Manager shows the message on the page.</summary>
        private static void Set(string value)
        {
            var (server, password, code) = (Core.Settings.Server, Core.Settings.Password, Core.Settings.Code);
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
                (Core.Settings.Server, Core.Settings.Password, Core.Settings.Code) = (server, password, code);
                ModLog.Error($"Could not save the server: {ex.Message}");
                throw new InvalidOperationException($"Could not save the server: {ex.Message}");
            }
        }
    }
}
