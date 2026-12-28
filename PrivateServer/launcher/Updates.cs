using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

/// <summary>One file of a release: a mod, the launcher or the manual. The names are those in release.json.</summary>
public sealed class ReleaseFile
{
    public string id { get; set; }
    public string name { get; set; }
    public string about { get; set; }
    public string version { get; set; }
    /// <summary>Where it goes in the modded folder.</summary>
    public string path { get; set; }
    public string url { get; set; }
    public long size { get; set; }
    public string sha256 { get; set; }
    /// <summary>Hashes of earlier releases of this file.</summary>
    public List<string> earlier { get; set; }
    /// <summary>The mods inside this one that each have their own switch. They were separate files before, which have to go. Null for most mods.</summary>
    public List<ReleasePart> parts { get; set; }
}

/// <summary>A mod that is part of another one. "id" is its switch, and the name its own file had.</summary>
public sealed class ReleasePart
{
    public string id { get; set; }
    public string name { get; set; }
    public string about { get; set; }
    /// <summary>Whether it is on for players who haven't chosen yet.</summary>
    public bool on { get; set; }
}

/// <summary>A song of the music mods, with its light colours and the short names for Twitch. Those are always there; the music only when it may be shared.</summary>
public sealed class ReleaseSong
{
    /// <summary>The file name without ".mp3", which is also its name in lights.json and aliases.json.</summary>
    public string title { get; set; }
    /// <summary>Null when the website doesn't have the music: then the player can add their own copy.</summary>
    public string url { get; set; }
    public long size { get; set; }
    public string sha256 { get; set; }
    public List<string> earlier { get; set; }
    public List<string> lights { get; set; }
    public List<string> aliases { get; set; }
}

public sealed class ReleaseNotes
{
    public int number { get; set; }
    public string date { get; set; }
    public List<string> notes { get; set; }
}

public sealed class Release
{
    public int number { get; set; }
    /// <summary>The web folder it was published in. Launchers up to 2.3.0 had it built in; the next one takes it from here, once. Null in older releases and in copies for other websites.</summary>
    public string source { get; set; }
    public string gameVersion { get; set; }
    /// <summary>SHA-256 of the GameAssembly.dll these mods were checked with.</summary>
    public string gameHash { get; set; }
    public List<ReleaseFile> files { get; set; }
    /// <summary>Mods from earlier releases that get no updates any more. Only installed when the player asks for one. Null in older releases.</summary>
    public List<ReleaseFile> archive { get; set; }
    /// <summary>Null in older releases.</summary>
    public List<ReleaseSong> songs { get; set; }
    /// <summary>Newest first.</summary>
    public List<ReleaseNotes> history { get; set; }
}

public enum FileState
{
    /// <summary>The same as in the release.</summary>
    Current,
    /// <summary>From an earlier release.</summary>
    Old,
    /// <summary>Never released, such as a test build. Only replaced when the player asks for it.</summary>
    Different,
    Missing
}

/// <summary>Lets something happen at most once per period, however often it is asked. The time counts from any fixed moment.</summary>
internal sealed class Limit
{
    private readonly TimeSpan _period;
    private TimeSpan? _last;
    public Limit(TimeSpan period) { _period = period; }

    /// <summary>How long until it may happen again.</summary>
    public TimeSpan Left(TimeSpan now) { return _last == null || now - _last.Value >= _period ? TimeSpan.Zero : _period - (now - _last.Value); }

    /// <summary>Whether it may happen now. If so, the period starts again.</summary>
    public bool Take(TimeSpan now)
    {
        if (Left(now) > TimeSpan.Zero) return false;
        _last = now;
        return true;
    }
}

/// <summary>The list at an address is signed well, but by somebody the player hasn't accepted there. Nothing of it is used.</summary>
internal sealed class UnknownOwner : Exception
{
    public readonly string Address, Key;
    /// <summary>Somebody else signed the mods at this address before.</summary>
    public readonly bool Changed;
    public UnknownOwner(string address, string key, bool changed)
        : base(changed ? "the mods at this address are signed by somebody else than before, so they aren't used" : "the mods at this address are signed by somebody you haven't accepted, so they aren't used")
    {
        Address = address;
        Key = key;
        Changed = changed;
    }
    /// <summary>Short enough to read to each other.</summary>
    public string Code { get { return Signer.Code(Key); } }
}

/// <summary>The public keys that sign releases.</summary>
internal static class Signer
{
    /// <summary>Whether this is a complete public key of 2048 bits or more, written the way .NET does.</summary>
    public static bool IsKey(string xml)
    {
        Match parts = Regex.Match(xml ?? "", @"^<RSAKeyValue><Modulus>([A-Za-z0-9+/]{342,1366}={0,2})</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>\z");
        if (!parts.Success) return false;
        try { return Convert.FromBase64String(parts.Groups[1].Value)[0] >= 0x80; }
        catch (FormatException) { return false; }
    }

    public static bool Signed(byte[] data, byte[] signature, string key)
    {
        using (var rsa = new RSACryptoServiceProvider { PersistKeyInCsp = false })
        {
            rsa.FromXmlString(key);
            return rsa.VerifyData(data, "SHA256", signature);
        }
    }

    public static string Code(string key)
    {
        using (SHA256 sha = SHA256.Create())
        {
            string all = BitConverter.ToString(sha.ComputeHash(Encoding.ASCII.GetBytes(key))).Replace("-", "");
            return string.Join(" ", Enumerable.Range(0, 5).Select(i => all.Substring(i * 4, 4)));
        }
    }
}

/// <summary>UserData/Launcher/updates.json: the player's update address, and what the launcher knows about every address it used.</summary>
internal sealed class UpdateSettings
{
    /// <summary>The web folder with release.json, ending in a slash. Empty when the player has none, or took it away.</summary>
    public string address { get; set; }
    /// <summary>The address that release.json in the same folder came from.</summary>
    public string from { get; set; }
    /// <summary>Who signs at an address: the public key the player accepted there, or "" for the key that is built in.</summary>
    public Dictionary<string, string> owners { get; set; }
    /// <summary>The newest release seen, by address and signer.</summary>
    public Dictionary<string, int> seen { get; set; }

    /// <summary>What was saved. When there is nothing yet, or it can't be read, everything is empty.</summary>
    public static UpdateSettings Read(string file)
    {
        UpdateSettings settings = null;
        try { if (File.Exists(file)) settings = new JavaScriptSerializer().Deserialize<UpdateSettings>(File.ReadAllText(file)); }
        catch (Exception) { }
        settings = settings ?? new UpdateSettings();
        string address, problem = Check(settings.address, out address);
        settings.address = problem == null ? address : "";
        settings.owners = settings.owners ?? new Dictionary<string, string>();
        settings.seen = settings.seen ?? new Dictionary<string, int>();
        return settings;
    }

    public void Write(string file) { ModFiles.WriteText(file, new JavaScriptSerializer().Serialize(this)); }

    /// <summary>Makes one spelling of an address: with a slash at the end, and without release.json. Returns what is wrong with it, or null. Empty is allowed.</summary>
    public static string Check(string text, out string address)
    {
        address = "";
        text = (text ?? "").Trim();
        if (text == "") return null;
        if (!text.Contains("://")) text = "https://" + text;
        Uri uri;
        if (!Uri.TryCreate(text, UriKind.Absolute, out uri) || uri.Host == "") return "that is not a web address, like https://example.com/mods/";
        bool safe = uri.Scheme == Uri.UriSchemeHttps;
#if TEST
        safe |= uri.Scheme == Uri.UriSchemeHttp && uri.Host == "localhost";
#endif
        if (!safe) return "it must start with https://";
        if (uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "") return "use only the address of the folder, without ?, # or a name and password";
        string folder = uri.GetLeftPart(UriPartial.Path);
        if (folder.EndsWith("/release.json", StringComparison.OrdinalIgnoreCase)) folder = folder.Substring(0, folder.Length - "release.json".Length);
        address = folder.TrimEnd('/') + "/";
        return null;
    }
}

/// <summary>
/// Gets releases from the player's update address and installs them. The release list is signed with a key that isn't on the
/// website, and has the hash of every file, so someone who can change the website still can't get other files installed.
/// </summary>
internal sealed class Updates
{
    public const string LauncherName = "Phasmophobia Modded.exe", ManualName = "Manual.html";
    /// <summary>These keep the game off the official servers or run the menu, so they can't be switched off or removed.</summary>
    public static readonly string[] Required = { "PrivateServer", "ModManager", "OfflineBypass" };
    private const string Bypass = "OfflineBypass", OldLoader = "Phasmo_Loader";
    private const string Aside = ".old";
    private const int MaxList = 4 << 20;

    private readonly string _modded, _key;
    private readonly object _gate = new object();
    private UpdateSettings _settings;
    private string Folder { get { return Path.Combine(_modded, @"UserData\Launcher"); } }
    /// <summary>Mods that were removed. They are kept here until the same mod is removed again.</summary>
    private string Removed { get { return Path.Combine(Folder, "removed"); } }
    private string Saved { get { return Path.Combine(Folder, "release.json"); } }
    private string SettingsFile { get { return Path.Combine(Folder, "updates.json"); } }

    /// <param name="key">The public key that counts for every address, as XML.</param>
    public Updates(string modded, string key)
    {
        _modded = modded;
        _key = key;
        _settings = UpdateSettings.Read(SettingsFile);
        TakeSource();
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; // off by default for programs like this one
    }

    // ---- the release list ----

    /// <summary>Where updates come from. Empty when the player has no address: then nothing is asked.</summary>
    public string Address { get { lock (_gate) return _settings.address; } }

    /// <summary>Saves another address; empty means no updates. Returns what is wrong with it, or null.</summary>
    public string SetAddress(string text)
    {
        string address, problem = UpdateSettings.Check(text, out address);
        if (problem == null) lock (_gate) Change(s => s.address = address);
        return problem;
    }

    /// <summary>From now on this key counts too, but only at this address. Only after the player agreed.</summary>
    public void Accept(UnknownOwner owner) { lock (_gate) Change(s => s.owners[owner.Address] = owner.Key); }

    /// <summary>Changes a copy and saves it, so what is used is always what is saved.</summary>
    private void Change(Action<UpdateSettings> change)
    {
        var json = new JavaScriptSerializer();
        var next = json.Deserialize<UpdateSettings>(json.Serialize(_settings));
        change(next);
        next.Write(SettingsFile);
        _settings = next;
    }

    /// <summary>
    /// Launchers up to 2.3.0 had their address built in and saved no setting. The release that brought this launcher says
    /// where it came from. That is only used when there never was a setting: an address the player took away stays away.
    /// </summary>
    private void TakeSource()
    {
        if (File.Exists(SettingsFile) || !File.Exists(Saved)) return;
        try
        {
            string signer, address;
            Release release = Check(Signed(File.ReadAllText(Saved), "", out signer));
            if (string.IsNullOrWhiteSpace(release.source) || UpdateSettings.Check(release.source, out address) != null) return;
            Change(s => { s.address = s.from = address; s.owners[address] = ""; s.seen[Seen(address, signer)] = release.number; });
        }
        catch (Exception) { } // not a list to trust, or it can't be saved now: then there is no address
    }

    private static string Seen(string address, string signer) { return address + " " + Signer.Code(signer); }

    /// <summary>The newest release. Throws with a reason when it can't be fetched or trusted.</summary>
    public Release Fetch(int milliseconds)
    {
        string text, signer, address = Address;
        if (address == "") throw new Exception("no update address is set");
        using (var memory = new MemoryStream())
        {
            try { Download(address, "release.json", memory, MaxList, milliseconds, null); }
            catch (WebException ex)
            {
                var answer = ex.Response as HttpWebResponse;
                if (answer != null && answer.StatusCode == HttpStatusCode.NotFound) throw new Exception("there are no mods at this address");
                throw;
            }
            text = Encoding.UTF8.GetString(memory.ToArray());
        }
        Release release = Check(Signed(text, address, out signer));
        lock (_gate)
        {
            if (address != _settings.address) throw new Exception("the update address was changed");
            string key = Seen(address, signer), owner;
            int before;
            // Per address, so another address can have other numbers. The same address never goes back.
            bool known = _settings.seen.TryGetValue(key, out before);
            if (known && release.number < before)
                throw new Exception("the website offers release " + release.number + ", which is older than " + before + " that was seen before");
            string now = signer == _key ? "" : signer;
            if (!File.Exists(Saved) || File.ReadAllText(Saved) != text) ModFiles.WriteText(Saved, text);
            if (!known || before != release.number || _settings.from != address || !_settings.owners.TryGetValue(address, out owner) || owner != now)
                Change(s => { s.from = address; s.owners[address] = now; s.seen[key] = release.number; });
        }
        return release;
    }

    /// <summary>The release of the last check, for the names of the mods without internet. Null when there is none.</summary>
    public Release FromLastTime()
    {
        string signer;
        try { lock (_gate) return File.Exists(Saved) ? Check(Signed(File.ReadAllText(Saved), _settings.from ?? "", out signer)) : null; }
        catch (Exception) { return null; } // damaged: the next check writes it again
    }

    /// <summary>What Publish-Release.ps1 does before it puts a list online. Only the built-in key counts.</summary>
    private Release Open(string text)
    {
        string signer;
        return Check(Signed(text, "", out signer));
    }

    /// <summary>
    /// The list inside, when its signature is good and by somebody who counts: the key that is built in, or the one the player
    /// accepted for this address. Another good signature gives an UnknownOwner.
    /// </summary>
    private string Signed(string text, string address, out string signer)
    {
        byte[] data, signature;
        string offered;
        try
        {
            var envelope = new JavaScriptSerializer { MaxJsonLength = MaxList }.Deserialize<Dictionary<string, string>>(text);
            data = Convert.FromBase64String(envelope["release"]);
            signature = Convert.FromBase64String(envelope["signature"]);
            envelope.TryGetValue("key", out offered);
        }
        catch (Exception) { throw new Exception("the website's answer isn't a release list"); }
        string list = Encoding.UTF8.GetString(data), owner;
        signer = _key;
        if (Signer.Signed(data, signature, _key)) return list;
        bool known = _settings.owners.TryGetValue(address, out owner);
        if (known && Signer.IsKey(owner) && Signer.Signed(data, signature, owner))
        {
            signer = owner;
            return list;
        }
        if (address != "" && Signer.IsKey(offered) && Signer.Signed(data, signature, offered)) throw new UnknownOwner(address, offered, known);
        throw new Exception("the release list isn't signed with the right key, so it isn't used");
    }

    /// <summary>Reads the list. Everything in it must belong where it says.</summary>
    private static Release Check(string list)
    {
        var json = new JavaScriptSerializer { MaxJsonLength = MaxList };
        var release = json.Deserialize<Release>(list);
        if (release.archive == null) release.archive = new List<ReleaseFile>();
        foreach (ReleaseFile file in release.files.Concat(release.archive))
            if (!Regex.IsMatch(file.path, @"^(Mods/[A-Za-z0-9_-]+\.dll|Phasmophobia Modded\.exe|Manual\.html)\z") || !Regex.IsMatch(file.url, @"^files/[0-9a-f]+/[A-Za-z0-9_.%-]+\z"))
                throw new Exception("the release has a file that doesn't belong there: " + file.path);
        foreach (ReleaseFile file in release.archive)
            if (!file.path.StartsWith("Mods/") || Required.Any(r => Same(file.path, "Mods/" + r + ".dll")) || release.files.Any(f => Same(f.path, file.path)))
                throw new Exception("the archive has a file that doesn't belong there: " + file.path);
        if (release.songs == null) release.songs = new List<ReleaseSong>();
        foreach (ReleaseSong song in release.songs)
            if (!IsTitle(song.title) || song.url != null && !Regex.IsMatch(song.url, @"^files/[0-9a-f]+/song\.mp3\z"))
                throw new Exception("the release has a song that doesn't belong there: " + song.title);
        // The files of parts are removed, so a part can never be a mod that has to stay.
        foreach (ReleasePart part in release.files.SelectMany(Parts))
            if (!IsModId(part.id) || Required.Contains(part.id, StringComparer.OrdinalIgnoreCase) || release.files.Any(f => Same(f.path, "Mods/" + part.id + ".dll")))
                throw new Exception("the release has a part that doesn't belong there: " + part.id);
        return release;
    }

    // ---- comparing ----

    public string Target(ReleaseFile file) { return Path.Combine(_modded, file.path.Replace('/', '\\')); }

    public FileState State(ReleaseFile file)
    {
        string target = Target(file);
        if (Parts(file).Any(p => File.Exists(ModPath(p.id)))) return FileState.Old; // installing it also removes those
        // A mod that everyone needs comes with "Update all", also when it is new.
        if (!File.Exists(target)) return file.path.StartsWith("Mods/") && Required.Any(r => Same(file.path, "Mods/" + r + ".dll")) ? FileState.Old : FileState.Missing;
        string hash = ModFiles.Hash(target);
        if (Same(hash, file.sha256)) return FileState.Current;
        return file.earlier != null && file.earlier.Any(e => Same(hash, e)) ? FileState.Old : FileState.Different;
    }

    private static IEnumerable<ReleasePart> Parts(ReleaseFile file) { return file.parts ?? Enumerable.Empty<ReleasePart>(); }
    private static bool IsModId(string id) { return id != null && Regex.IsMatch(id, @"^[A-Za-z0-9_-]+\z"); }
    private string ModPath(string id) { return Path.Combine(_modded, "Mods", id + ".dll"); }

    /// <summary>The separate mods that are still installed, while the release has them in another mod.</summary>
    public List<ReleasePart> OldMods(Release release)
    {
        return release.files.SelectMany(Parts).Where(p => File.Exists(ModPath(p.id))).ToList();
    }

    /// <summary>For a clean start: every mod of the release that the player has, and those that took the place of an old one.</summary>
    public List<ReleaseFile> ToReinstall(Release release)
    {
        return release.files.Where(f => f.path.StartsWith("Mods/") && State(f) != FileState.Missing).ToList();
    }

    private static bool Same(string a, string b) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

    /// <summary>
    /// After a game update modded mode stays off until these exact mods are known to work with it. A signed release says so,
    /// but only for its own files: with one other mod of ours in the folder, nothing changes here.
    /// </summary>
    public bool AcceptGame(Release release, string game)
    {
        string mods = Path.Combine(_modded, "Mods");
        if (!Directory.Exists(mods) || !File.Exists(Path.Combine(mods, "PrivateServer.dll"))) return false;
        if (GameCheck.IsChecked(game, _modded) || !Same(GameCheck.Current(game), release.gameHash)) return false;
        foreach (string dll in Directory.GetFiles(mods, "*.dll"))
        {
            ReleaseFile file = release.files.FirstOrDefault(f => Same(Target(f), dll));
            if (file == null ? ModFiles.ModVersion(dll) != null || Same(Path.GetFileName(dll), "PrivateServer.dll") : State(file) != FileState.Current) return false;
        }
        GameCheck.Accept(game, _modded);
        return true;
    }

    // ---- songs ----

    private const string Songs = "UserData/CustomCassettes/";
    private string SongFolder { get { return Path.Combine(_modded, @"UserData\CustomCassettes"); } }

    /// <summary>A plain file name that Windows accepts, so a song can never end up in another folder.</summary>
    private static bool IsTitle(string title)
    {
        return title != null && Regex.IsMatch(title, "^[^\\\\/:*?\"<>|\\x00-\\x1f]{1,150}\\z") && title.Trim(' ', '.') == title &&
            !Regex.IsMatch(title, @"^(con|prn|aux|nul|com\d|lpt\d)(\.|\z)", RegexOptions.IgnoreCase);
    }

    /// <summary>The music of a song, as a file that can be installed.</summary>
    public static ReleaseFile SongFile(ReleaseSong song)
    {
        return new ReleaseFile { id = song.title, name = song.title, about = song.title, version = "", path = Songs + song.title + ".mp3", url = song.url, size = song.size, sha256 = song.sha256, earlier = song.earlier };
    }

    /// <summary>Whether lights.json or aliases.json misses songs of the release. Throws when one can't be read.</summary>
    public bool ListsMiss(Release release) { return AddToLists(release, false); }

    /// <summary>Adds the light colours and short names the player doesn't have yet. What is already there stays, because it can be the player's own choice.</summary>
    public void AddLists(Release release) { AddToLists(release, true); }

    private bool AddToLists(Release release, bool write)
    {
        bool misses = false;
        foreach (string name in new[] { "lights.json", "aliases.json" })
        {
            string file = Path.Combine(SongFolder, name);
            var json = new JavaScriptSerializer();
            Dictionary<string, object> all = null;
            try { if (File.Exists(file)) all = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(file)); }
            catch (ArgumentException) { throw new Exception(name + " in the songs folder has a mistake in it, so nothing was added to it."); }
            catch (InvalidOperationException) { throw new Exception(name + " in the songs folder has a mistake in it, so nothing was added to it."); }
            all = all ?? new Dictionary<string, object>();
            int before = all.Count;
            foreach (ReleaseSong song in release.songs)
            {
                List<string> values = name == "lights.json" ? song.lights : song.aliases;
                if (values != null && values.Count > 0 && !all.Keys.Any(k => Same(k, song.title))) all[song.title] = values;
            }
            if (all.Count == before) continue;
            misses = true;
            if (write) ModFiles.WriteText(file, "{\r\n" + string.Join(",\r\n", all.Select(p => "  " + json.Serialize(p.Key) + ": " + json.Serialize(p.Value))) + "\r\n}");
        }
        return misses;
    }

    // ---- removing ----

    /// <summary>Takes one mod out of the Mods folder and keeps it in UserData/Launcher/removed.</summary>
    public void Remove(string id)
    {
        if (!IsModId(id) || Required.Contains(id, StringComparer.OrdinalIgnoreCase)) throw new Exception("This mod can't be removed.");
        if (Process.GetProcessesByName("Phasmophobia").Length > 0) throw new Exception("Phasmophobia is running. Close it first, then try again.");
        if (!File.Exists(ModPath(id))) throw new Exception("This mod isn't installed any more.");
        SetAside(id);
    }

    /// <summary>Whether the game plays on a private server without Offline Bypass. The window then installs it without asking.</summary>
    public bool MissesBypass { get { return File.Exists(ModPath("PrivateServer")) && !HasBypass(); } }

    private bool HasBypass() { return File.Exists(ModPath(Bypass)) && ModFiles.ModVersion(ModPath(Bypass)) != null; }

    /// <summary>Offline Bypass took the place of a loader that somebody else made. Without either the game closes itself, so the old one only goes when the new one is there.</summary>
    private void RemoveOldLoader()
    {
        string mods = Path.Combine(_modded, "Mods");
        if (!Directory.Exists(mods)) return;
        try
        {
            string[] old = Directory.GetFiles(mods, OldLoader + "*.dll");
            if (old.Length == 0 || !HasBypass()) return;
            foreach (string file in old) SetAside(Path.GetFileNameWithoutExtension(file));
        }
        catch (IOException) { } // the game runs: next time
        catch (UnauthorizedAccessException) { }
    }

    private void SetAside(string id)
    {
        Directory.CreateDirectory(Removed);
        string kept = Path.Combine(Removed, id + ".dll");
        // Not one that is in use: the check below fails before anything is changed.
        using (new FileStream(ModPath(id), FileMode.Open, FileAccess.Read, FileShare.Delete)) { }
        File.Copy(ModPath(id), kept, true);
        File.Delete(ModPath(id));
    }

    // ---- installing ----

    /// <summary>
    /// Downloads and checks everything first, and only then replaces files. When one can't be replaced, all old files come
    /// back. The old files also stay in UserData/Launcher/previous until the next update. A mod that has older separate mods
    /// in it takes their place: those are removed.
    /// </summary>
    public void Install(IList<ReleaseFile> files, Action<int> progress)
    {
        if (Process.GetProcessesByName("Phasmophobia").Length > 0) throw new Exception("Phasmophobia is running. Close it first, then update again.");
        string address = Address, downloads = Path.Combine(Folder, "download"), previous = Path.Combine(Folder, "previous");
        if (Directory.Exists(downloads)) Directory.Delete(downloads, true);
        try
        {
            Directory.CreateDirectory(downloads);
            long total = Math.Max(1, files.Sum(f => f.size)), done = 0;
            for (int i = 0; i < files.Count; i++)
            {
                ReleaseFile file = files[i];
                string temporary = Path.Combine(downloads, i.ToString());
                long before = done;
                try
                {
                    using (FileStream stream = File.Create(temporary))
                        Download(address, file.url, stream, file.size, 15000, got => progress((int)((before + got) * 100 / total)));
                }
                catch (WebException ex) { throw new Exception(file.name + " could not be downloaded (" + ex.Message + "). Nothing was changed."); }
                if (new FileInfo(temporary).Length != file.size || !Same(ModFiles.Hash(temporary), file.sha256))
                    throw new Exception("The download of " + file.name + " is damaged. Nothing was changed. Try again.");
                done += file.size;
            }

            if (Directory.Exists(previous)) Directory.Delete(previous, true);
            foreach (ReleaseFile file in files.Where(f => File.Exists(Target(f))))
            {
                string copy = Path.Combine(previous, file.path.Replace('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                File.Copy(Target(file), copy);
            }
            Replace(files, downloads);
        }
        finally
        {
            try { if (Directory.Exists(downloads)) Directory.Delete(downloads, true); }
            catch (IOException) { } // cleared at the next update
            catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Renames each old file and puts the new one in its place. That also works for this program while it runs.</summary>
    private void Replace(IList<ReleaseFile> files, string downloads)
    {
        var undo = new Stack<Action>();
        string busy = "";
        try
        {
            for (int i = 0; i < files.Count; i++)
            {
                string target = Target(files[i]), old = target + Aside, fresh = Path.Combine(downloads, i.ToString());
                busy = files[i].name;
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                if (File.Exists(target))
                {
                    File.Delete(old);
                    File.Move(target, old);
                    undo.Push(() => File.Move(old, target));
                }
                File.Move(fresh, target);
                undo.Push(() => File.Delete(target));
            }
            // Last, so that a power cut leaves a mod twice rather than not at all: then it is still an update.
            foreach (ReleasePart part in files.SelectMany(Parts).Where(p => File.Exists(ModPath(p.id))))
            {
                string id = part.id;
                busy = part.name;
                SetAside(id);
                undo.Push(() => File.Copy(Path.Combine(Removed, id + ".dll"), ModPath(id), true));
            }
        }
        catch (Exception ex)
        {
            while (undo.Count > 0) undo.Pop()();
            throw new Exception(busy + " could not be replaced, so everything is as it was before: " + ex.Message);
        }
        TidyUp();
    }

    /// <summary>
    /// Clears old files that were put aside. When an update was cut off, such as by a power cut, a file can be missing:
    /// then the old one comes back. Also removes the old loader.
    /// </summary>
    public void TidyUp()
    {
        foreach (string folder in new[] { _modded, Path.Combine(_modded, "Mods"), SongFolder }.Where(Directory.Exists))
            foreach (string old in Directory.GetFiles(folder, "*" + Aside))
            {
                string target = old.Substring(0, old.Length - Aside.Length);
                bool ours = target.EndsWith(folder == SongFolder ? ".mp3" : ".dll", StringComparison.OrdinalIgnoreCase) && folder != _modded || Same(Path.GetFileName(target), LauncherName) || Same(Path.GetFileName(target), ManualName);
                if (!ours) continue;
                try
                {
                    if (File.Exists(target)) File.Delete(old);
                    else File.Move(old, target);
                }
                catch (IOException) { } // the launcher that is being replaced still runs: next time
                catch (UnauthorizedAccessException) { }
            }
        RemoveOldLoader();
    }

    /// <summary>Never reads more than the size it was promised.</summary>
    private static void Download(string address, string path, Stream to, long limit, int milliseconds, Action<long> progress)
    {
        var request = (HttpWebRequest)WebRequest.Create(address + path);
        request.UserAgent = "PhasmophobiaModdedLauncher/2.4";
        request.Timeout = request.ReadWriteTimeout = milliseconds;
        request.AllowAutoRedirect = false;
        using (var response = (HttpWebResponse)request.GetResponse())
        using (Stream from = response.GetResponseStream())
        {
            if (response.StatusCode != HttpStatusCode.OK) throw new WebException("the website answered " + (int)response.StatusCode);
            var buffer = new byte[81920];
            long got = 0;
            for (int read; (read = from.Read(buffer, 0, buffer.Length)) > 0;)
            {
                got += read;
                if (got > limit) throw new WebException("the file is larger than it should be");
                to.Write(buffer, 0, read);
                if (progress != null) progress(got);
            }
        }
    }
}

/// <summary>
/// Mods can fail to load after a game update. Without the private server mod the game would contact the official servers
/// with MelonLoader running, so modded mode stays off until the mods are known to work. game-version.txt has the hash of
/// the game code they were checked with.
/// </summary>
internal static class GameCheck
{
    private static string Saved(string modded) { return Path.Combine(modded, "game-version.txt"); }
    public static string Current(string game) { return ModFiles.Hash(Path.Combine(game, "GameAssembly.dll")); }
    public static void Accept(string game, string modded) { File.WriteAllText(Saved(modded), Current(game)); }

    /// <summary>
    /// With the private server mod the game plays on the private server. Without it (standalone mods) the game uses the
    /// official servers like the normal game, so there is nothing to guard.
    /// </summary>
    public static bool Needed(string modded) { return File.Exists(Path.Combine(modded, @"Mods\PrivateServer.dll")); }

    public static bool IsChecked(string game, string modded)
    {
        return File.Exists(Saved(modded)) && File.ReadAllText(Saved(modded)).Trim().Equals(Current(game), StringComparison.OrdinalIgnoreCase);
    }
}
