using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MelonLoader.Utils;

namespace CustomGhosts
{
    /// <summary>How often an added ghost is the contract's ghost; a Mod Manager setting, kept in UserData/CustomGhosts.txt.</summary>
    public static class Settings
    {
        /// <summary>The choices. To force one ghost, use the game's own Ghost choice in a Custom difficulty (see DifficultyGhosts).</summary>
        public static readonly string[] Chances = { "Rare", "Like any ghost", "Often" };
        private static readonly float[] Multipliers = { 0.5f, 1f, 3f };
        private static readonly string File = Path.Combine(MelonEnvironment.UserDataDirectory, "CustomGhosts.txt");

        public static string Chance { get; private set; } = "Like any ghost";
        public static float ChanceMultiplier { get { int i = Array.IndexOf(Chances, Chance); return i >= 0 && i < Multipliers.Length ? Multipliers[i] : 1f; } }

        public static void Load()
        {
            try
            {
                string saved = System.IO.File.Exists(File) ? System.IO.File.ReadAllText(File).Trim() : null;
                if (Chances.Contains(saved)) Chance = saved;
            }
            catch (Exception ex) { Core.Fail($"Couldn't read {File}, so the added ghosts are as likely as any ghost: {ex.Message}"); }
        }

        private static void Save(string choice)
        {
            Chance = choice;
            try { System.IO.File.WriteAllText(File, choice); }
            catch (Exception ex) { Core.Fail($"Couldn't save '{choice}' in {File}; it only counts until you close the game: {ex.Message}"); }
        }

        public static void Register() => ModMenuLink.RegisterSettings(Core.ModId, () => new List<Dictionary<string, object>>
        {
            MenuRow.Choice("How often they appear", Chance, Chances, Save, Core.NotWorking.Count == 0
                ? "How often you get one of the new ghosts. The host decides, and everyone needs this mod"
                : "Some abilities of the new ghosts don't work in this version of the game. MelonLoader/Latest.log says which")
        });
    }
}
