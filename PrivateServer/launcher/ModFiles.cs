using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

/// <summary>The files of the modded game that the launcher shows or changes.</summary>
internal static class ModFiles
{
    public static string Hash(string file)
    {
        using (SHA256 sha = SHA256.Create())
        using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
    }

    /// <summary>Writes the whole file or nothing, so a crash can't leave half a settings file.</summary>
    public static void WriteText(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string temporary = file + ".tmp";
        File.WriteAllText(temporary, text, new UTF8Encoding(false));
        if (File.Exists(file)) File.Replace(temporary, file, null);
        else File.Move(temporary, file);
    }

    /// <summary>The maker in our mods, with its length in front. In two parts, because the name isn't to be found in the launcher itself.</summary>
    private static readonly string Author = string.Concat(new[] { "\tTheFr", "idge" });

    /// <summary>
    /// The version in the MelonInfo of one of our mods, or null for a file that isn't ours. Every DLL has 1.0.0 as its file
    /// version, so this looks for the author in the DLL, with the version right before it (each text has its length in front).
    /// </summary>
    public static string ModVersion(string dll)
    {
        byte[] data = File.ReadAllBytes(dll), author = Encoding.ASCII.GetBytes(Author);
        for (int at = Array.IndexOf(data, author[0]); at >= 0; at = Array.IndexOf(data, author[0], at + 1))
        {
            if (at + author.Length > data.Length) break;
            int same = 1;
            while (same < author.Length && data[at + same] == author[same]) same++;
            if (same < author.Length) continue;
            for (int length = 1; length <= 40 && at - length - 1 >= 0; length++)
            {
                if (data[at - length - 1] != length) continue;
                string version = Encoding.ASCII.GetString(data, at - length, length);
                if (Regex.IsMatch(version, @"^\d[\w.+-]*$")) return version;
            }
        }
        return null;
    }

    /// <summary>The game's version, as text in one of its data files. Empty when it isn't found.</summary>
    public static string GameVersion(string game)
    {
        string file = Path.Combine(game, @"Phasmophobia_Data\globalgamemanagers");
        if (!File.Exists(file)) return "";
        Match match = Regex.Match(Encoding.GetEncoding(28591).GetString(File.ReadAllBytes(file)), @"(?<![\d.])\d+\.\d+\.\d+\.\d+(?![\d.])");
        return match.Success ? match.Value : "";
    }
}

/// <summary>UserData/ModToggles.json, the switches of the Mod Manager. Names the launcher doesn't know stay in it.</summary>
internal sealed class Toggles
{
    private readonly string _file;
    public Toggles(string modded) { _file = Path.Combine(modded, @"UserData\ModToggles.json"); }

    private Dictionary<string, object> Read()
    {
        if (!File.Exists(_file)) return new Dictionary<string, object>();
        return new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(_file)) ?? new Dictionary<string, object>();
    }

    private static string Key(Dictionary<string, object> all, string id)
    {
        return all.Keys.FirstOrDefault(k => k.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? id;
    }

    /// <summary>The player's choice, or "usual" when there is none yet, as in the mods. Throws when the file can't be read.</summary>
    public bool IsOn(string id, bool usual)
    {
        Dictionary<string, object> all = Read();
        object value;
        return all.TryGetValue(Key(all, id), out value) && value is bool ? (bool)value : usual;
    }

    /// <summary>Reads the file again first, so nothing the game saved is lost. A file that can't be read is never overwritten.</summary>
    public void Set(string id, bool on)
    {
        Dictionary<string, object> all = Read();
        all[Key(all, id)] = on;
        var json = new JavaScriptSerializer();
        ModFiles.WriteText(_file, "{\r\n" + string.Join(",\r\n", all.Select(p => "  " + json.Serialize(p.Key) + ": " + json.Serialize(p.Value))) + "\r\n}");
    }
}

/// <summary>UserData/PrivateServer.json. The rules for an address are those of PrivateServer/mod/Settings.cs and Secure/Invite.cs.</summary>
internal sealed class ServerAddress
{
    public const int DefaultPort = 16311;
    private readonly string _file;
    private static readonly string[] Official =
    {
        "unity.com", "unity3d.com", "photonengine.com", "photonengine.io", "photonengine.cn", "exitgames.com", "exitgamescloud.com",
        "vivox.com", "gameanalytics.com", "kineticgames.co.uk", "steampowered.com", "steamserver.net"
    };

    public ServerAddress(string modded) { _file = Path.Combine(modded, @"UserData\PrivateServer.json"); }

    /// <summary>Only the address, so the password is never on the screen.</summary>
    public string Read() { return Value("Server").Split('#')[0].Trim(); }

    public bool HasPassword { get { return Kept("Password") != ""; } }

    private string Value(string name)
    {
        if (!File.Exists(_file)) return "";
        var all = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(_file));
        object value;
        return all != null && all.TryGetValue(name, out value) ? ((value as string) ?? "").Trim() : "";
    }

    private string Kept(string name)
    {
        try { return Value(name); }
        catch (Exception) { return ""; } // a damaged file is replaced
    }

    /// <summary>
    /// Saves an invite (host:port#password.code), "host" or "host:port"; empty is allowed. With only the same address the password
    /// and the code stay. Returns what is wrong with it, or null.
    /// </summary>
    public string Save(string text)
    {
        text = (text ?? "").Trim();
        string password = "", code = "";
        int split = text.IndexOf('#');
        if (split >= 0)
        {
            Match secret = Regex.Match(text.Substring(split + 1).Trim(), "^([A-Za-z0-9_-]{8,64})?(?:\\.([a-km-np-z2-9]{20}))?$");
            if (!secret.Success) return "the part after the # isn't right; copy the whole invite again";
            password = secret.Groups[1].Value;
            code = secret.Groups[2].Value;
            text = text.Substring(0, split).Trim();
            if (text == "") return "the address is missing; copy the whole invite again";
        }
        if (text.Contains("://")) text = text.Substring(text.IndexOf("://", StringComparison.Ordinal) + 3);
        text = text.TrimEnd('/');
        if (text != "")
        {
            string host;
            int port;
            string error = Check(text, out host, out port);
            if (error != null) return error;
            text = host + ":" + port;
        }
        if (text != "" && text == Kept("Server"))
        {
            if (password == "") password = Kept("Password");
            if (code == "") code = Kept("Code");
        }
        var json = new JavaScriptSerializer();
        ModFiles.WriteText(_file, "{\r\n  \"Server\": " + json.Serialize(text) + ",\r\n  \"Password\": " + json.Serialize(password) + ",\r\n  \"Code\": " + json.Serialize(code) + "\r\n}");
        return null;
    }

    public static string Check(string text, out string host, out int port)
    {
        host = "";
        port = DefaultPort;
        text = (text ?? "").Trim();
        if (text == "") return "it is empty";
        int colon = text.LastIndexOf(':');
        if (colon >= 0)
        {
            ushort p;
            if (!ushort.TryParse(text.Substring(colon + 1), out p) || p == 0) return "the part after the : must be a port number from 1 to 65535";
            port = p;
            text = text.Substring(0, colon);
        }
        text = text.TrimEnd('.').ToLowerInvariant();
        UriHostNameType type = Uri.CheckHostName(text);
        if (type != UriHostNameType.Dns && type != UriHostNameType.IPv4) return "use a name or IPv4 address, like exampledomain.com:16311";
        bool number = text.Substring(text.LastIndexOf('.') + 1).All(char.IsDigit);
        if (number && (type == UriHostNameType.Dns || text.Count(c => c == '.') != 3)) return "that is not a complete IP address";
        if (Official.Any(o => text == o || text.EndsWith("." + o, StringComparison.Ordinal))) return "that is an official server, which the mod keeps blocked";
        host = text;
        return null;
    }

    /// <summary>Whether something answers on the server's port. It says nothing about the version of the server.</summary>
    public static bool Answers(string host, int port, int milliseconds)
    {
        using (var client = new TcpClient())
        {
            try
            {
                IAsyncResult connecting = client.BeginConnect(host, port, null, null);
                if (!connecting.AsyncWaitHandle.WaitOne(milliseconds)) return false;
                client.EndConnect(connecting);
                return true;
            }
            catch (SocketException) { return false; }
        }
    }
}
