using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;

namespace GhostBookOrderMod
{
    /// <summary>
    /// The ghosts the CustomGhosts mod adds, read from its list (CustomGhosts.GhostTypes.All) when it is installed:
    /// their name, journal page and evidence. A ghost added there gets its place and page in the book without a change here.
    /// </summary>
    public static class CustomGhostsBook
    {
        private static readonly Dictionary<string, string> EvidenceNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["EMF"] = "EMF Level 5", ["SpiritBox"] = "Spirit Box", ["ultraViolet"] = "Ultraviolet", ["GhostOrb"] = "Ghost Orb",
            ["GhostWritingBook"] = "Ghost Writing", ["Temperature"] = "Freezing Temperatures", ["DotsProjector"] = "D.O.T.S Projector",
        };

        private static List<BookGhost> _ghosts;

        public static List<BookGhost> Ghosts()
        {
            if (_ghosts != null) return _ghosts;
            var list = new List<BookGhost>();
            try
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "CustomGhosts");
                var all = assembly?.GetType("CustomGhosts.GhostTypes")?.GetField("All")?.GetValue(null) as IEnumerable;
                if (all == null)
                {
                    if (assembly != null) ModLog.Error("This version of CustomGhosts has no ghost list this mod can read, so its ghosts get no journal page.");
                    return _ghosts = list;
                }
                foreach (object ghost in all)
                {
                    Type t = ghost.GetType();
                    object Get(string name) => t.GetField(name)?.GetValue(ghost);
                    string name = Get("Name") as string;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var evidence = (Get("Evidence") as IEnumerable)?.Cast<object>()
                        .Select(e => EvidenceNames.TryGetValue(e.ToString(), out var n) ? n : e.ToString()).ToArray() ?? new string[0];
                    list.Add(new BookGhost(name)
                    {
                        Custom = true,
                        Description = Get("Journal") as string ?? "",
                        Evidence = evidence,
                        Id = Get("Id") is int id ? id : 0,
                    });
                }
                list = list.OrderBy(g => g.Id).ToList();
                ModLog.Msg($"Added ghosts from CustomGhosts: {string.Join(", ", list.Select(g => g.Name))}.");
            }
            catch (Exception ex) { ModLog.Error($"Could not read CustomGhosts' ghosts: {ex.Message}"); }
            return _ghosts = list;
        }
    }
}
