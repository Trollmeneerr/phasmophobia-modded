using System;
using System.IO;
using System.Security.Cryptography;
using MelonLoader.Utils;

namespace OfflineBypass
{
    /// <summary>
    /// Mods made for another version of the game can fail to load, and then nothing blocks the official servers. The launcher
    /// checks this too, but the game can also be started from Steam. game-version.txt has the hash of the game code that these
    /// mods were checked with; without that file there is nothing to compare.
    /// </summary>
    internal static class GameVersion
    {
        public const string Text = "Phasmophobia was updated, and these mods were not checked with the new version yet.\n\n" +
                                   "Open the Phasmophobia Modded launcher and look for an update.";

        public static bool Changed() => Changed(MelonEnvironment.GameRootDirectory);

        internal static bool Changed(string folder)
        {
            string saved = Path.Combine(folder, "game-version.txt");
            if (!File.Exists(saved)) return false;
            using var sha = SHA256.Create();
            using FileStream code = File.OpenRead(Path.Combine(folder, "GameAssembly.dll"));
            return !Convert.ToHexString(sha.ComputeHash(code)).Equals(File.ReadAllText(saved).Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }
}
