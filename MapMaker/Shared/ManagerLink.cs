using System;
using System.Collections.Generic;
using System.Reflection;
using Row = System.Collections.Generic.Dictionary<string, object>;

namespace ModShared
{
    /// <summary>Finds the Mod Manager mod. Every mod also works without it, so nothing here may need it.</summary>
    internal static class ManagerLink
    {
        private const long SearchAgainMs = 2000;
        private static Assembly _manager;
        private static long _nextSearch;

        /// <summary>A class of Mod Manager, or null without that mod. Safe to call every frame.</summary>
        /// <param name="now">Search right away: for things a mod does once, such as adding its settings.</param>
        public static Type Find(string name, bool now = true)
        {
            if (_manager == null)
            {
                if (!now && Environment.TickCount64 < _nextSearch) return null;
                _nextSearch = Environment.TickCount64 + SearchAgainMs;
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                    if (string.Equals(assembly.GetName().Name, "ModManager", StringComparison.OrdinalIgnoreCase)) _manager = assembly;
            }
            return _manager?.GetType("ModManager." + name);
        }
    }

    /// <summary>Adds a mod's settings and pages to Mod Manager's menu. Without Mod Manager these do nothing.</summary>
    internal static class ModMenuLink
    {
        /// <summary>
        /// The mod's rows on the Settings tab, made with <see cref="MenuRow"/>. They are asked for again about twice a second
        /// while the tab is open, so they always show the current state.
        /// </summary>
        public static void RegisterSettings(string modId, Func<List<Row>> rows) => Call("ModSettings", "RegisterSettings", modId, rows);

        /// <summary>A page with its own button on the pause menu. Tabs in <paramref name="expertTabs"/> only show in Expert.</summary>
        public static void RegisterPage(string modId, string title, string[] tabs, string[] expertTabs, Func<int, List<Row>> rows) =>
            Call("ModPages", "RegisterPage", modId, title, tabs, expertTabs, rows);

        private static void Call(string type, string method, params object[] values)
        {
            Type manager = ManagerLink.Find(type);
            if (manager == null) return;
            try
            {
                (manager.GetMethod(method, BindingFlags.Public | BindingFlags.Static) ?? throw new MissingMethodException("Mod Manager is too old")).Invoke(null, values);
            }
            catch (Exception ex)
            {
                ModLog.Error($"The settings can't be shown in Mod Manager: {ex.GetBaseException().Message}");
            }
        }
    }

    /// <summary>
    /// The rows of a settings list or page. "note" is one short sentence for the player, shown while they point at the row;
    /// "expert" rows only show when the menu is set to Expert. When "set" throws, its message is shown to the player.
    /// </summary>
    internal static class MenuRow
    {
        /// <summary>Not a row: the line under the page.</summary>
        public static Row Hint(string text) => new() { ["type"] = "hint", ["value"] = text };

        /// <summary>One text over the whole width.</summary>
        public static Row Line(string text, bool expert = false) => new() { ["type"] = "line", ["name"] = text, ["expert"] = expert };

        public static Row Info(string name, string value, string note = null, bool expert = false) =>
            new() { ["type"] = "info", ["name"] = name, ["value"] = value ?? "", ["note"] = note, ["expert"] = expert };

        public static Row Toggle(string name, bool on, Action<bool> set, string note = null, bool expert = false) =>
            new() { ["type"] = "toggle", ["name"] = name, ["on"] = on, ["set"] = set, ["note"] = note, ["expert"] = expert };

        public static Row Choice(string name, string value, string[] options, Action<string> set, string note = null, bool expert = false) =>
            new() { ["type"] = "choice", ["name"] = name, ["value"] = value, ["options"] = options, ["set"] = set, ["note"] = note, ["expert"] = expert };

        public static Row Text(string name, string value, Action<string> set, bool secret = false, bool paste = false, string note = null, bool expert = false) =>
            new() { ["type"] = "text", ["name"] = name, ["value"] = value ?? "", ["set"] = set, ["secret"] = secret, ["paste"] = paste, ["note"] = note, ["expert"] = expert };

        public static Row Button(string name, string label, Action click, string label2 = null, Action click2 = null, string note = null, bool expert = false)
        {
            var row = new Row { ["type"] = "button", ["name"] = name, ["label"] = label, ["click"] = click, ["note"] = note, ["expert"] = expert };
            if (label2 != null) (row["label2"], row["click2"]) = (label2, click2);
            return row;
        }
    }
}
