using System.Collections.Generic;
using System.Linq;
using Row = System.Collections.Generic.Dictionary<string, object>;

namespace NavMeshFixer
{
    /// <summary>The mod's rows on Mod Manager's Settings tab, all for Expert: which maps to fix, and what is fixed on this one.</summary>
    internal static class StatusRows
    {
        public static void Register() => ModMenuLink.RegisterSettings(Core.ModId, Rows);

        private static List<Row> Rows()
        {
            Core core = Core.Instance;
            var rows = new List<Row>
            {
                MenuRow.Choice("Fix ghost walking on", FixerSettings.Current.Mode, FixerSettings.Modes, core.SetMode, FixerSettings.ModeNote, expert: true),
                MenuRow.Info("Map", core.EventScene == "" ? "None" : Core.Describe(core.EventScene), expert: true),
                MenuRow.Line(core.StateText, expert: true)
            };
            rows.AddRange(core.RecentLog.Select(line => MenuRow.Line(line, expert: true)));
            return rows;
        }
    }
}
