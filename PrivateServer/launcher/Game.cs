using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

/// <summary>
/// Where the game is, and what the launcher does with its files. There are two ways to have the mods:
/// "in place", with everything in the normal game folder, and in a separate folder that gets links to the game's files.
/// </summary>
internal static class Game
{
    public const string AppId = "739630";
    private const string Program = "Phasmophobia.exe", DataFolder = "Phasmophobia_Data", GameFolderFile = "game-folder.txt";
    /// <summary>Loads the mods. With another name the game starts without them.</summary>
    private const string Loader = "version.dll", LoaderAside = "version.dll.off";
    private static readonly string[] ModFolders = { "MelonLoader", "Mods", "Plugins", "UserData", "UserLibs", "backup", "ModdedSave", "GamePlugins" };
    private static readonly string[] LoaderFiles = { Loader, "winhttp.dll", "winmm.dll", "dobby.dll" };

    // ---- finding it ----

    /// <summary>
    /// The normal game: next to this folder, or, when the game is on a drive that can't link files (exFAT, FAT32) and this
    /// folder had to go elsewhere, where game-folder.txt says. The answer is this folder itself when the mods are in the
    /// normal game folder. A separate folder has the game's program too, as a link, so that alone says nothing.
    /// </summary>
    public static string Find(string modded)
    {
        string game = Path.Combine(Path.GetDirectoryName(modded) ?? modded, "Phasmophobia"), saved = Path.Combine(modded, GameFolderFile);
        bool found = File.Exists(Path.Combine(game, Program)), elsewhere = !found && File.Exists(saved);
        if (elsewhere)
        {
            game = File.ReadAllText(saved).Trim();
            found = File.Exists(Path.Combine(game, Program));
        }
        if (found) return SameFolder(game, modded) ? modded : game;
        if (!elsewhere && HasOwnGame(modded)) return modded;
        throw new Exception("The normal game was not found at " + game + ".\n\nPut all files of the download in the game's own folder, next to Phasmophobia.exe. Do you use a separate folder for the mods? Then run Install.exe again.");
    }

    /// <summary>Whether the mods are in the normal game folder itself. Then nothing may be linked or deleted.</summary>
    public static bool InPlace(string game, string modded) { return SameFolder(game, modded); }

    /// <summary>A separate folder has links in its data folder, or is one link as a whole.</summary>
    private static bool HasOwnGame(string folder)
    {
        string data = Path.Combine(folder, DataFolder);
        return File.Exists(Path.Combine(folder, Program)) && Directory.Exists(data) && !IsLink(data) && !Directory.GetDirectories(data).Any(IsLink);
    }

    private static bool SamePath(string a, string b)
    {
        return Path.GetFullPath(a).TrimEnd('\\', '/').Equals(Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Also sees that two different paths lead to the same folder, such as through a link or a drive letter of its own.</summary>
    private static bool SameFolder(string a, string b)
    {
        if (SamePath(a, b)) return true;
        FolderInfo one, two;
        return Identify(a, out one) && Identify(b, out two) && one.Volume == two.Volume && one.IndexHigh == two.IndexHigh && one.IndexLow == two.IndexLow;
    }

    private static bool Identify(string folder, out FolderInfo info)
    {
        info = new FolderInfo();
        IntPtr handle = CreateFile(folder, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero); // only to ask what it is
        if (handle == new IntPtr(-1)) return false;
        try { return GetFileInformationByHandle(handle, out info); }
        finally { CloseHandle(handle); }
    }

    // ---- with or without mods ----

    /// <summary>Whether the mod loader is there, switched on or off.</summary>
    public static bool HasLoader(string modded) { return File.Exists(Path.Combine(modded, Loader)) || File.Exists(Path.Combine(modded, LoaderAside)); }

    /// <summary>Someone installed the mods again while they were switched off: the new loader counts, and the one that was set aside goes.</summary>
    public static void TidyLoader(string modded)
    {
        string aside = Path.Combine(modded, LoaderAside);
        if (!File.Exists(Path.Combine(modded, Loader)) || !File.Exists(aside)) return;
        try { File.Delete(aside); }
        catch (IOException) { } // it does nothing under this name
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Puts the mod loader back when it was set aside. True when that was needed.</summary>
    public static bool SwitchOn(string modded)
    {
        TidyLoader(modded);
        if (File.Exists(Path.Combine(modded, Loader))) return false;
        Rename(modded, LoaderAside, Loader, "The mods can't be switched on");
        return true;
    }

    /// <summary>Sets the mod loader aside, so the game in this folder starts without mods. True when it was on.</summary>
    public static bool SwitchOff(string modded)
    {
        if (!File.Exists(Path.Combine(modded, Loader))) return false;
        string aside = Path.Combine(modded, LoaderAside);
        if (File.Exists(aside)) // an older one: see TidyLoader
            try { File.Delete(aside); }
            catch (Exception ex) { throw new Exception("The mods can't be switched off, so nothing was changed: " + ex.Message); }
        Rename(modded, Loader, LoaderAside, "The mods can't be switched off");
        return true;
    }

    private static void Rename(string folder, string from, string to, string problem)
    {
        try { File.Move(Path.Combine(folder, from), Path.Combine(folder, to)); }
        catch (Exception ex) { throw new Exception(problem + ", so nothing was changed: " + ex.Message + "\n\nIs the game still closing? Wait a moment and try again."); }
    }

    /// <summary>Starts the normal game through Steam. In place, the mods are switched off first. When Steam can't be started, they are on again.</summary>
    /// <param name="open">Opens an address in Windows.</param>
    public static void PlayWithoutMods(string game, string modded, Action<string> open)
    {
        ThrowWhenRunning();
        bool off = InPlace(game, modded) && SwitchOff(modded);
        try { open("steam://rungameid/" + AppId); }
        catch (Exception ex)
        {
            if (off) SwitchOn(modded);
            throw new Exception("Steam could not be started: " + ex.Message);
        }
    }

    public static bool IsRunning() { return Process.GetProcessesByName("Phasmophobia").Length > 0; }
    public static void ThrowWhenRunning() { if (IsRunning()) throw new Exception("Phasmophobia is already running. Close it first."); }

    // ---- links for a separate folder ----

    /// <summary>Links the game files again, so game updates carry over. The normal folder is only read.</summary>
    public static void Link(string game, string modded)
    {
        NotTheSame(game, modded);
        // Files can only be linked on the same drive. Otherwise the small program files are copied, and the large data
        // folder is linked as a whole (folder links work across drives); it then has no room for GamePlugins.
        bool otherDrive = !string.Equals(Path.GetPathRoot(Path.GetFullPath(game)), Path.GetPathRoot(Path.GetFullPath(modded)), StringComparison.OrdinalIgnoreCase);
        foreach (string source in Directory.GetFiles(game))
        {
            string name = Path.GetFileName(source), extension = Path.GetExtension(name).ToLowerInvariant();
            bool program = extension == ".exe" || extension == ".dll";
            // The normal folder can have the mods too, with a launcher of its own.
            if (!program || LoaderFiles.Contains(name, StringComparer.OrdinalIgnoreCase) || name.Equals(Updates.LauncherName, StringComparison.OrdinalIgnoreCase)) continue;

            LinkFile(source, Path.Combine(modded, name), otherDrive);
        }

        foreach (string source in Directory.GetDirectories(game))
        {
            string name = Path.GetFileName(source);
            if (name.Equals(DataFolder, StringComparison.OrdinalIgnoreCase) || ModFolders.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            LinkFolder(source, Path.Combine(modded, name));
        }

        if (otherDrive)
        {
            LinkFolder(Path.Combine(game, DataFolder), Path.Combine(modded, DataFolder));
            return; // never copy GamePlugins: the data folder is the normal game's own
        }

        // Modded mode has its own plugin folder, so extra DLLs never end up in the normal game.
        string data = Path.Combine(game, DataFolder), moddedData = Path.Combine(modded, DataFolder);
        Mirror(data, moddedData, "Plugins");
        Mirror(Path.Combine(data, "Plugins"), Path.Combine(moddedData, "Plugins"), "x86_64");
        string plugins = Path.Combine(moddedData, @"Plugins\x86_64");
        Mirror(Path.Combine(data, @"Plugins\x86_64"), plugins, null);

        string extra = Path.Combine(modded, "GamePlugins");
        if (!Directory.Exists(extra)) return;
        foreach (string source in Directory.GetFiles(extra, "*.dll"))
        {
            string target = Path.Combine(plugins, Path.GetFileName(source));
            File.Delete(target); // it may be a link to the game's own file, which must not be overwritten
            File.Copy(source, target);
        }
    }

    /// <summary>The last guard for the game's own files: linking deletes the target first, so from a folder to itself nothing would be left.</summary>
    private static void NotTheSame(string source, string target)
    {
        if (SameFolder(source, target)) throw new Exception("Stopped, because this would delete the game's own files in " + target + ". Nothing was changed there.");
    }

    /// <summary>Makes target a real folder with links to everything in source, except the subfolder "own".</summary>
    internal static void Mirror(string source, string target, string own)
    {
        if (SamePath(source, target)) NotTheSame(source, target);
        if (IsLink(target)) Directory.Delete(target); // removes only the link
        NotTheSame(source, target);
        Directory.CreateDirectory(target);
        foreach (string old in Directory.GetFiles(target)) File.Delete(old);
        foreach (string file in Directory.GetFiles(source)) LinkFile(file, Path.Combine(target, Path.GetFileName(file)), false);
        foreach (string folder in Directory.GetDirectories(source))
            if (Path.GetFileName(folder) != own) LinkFolder(folder, Path.Combine(target, Path.GetFileName(folder)));
    }

    private static bool IsLink(string folder)
    {
        return Directory.Exists(folder) && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0;
    }

    internal static void LinkFile(string source, string target, bool copy)
    {
        NotTheSame(Path.GetDirectoryName(source), Path.GetDirectoryName(target));
        if (copy)
        {
            // A copy is only renewed when the game changed the file.
            var from = new FileInfo(source);
            var to = new FileInfo(target);
            if (to.Exists && to.Length == from.Length && to.LastWriteTimeUtc == from.LastWriteTimeUtc) return;
        }
        File.Delete(target);
        if (!CreateHardLink(target, source, IntPtr.Zero)) File.Copy(source, target);
    }

    private static void LinkFolder(string source, string target)
    {
        if (Directory.Exists(target)) return;
        var link = new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + target + "\" \"" + source + "\"") { UseShellExecute = false, CreateNoWindow = true };
        using (Process process = Process.Start(link)) process.WaitForExit();
        if (!Directory.Exists(target)) throw new Exception("Could not link " + source + ".");
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLink(string link, string existing, IntPtr security);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct FolderInfo { public uint Attributes; public long Created, Used, Written; public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow; }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandle(IntPtr file, out FolderInfo info);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
}
