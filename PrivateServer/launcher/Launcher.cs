using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Phasmophobia Modded launcher (unofficial fan mod)")]
[assembly: System.Reflection.AssemblyProduct("Phasmophobia Modded (unofficial)")]
[assembly: System.Reflection.AssemblyVersion("2.6.0.0")] // only for updates: a new launcher needs a higher one
[assembly: System.Reflection.AssemblyInformationalVersion(ModShared.PackVersion.Number)] // what players see

/// <summary>
/// Shows the launcher window (LauncherWindow.cs), then starts the modded game. The mods are either in the normal game folder
/// itself, or in a folder of their own, next to the normal one or on another drive. Only then are the game files linked,
/// again on every start, so game updates carry over (Game.cs).
/// Build with "build.cmd launcher" in the project folder; it uses the C# compiler that comes with Windows.
/// </summary>
internal static class Launcher
{
    private const string GameSettings = @"Software\Kinetic Games\Phasmophobia";

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
#if TEST
            if (args.Length > 0 && args[0] == "--picture") return Picture(args);
#endif
            string modded = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            var updates = new Updates(modded, Feed.Key);
            updates.TidyUp();
            string game = Game.Find(modded);
            Game.TidyLoader(modded);
            if (!Game.HasLoader(modded))
                throw new Exception("MelonLoader (version.dll) is missing from " + modded + ".");

            bool accept = args.Contains("--accept-update"), window = !accept && !args.Contains("--link-only");
            if (window) // always, so that players know they start through the launcher
            {
                Choice choice = Choice.Play;
                try { choice = new LauncherWindow(game, modded, updates).Show(); }
                catch (Exception ex)
                {
                    // The game must still start when only the window is broken. The checks below still count.
                    MessageBox.Show("The launcher window has a problem, so the game starts without it:\n\n" + ex.Message, "Phasmophobia Modded", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                if (choice == Choice.Close) return 0;
                if (choice == Choice.Restart)
                {
                    using (Process.Start(new ProcessStartInfo(Path.Combine(modded, Updates.LauncherName), Quoted(args)) { WorkingDirectory = modded, UseShellExecute = false })) { }
                    return 0;
                }
            }

            Game.ThrowWhenRunning();
            bool wasOff = Game.SwitchOn(modded);
            try { if (GameCheck.Needed(modded)) CheckVersion(game, modded, accept); }
            catch (Exception)
            {
                if (wasOff) Game.SwitchOff(modded); // or Steam would start the game with mods that don't fit
                throw;
            }
            if (!Game.InPlace(game, modded)) Game.Link(game, modded);
            if (accept)
                MessageBox.Show("This game version is now marked as checked. Modded mode starts normally until the next game update.", "Phasmophobia Modded", MessageBoxButtons.OK, MessageBoxIcon.Information);
            if (accept || args.Contains("--link-only")) return 0;

            var start = new ProcessStartInfo(Path.Combine(modded, "Phasmophobia.exe"), Quoted(args.Where(a => a != "--play")) /* an old shortcut can still have it */)
            {
                WorkingDirectory = modded,
                UseShellExecute = false
            };
            // Tells Steam which game this is. Otherwise Steam would start the normal game instead.
            start.EnvironmentVariables["SteamAppId"] = Game.AppId;
            start.EnvironmentVariables["SteamGameId"] = Game.AppId;
            Dictionary<string, object> badges = ReadBadges();
            using (Process process = Process.Start(start)) process.WaitForExit(); // keeps the Steam shortcut "running"
            CleanUp(badges);
            return 0;
        }
        catch (Exception ex)
        {
#if TEST
            string report = Environment.GetEnvironmentVariable("LAUNCHER_TEST_ERRORS");
            if (report != null) { File.WriteAllText(report, ex.Message); return 1; }
#endif
            MessageBox.Show(ex.Message, "Phasmophobia Modded", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }

    private static string Quoted(IEnumerable<string> args) { return string.Join(" ", args.Select(a => "\"" + a + "\"")); }

#if TEST
    /// <summary>--picture file.png modded-folder game-folder key-file scale [action]. The update address is the one in the modded folder.</summary>
    private static int Picture(string[] a)
    {
        var window = new LauncherWindow(a[3], a[2], new Updates(a[2], File.ReadAllText(a[4])));
        window.SavePicture(a[1], double.Parse(a[5], System.Globalization.CultureInfo.InvariantCulture), a.Length > 6 ? a[6] : "");
        window.Show();
        return 0;
    }
#endif

    /// <summary>Stops when the game was updated and the mods weren't checked with it yet: see GameCheck.</summary>
    private static void CheckVersion(string game, string modded, bool accept)
    {
        if (accept) GameCheck.Accept(game, modded);
        if (!GameCheck.IsChecked(game, modded))
            throw new Exception("Your Phasmophobia version is different from the one these mods were checked with, so modded mode is off to keep your account safe. The normal game still works: choose \"Play without mods\" in this launcher.\n\n" +
                                "What to do:\n" +
                                "1. In Steam, check that Phasmophobia has no update waiting, then try again.\n" +
                                "2. Still this message? The mods need an update. Look for one in this launcher or where you downloaded the mods, or try again later.");
    }

    /// <summary>
    /// Removes what the game keeps outside its folder, so the normal game doesn't pick it up: unsent Unity
    /// statistics, the private server's sign-in (the normal game signs in through Steam again) and its badges.
    /// </summary>
    private static void CleanUp(Dictionary<string, object> badges)
    {
        try
        {
            string unity = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), @"AppData\LocalLow\Kinetic Games\Phasmophobia\Unity");
            if (Directory.Exists(unity))
                foreach (string project in Directory.GetDirectories(unity))
                {
                    string events = Path.Combine(project, @"Analytics\ArchivedEvents");
                    if (Directory.Exists(events)) Directory.Delete(events, true);
                }

            using (RegistryKey settings = Registry.CurrentUser.OpenSubKey(GameSettings, true))
                if (settings != null)
                {
                    foreach (string name in settings.GetValueNames())
                        if (name.Contains("unity.services.authentication.") || IsBadgeList(name)) settings.DeleteValue(name);
                    foreach (KeyValuePair<string, object> badge in badges) settings.SetValue(badge.Key, badge.Value, RegistryValueKind.Binary);
                }
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not clean up after the modded session: " + ex.Message, "Phasmophobia Modded", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static bool IsBadgeList(string name) { return name.StartsWith("LastBadges_"); }

    /// <summary>The normal game's list of owned badges, to put back after the modded session.</summary>
    private static Dictionary<string, object> ReadBadges()
    {
        using (RegistryKey settings = Registry.CurrentUser.OpenSubKey(GameSettings))
            return settings == null ? new Dictionary<string, object>()
                : settings.GetValueNames().Where(n => IsBadgeList(n) && settings.GetValueKind(n) == RegistryValueKind.Binary).ToDictionary(n => n, n => settings.GetValue(n));
    }
}
