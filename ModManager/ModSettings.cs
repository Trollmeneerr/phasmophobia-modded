using System;
using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object>;

namespace ModManager
{
    /// <summary>The Settings tab. Other mods add their settings here through reflection, so they also work without this mod.</summary>
    public static class ModSettings
    {
        private sealed class Setting
        {
            public string ModId;
            /// <summary>Null when the mod gave all its rows at once.</summary>
            public string Name;
            public Func<List<Row>> Rows;
        }

        private static readonly List<Setting> All = new();

        /// <summary>All settings of a mod, in the row format of <see cref="ModPages"/>. Asked for again about twice a second while they are on screen.</summary>
        public static void RegisterSettings(string modId, Func<List<Row>> rows) => Add(modId, null, rows);

        /// <summary>For mods from before version 2: one setting, shown as "&lt; value &gt;".</summary>
        public static void RegisterChoice(string modId, string name, string note, Func<string[]> options, Func<string> get, Action<string> set) =>
            Add(modId, name, () => new List<Row> { new() { ["type"] = "choice", ["name"] = name, ["value"] = get(), ["options"] = options, ["set"] = set, ["note"] = note } });

        /// <summary>For mods from before version 2: one text field. Clicking it lets the player type a value; Enter saves it.</summary>
        public static void RegisterText(string modId, string name, string note, Func<string> get, Action<string> set) =>
            Add(modId, name, () => new List<Row> { new() { ["type"] = "text", ["name"] = name, ["value"] = get(), ["set"] = set, ["note"] = note } });

        /// <summary>A setting that is registered again replaces the old one.</summary>
        private static void Add(string modId, string name, Func<List<Row>> rows)
        {
            var setting = new Setting { ModId = modId ?? "", Name = name, Rows = rows };
            int old = All.FindIndex(s => string.Equals(s.ModId, setting.ModId, StringComparison.OrdinalIgnoreCase) && s.Name == name);
            if (old >= 0) All[old] = setting;
            else All.Add(setting);
        }

        /// <summary>The current rows of each mod. Settings that fail are shown as a problem and don't hide those of other mods.</summary>
        internal static List<(string ModId, List<Row> Rows)> Current() => All
            .GroupBy(s => s.ModId, StringComparer.OrdinalIgnoreCase)
            .Select(mod => (mod.Key, mod.SelectMany(RowsOf).ToList()))
            .ToList();

        private static List<Row> RowsOf(Setting setting)
        {
            try
            {
                return setting.Rows() ?? new List<Row>();
            }
            catch (Exception ex)
            {
                ModLog.ErrorOnce($"The settings of {setting.ModId} can't be shown ({setting.Name ?? "all"}): {ex}");
                return new List<Row> { new() { ["type"] = "info", ["name"] = setting.Name ?? "Settings", ["value"] = "Not working", ["note"] = ex.Message } };
            }
        }
    }
}
