using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object>;

namespace ModManager
{
    /// <summary>What the menu leaves out when it is set to Easy.</summary>
    internal static class EasyView
    {
        /// <summary>The rows to show: in Easy without those marked "expert", and never a mod's name with nothing under it.</summary>
        public static List<Row> Rows(List<Row> rows, bool expert)
        {
            var left = rows.Where(r => expert || !IsSet(r, "expert")).ToList();
            return left.Where((r, i) => !IsSet(r, "heading") || i + 1 < left.Count && !IsSet(left[i + 1], "heading") && !IsHint(left[i + 1])).ToList();
        }

        /// <summary>The numbers of the page's tabs to show, at most <paramref name="most"/>.</summary>
        public static List<int> Tabs(ModPage page, bool expert, int most) =>
            Enumerable.Range(0, page.Tabs.Length).Where(i => expert || !page.ExpertTabs.Contains(page.Tabs[i])).Take(most).ToList();

        private static bool IsSet(Row row, string key) => row.TryGetValue(key, out object value) && value is true;

        private static bool IsHint(Row row) => row.TryGetValue("type", out object type) && type is "hint";
    }
}
