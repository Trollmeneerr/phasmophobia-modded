using System;
using System.Collections.Generic;

namespace ModManager
{
    /// <summary>A page of another mod in the journal, with its own button on the pause menu.</summary>
    public sealed class ModPage
    {
        public string ModId { get; init; }
        public string Title { get; init; }
        public Func<bool> Visible { get; init; }
        public string[] Tabs { get; init; }
        /// <summary>The tabs that only show when the menu is set to Expert.</summary>
        public string[] ExpertTabs { get; init; } = Array.Empty<string>();
        public Func<int, List<Dictionary<string, object>>> Rows { get; init; }
    }

    /// <summary>
    /// Other mods add pages here through reflection, with only standard .NET types, so they also work without this mod.
    /// <para>
    /// A page lists its rows again about twice a second, so it always shows the current state. Every row is a
    /// dictionary with a "type" and a "name", and depending on the type:
    /// </para>
    /// <list type="bullet">
    /// <item>"info": "value" (string). A name and a value, only text.</item>
    /// <item>"line": only the name, over the whole width, for longer text such as a queue or a log.</item>
    /// <item>"toggle": "on" (bool), "set" (Action&lt;bool&gt;).</item>
    /// <item>"choice": "value" (string), "options" (string[]), "set" (Action&lt;string&gt;).</item>
    /// <item>"pair": two choices on one line: a small one ("value2", "options2", "set2") and a wide one ("value", "options", "set").</item>
    /// <item>"button": "label" (string), "click" (Action), optional "label2" and "click2" for a second button.</item>
    /// <item>"text": "value" (string), "set" (Action&lt;string&gt;), optional "secret" (bool) to hide the value and
    /// "paste" (bool) for a Paste button. Clicking the value lets the player type a new one; Enter saves it.</item>
    /// <item>"hint": "value" (string). Not a row: the line under the page, until the player does something.</item>
    /// </list>
    /// A row with "expert" = true only shows when the menu is set to Expert.
    /// Every row may have a "note" (string), shown under the page while the player points at the row and when it's used.
    /// When an action throws an exception, its message is shown there too, so it should be in plain words.
    /// </summary>
    public static class ModPages
    {
        public static List<ModPage> Pages { get; } = new();

        /// <param name="expertTabs">The tabs that only show when the menu is set to Expert.</param>
        public static void RegisterPage(string modId, string title, string[] tabs, string[] expertTabs, Func<int, List<Dictionary<string, object>>> rows) =>
            Add(new ModPage { ModId = modId, Title = title, Visible = () => true, Tabs = tabs ?? new[] { title }, ExpertTabs = expertTabs ?? Array.Empty<string>(), Rows = rows });

        /// <summary>For mods from before version 2: all tabs always show.</summary>
        public static void Register(string modId, string title, Func<bool> visible, string[] tabs, Func<int, List<Dictionary<string, object>>> rows) =>
            Add(new ModPage { ModId = modId, Title = title, Visible = visible, Tabs = tabs ?? new[] { title }, Rows = rows });

        private static void Add(ModPage page)
        {
            Pages.RemoveAll(p => string.Equals(p.ModId, page.ModId, StringComparison.OrdinalIgnoreCase) && p.Title == page.Title);
            Pages.Add(page);
        }
    }
}
