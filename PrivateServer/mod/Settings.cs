using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using MelonLoader;
using MelonLoader.Utils;
using PrivateServer.Secure;

namespace PrivateServer
{
    /// <summary>
    /// UserData/PrivateServer.json: the server as exampledomain.com:port, its password, and the code of its certificate. Edit it by hand or in Mod Manager >
    /// Settings > Server address. Empty means no private server: every connection is blocked.
    /// </summary>
    public sealed class Settings
    {
        public const int DefaultPort = 16311;
        private static string FilePath => Path.Combine(MelonEnvironment.UserDataDirectory, "PrivateServer.json");

        public string Server { get; set; } = "";
        public string Password { get; set; } = "";

        /// <summary>From the invite, or remembered from the first connection. See Secure/ServerTrust.cs.</summary>
        public string Code { get; set; } = "";

        /// <summary>Servers of the game itself. Allowing one of these as "private server" would undo the block.</summary>
        private static readonly string[] Official =
        {
            "unity.com", "unity3d.com", "photonengine.com", "photonengine.io", "photonengine.cn", "exitgames.com", "exitgamescloud.com",
            "vivox.com", "gameanalytics.com", "kineticgames.co.uk", "steampowered.com", "steamserver.net"
        };

        [JsonIgnore] public string Host => CheckAddress(Server, out string host, out _) == null ? host : "";
        [JsonIgnore] public int Port => CheckAddress(Server, out _, out int port) == null ? port : DefaultPort;
        [JsonIgnore] public string Address => Host == "" ? "" : $"{Host}:{Port}";

        /// <summary>What is wrong with the saved settings, or null. An empty server is not a problem.</summary>
        [JsonIgnore] public string Problem { get; private set; }

        public static Settings Load()
        {
            Settings settings;
            try
            {
                settings = File.Exists(FilePath) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings() : new Settings();
            }
            catch (Exception ex)
            {
                // A broken file must never lead to the official servers: start without a server.
                ModLog.Error($"{FilePath} could not be read, so every connection is blocked: {ex.Message}");
                return new Settings { Problem = "The settings file PrivateServer.json can't be read" };
            }
            settings.Server = (settings.Server ?? "").Trim();
            (settings.Password, settings.Code) = ((settings.Password ?? "").Trim(), (settings.Code ?? "").Trim());
            if (settings.Server.Contains('#')) // a whole invite, put in the file by hand
            {
                string wrong = settings.SetServer(settings.Server);
                if (wrong != null) return new Settings { Server = settings.Server, Problem = $"The saved server address can't be used: {wrong}" };
            }
            string error = settings.Server == "" ? null : CheckAddress(settings.Server, out _, out _);
            if (error != null) settings.Problem = $"The saved server address can't be used: {error}";
            try
            {
                settings.Save(); // drops fields from older versions
            }
            catch (Exception ex)
            {
                ModLog.Error($"{FilePath} can't be written, so a new server won't be remembered: {ex.Message}");
            }
            return settings;
        }

        public void Save() =>
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));

        /// <summary>Remembers the code of the server's certificate. On any thread.</summary>
        public void Remember(string address, string code)
        {
            lock (this)
            {
                if (Address != address) return; // the player chose another server in the meantime
                Code = code;
                try { Save(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    ModLog.Error($"The server's code can't be saved, so it isn't remembered after this session: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Sets the server from "host", "host:port" or an invite. The password and code stay when only the same address is given.
        /// Returns an error to show, or null.
        /// </summary>
        public string SetServer(string text)
        {
            string wrong = Invite.Read(text, out text, out string password, out string code);
            if (wrong != null) return wrong;
            if (text.Contains("://")) text = text[(text.IndexOf("://", StringComparison.Ordinal) + 3)..];
            text = text.TrimEnd('/');
            string before = Address;
            if (text == "") Server = "";
            else
            {
                string error = CheckAddress(text, out string host, out int port);
                if (error != null) return error;
                Server = $"{host}:{port}";
            }
            bool same = Address == before;
            if (password != "" || !same) Password = password;
            if (code != "" || !same) Code = code;
            Problem = null;
            return null;
        }

        /// <summary>Splits "host" or "host:port". Returns what is wrong with it in plain words, or null when it's fine.</summary>
        private static string CheckAddress(string text, out string host, out int port)
        {
            host = "";
            port = DefaultPort;
            text = (text ?? "").Trim();
            if (text == "") return "it is empty";

            int colon = text.LastIndexOf(':');
            if (colon >= 0)
            {
                if (!ushort.TryParse(text[(colon + 1)..], out ushort p) || p == 0)
                    return "the part after the : must be a port number from 1 to 65535";
                port = p;
                text = text[..colon];
            }
            text = text.TrimEnd('.').ToLowerInvariant();
            UriHostNameType type = Uri.CheckHostName(text);
            if (type is not (UriHostNameType.Dns or UriHostNameType.IPv4)) return "use a name or IPv4 address, like exampledomain.com:16311";
            // Windows also takes "1.2.3" as an address and "1.2.3.456" as a name; here both are typos.
            bool number = text[(text.LastIndexOf('.') + 1)..].All(char.IsDigit);
            if (number && (type == UriHostNameType.Dns || text.Count(c => c == '.') != 3)) return "that is not a complete IP address";
            if (Official.Any(o => text == o || text.EndsWith("." + o, StringComparison.Ordinal))) return "that is an official server, which this mod keeps blocked";
            host = text;
            return null;
        }
    }
}
