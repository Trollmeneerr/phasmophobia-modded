using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using MelonLoader;

namespace ModManager
{
    public sealed class ModInfo
    {
        public string Id { get; init; }
        public string Name { get; init; }
        public bool CanToggle { get; init; }

        /// <summary>What the mod does, shown under the page while the player points at it.</summary>
        public string Description { get; init; }

        /// <summary>One of the mods in <see cref="ModList.Qol"/>.</summary>
        public bool InQol { get; init; }

        /// <summary>The separate mod from before Phasmophobia QOL, which now runs instead of the newer one in it.</summary>
        public bool Old { get; init; }
    }

    public static class ModList
    {
        /// <summary>Switching these off would break the modded game or let it reach the official servers.</summary>
        private static readonly string[] Required = { "ModManager", "PrivateServer", "OfflineBypass" };

        /// <summary>One file with several mods, which each have their own switch, settings and keys.</summary>
        public const string Qol = "PhasmophobiaQOL";
        private static readonly string[] QolParts = { "GhostBookOrderMod", "NavMeshFixer", "PrestigeButtonHider", "RealisticSound", "CameraScreens", "SmootherFrames" };

        /// <summary>Plain names and descriptions of the known mods. Say it here when a switch doesn't work right away.</summary>
        private static readonly Dictionary<string, (string Name, string Description)> Known = new(StringComparer.OrdinalIgnoreCase)
        {
            ["CameraScreens"] = ("Faster Cameras", "Photo and video cameras slow the game down less. Choose under Settings how much their screens may cost"),
            ["CustomCassettes"] = ("Custom Cassettes", "Tapes with your own songs, on maps with a cassette player. The switch works from the next contract"),
            ["CustomGhosts"] = ("Custom Ghosts", "New ghosts to hunt. Everyone in the lobby needs this mod. Switch it in the lobby, not during a contract"),
            ["GhostAIDebug"] = ("Ghost AI Debug", "Shows where the ghost is and where it goes. This gives the ghost away!"),
            ["GhostBookOrderMod"] = ("Ghost Book Order", "The ghosts in your journal. On: in the order they were released. Off: from A to Z"),
            ["GhostHuntingSong"] = ("Ghost Hunting Song", "The ghost plays a song while it hunts, and the lights move with it. Pick the song under Settings"),
            ["MapMaker"] = ("Map Maker", "Build your own maps and play them. Open it with Map Editor in the main menu"),
            ["ModManager"] = ("Mod Manager", "This menu. It is always on"),
            ["NavMeshFixer"] = ("Ghost Walking Fix", "Stops the ghost from getting stuck on event maps"),
            [Qol] = ("Phasmophobia QOL", "Small improvements, each with its own switch"),
            ["OfflineBypass"] = ("Offline Bypass", "Lets the mods run. It is always on. Without the Private Server mod it also keeps the game offline"),
            ["PhasmophobiaHelper"] = ("Phasmophobia Helper", "A timer and the ghost's speed on your screen"),
            ["PrestigeButtonHider"] = ("Prestige Button Hider", "Hides the Prestige button, so you can't press it by accident. Switch this off when you want to prestige"),
            ["PrivateServer"] = ("Private Server", "Lets you play modded with friends, away from the official servers. It is always on"),
            ["RealisticSound"] = ("Realistic Sound", "Walls make sounds softer and duller. Only for you; the ghost hears the same"),
            ["SmootherFrames"] = ("Smoother Frames", "Less to draw, so the game can run faster: tiny things cast no shadow. There is more to choose under Settings"),
            ["SmootherMultiplayer"] = ("Smoother Multiplayer", "Less work for your PC when you play with others. Your friends don't need it"),
            ["TwitchIntegration"] = ("Twitch Integration", "Your Twitch viewers can change the game from chat. Set it up with Twitch in the pause menu"),
        };

        public static List<ModInfo> Loaded()
        {
            List<ModInfo> mods = Files();
            if (mods.RemoveAll(m => m.Id == Qol) == 0) return mods;
            foreach (ModInfo old in mods.Where(m => QolParts.Contains(m.Id)).ToList())
            {
                mods.Remove(old);
                mods.Add(new ModInfo { Id = old.Id, Name = old.Name, CanToggle = old.CanToggle, InQol = true, Old = true, Description = old.Description });
            }
            foreach (string id in QolParts.Where(id => mods.All(m => m.Id != id)))
                mods.Add(new ModInfo { Id = id, Name = Known[id].Name, CanToggle = ModToggleManager.Registry.ContainsKey(id), InQol = true, Description = Known[id].Description });
            return mods.OrderBy(m => m.InQol).ToList();
        }

        /// <summary>The mods as they are in the Mods folder.</summary>
        private static List<ModInfo> Files() => MelonMod.RegisteredMelons
            .Select(mod =>
            {
                string name = string.IsNullOrWhiteSpace(mod.Info?.Name) ? mod.MelonTypeName : mod.Info.Name.Trim();
                string file = Path.GetFileName(mod.MelonAssembly.Location);
                string id = ModToggleManager.ResolveModId(name, file);
                bool known = Known.TryGetValue(id, out var info);
                // Only mods that registered themselves really listen to the switch.
                bool canToggle = ModToggleManager.Registry.ContainsKey(id) && !Required.Contains(id, StringComparer.OrdinalIgnoreCase);
                string description = known ? info.Description
                    : $"Version {mod.Info?.Version} by {mod.Info?.Author}." + (canToggle ? "" : $" It has no switch: to remove it, take {file} out of the Mods folder and restart");
                return new ModInfo { Id = id, Name = known ? info.Name : Readable(name), CanToggle = canToggle, Description = description };
            })
            .OrderByDescending(m => m.CanToggle)
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        /// <summary>Mods that are in the Mods folder but don't run, with the reason.</summary>
        public static List<(string Name, string Reason)> Failed()
        {
            var failed = new List<(string, string)>();
            foreach (MelonAssembly assembly in MelonAssembly.LoadedAssemblies)
            {
                string file = Path.GetFileName(assembly.Location);
                foreach (RottenMelon rotten in assembly.RottenMelons) failed.Add((file, rotten.errorMessage));
                foreach (MelonBase melon in assembly.LoadedMelons)
                    if (melon is MelonMod && !melon.Registered) failed.Add((file, "it stopped while starting"));
            }
            return failed;
        }

        /// <summary>The name shown for a mod; <paramref name="fallback"/> is what the mod calls itself.</summary>
        public static string DisplayName(string modId, string fallback) =>
            Known.TryGetValue(modId ?? "", out var info) ? info.Name : Readable(string.IsNullOrWhiteSpace(fallback) ? modId ?? "" : fallback);

        /// <summary>"GhostAIDebugMod" becomes "Ghost AI Debug".</summary>
        internal static string Readable(string name) =>
            Regex.Replace(Regex.Replace(name, "(?<=[a-z])Mod$", ""), "(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ");
    }
}
