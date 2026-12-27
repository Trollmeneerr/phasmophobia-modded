using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Phasmophobia Modded installer (unofficial fan mod)")]
[assembly: System.Reflection.AssemblyProduct("Phasmophobia Modded (unofficial)")]
[assembly: System.Reflection.AssemblyVersion("1.4.0.0")]

/// <summary>
/// Copies the modded folder next to the normal game (on the Windows drive when the game's drive is exFAT or FAT32), adds
/// a desktop shortcut and opens the manual.
/// </summary>
internal static class Installer
{
    private const string Title = "Phasmophobia Modded";
    private const string DotNetDownload = "https://aka.ms/dotnet/6.0/dotnet-runtime-win-x64.exe";

    [STAThread]
    private static int Main(string[] args)
    {
        bool quiet = args.Contains("--quiet");
        try
        {
            string here = AppDomain.CurrentDomain.BaseDirectory, files = Path.Combine(here, "files");
            if (!File.Exists(Path.Combine(files, "Phasmophobia Modded.exe")))
                throw new Exception("Unzip everything first: right-click the zip, choose Extract All, then run Install.exe from the new folder.");
            if (Process.GetProcessesByName("Phasmophobia").Length > 0) throw new Exception("Close Phasmophobia first, then run Install.exe again.");

            string common = args.FirstOrDefault(a => !a.StartsWith("--")) ?? FindCommonFolder(args, quiet);
            string game = Path.Combine(common, "Phasmophobia"), target = Path.Combine(common, Title);
            // The game files are linked, which exFAT and FAT32 drives can't do. Then the modded folder goes on the
            // Windows drive, and the launcher links the game's data across drives and copies only the small program files.
            if (!CanLink(target))
            {
                target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Title);
                if (!CanLink(target))
                    throw new Exception("Phasmophobia and Windows are both on drives that can't be used for this (exFAT or FAT32). Move Phasmophobia to an NTFS drive in Steam: right-click Phasmophobia, Properties, Installed Files, Move install folder. Then run Install.exe again.");
                if (new DriveInfo(Path.GetPathRoot(target)).AvailableFreeSpace < 2L << 30)
                    throw new Exception("There isn't enough room on the Windows drive (" + Path.GetPathRoot(target) + "). Phasmophobia's drive can't be used for this (exFAT or FAT32), so about 2 GB is needed there. Free up some space, then run Install.exe again.");
            }
            CopyFolder(files, target);
            string saved = Path.Combine(target, "game-folder.txt");
            if (Path.GetDirectoryName(target) != common) File.WriteAllText(saved, game);
            else if (File.Exists(saved)) File.Delete(saved);
            File.Copy(Path.Combine(here, "Manual.html"), Path.Combine(target, "Manual.html"), true);
            if (quiet) return 0;

            AddShortcut(Path.Combine(target, "Phasmophobia Modded.exe"), Path.Combine(game, "Phasmophobia.exe"));
            Process.Start(Path.Combine(target, "Manual.html"));
            if (!HasDotNet6() && MessageBox.Show("Almost done. The mods need Microsoft's free .NET 6 runtime, which isn't on this PC yet.\n\nDownload it from Microsoft now? Run the downloaded file once.",
                    Title, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                Process.Start(DotNetDownload);
            else
                MessageBox.Show("Installed. Start it with the Phasmophobia Modded shortcut on your desktop. The manual shows how to add it to Steam.", Title);
            return 0;
        }
        catch (Exception ex)
        {
            if (!quiet) MessageBox.Show(ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    /// <summary>
    /// The folder that holds Phasmophobia, in any Steam library on any drive. Asks when it can't be found.
    /// For testing, --steam=folder replaces the real Steam folder.
    /// </summary>
    private static string FindCommonFolder(string[] args, bool quiet)
    {
        string test = args.FirstOrDefault(a => a.StartsWith("--steam="));
        string steam = test != null ? test.Substring(8) : Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (steam != null)
        {
            var libraries = new List<string> { steam.Replace('/', '\\') };
            string list = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(list))
                foreach (Match match in Regex.Matches(File.ReadAllText(list), "\"path\"\\s+\"([^\"]+)\""))
                    libraries.Add(match.Groups[1].Value.Replace(@"\\", @"\"));

            // Steam keeps the manifest only in the library where the game is really installed, not next to old leftovers.
            foreach (string library in libraries)
                if (File.Exists(Path.Combine(library, @"steamapps\appmanifest_739630.acf")) &&
                    File.Exists(Path.Combine(library, @"steamapps\common\Phasmophobia\Phasmophobia.exe")))
                    return Path.Combine(library, @"steamapps\common");
        }
        if (quiet) throw new Exception("Phasmophobia was not found.");

        MessageBox.Show("Phasmophobia wasn't found automatically. Click OK, then choose Phasmophobia.exe in your normal game folder.\n\n" +
                        "To find that folder in Steam: right-click Phasmophobia, Manage, Browse local files.", Title);
        using (var dialog = new OpenFileDialog { Title = "Choose Phasmophobia.exe", Filter = "Phasmophobia.exe|Phasmophobia.exe" })
        {
            if (dialog.ShowDialog() != DialogResult.OK) throw new Exception("Nothing was installed.");
            string game = Path.GetDirectoryName(dialog.FileName);
            if (!Path.GetFileName(game).Equals("Phasmophobia", StringComparison.OrdinalIgnoreCase))
                throw new Exception("Choose Phasmophobia.exe in the normal game folder, which is named Phasmophobia.");
            return Path.GetDirectoryName(game);
        }
    }

    private static void CopyFolder(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        foreach (string folder in Directory.GetDirectories(source)) CopyFolder(folder, Path.Combine(target, Path.GetFileName(folder)));
    }

    private static bool HasDotNet6()
    {
        string runtimes = Path.Combine(Environment.GetEnvironmentVariable("ProgramW6432") ?? @"C:\Program Files", @"dotnet\shared\Microsoft.NETCore.App");
        return Directory.Exists(runtimes) && Directory.GetDirectories(runtimes, "6.0.*").Length > 0;
    }

    private static bool CanLink(string folder)
    {
        return !new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))).DriveFormat.Contains("FAT");
    }

    private static void AddShortcut(string program, string icon)
    {
        Type type = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(type);
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Title + ".lnk");
        object link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
        Action<string, string> set = (name, value) => link.GetType().InvokeMember(name, BindingFlags.SetProperty, null, link, new object[] { value });
        set("TargetPath", program);
        set("WorkingDirectory", Path.GetDirectoryName(program));
        set("IconLocation", icon + ",0");
        link.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
    }
}
