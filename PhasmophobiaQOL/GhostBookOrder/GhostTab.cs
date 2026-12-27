using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppTMPro;
using MelonLoader;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace GhostBookOrderMod
{
    /// <summary>A ghost the journal lists: its name in the game, other spellings of it, and for added ghosts their page.</summary>
    public class BookGhost
    {
        public string Name;
        public string[] Aliases;
        public bool Custom;
        public int Id;
        public string Description;   // lore, strength and weakness, as the game writes them
        public string[] Evidence;    // as the game's pages name them

        public BookGhost(string name, params string[] aliases) { Name = name; Aliases = new[] { name }.Concat(aliases).ToArray(); }
    }

    /// <summary>
    /// The journal's "Ghosts" tab: a grid of buttons on the left page, and one page per ghost that the journal shows on the
    /// right. The journal keeps every page in one list (JournalController.pages) and turns pages by position in it, starting
    /// from the grid page (ghostPageIndex); the ghost pages come after it. So sorting that part of the list, and the grid
    /// with it, makes the arrows go through the ghosts in the same order as the grid. The added ghosts get a copy of a
    /// game page and a copy of a grid button.
    /// </summary>
    public static class GhostTab
    {
        private const string GridName = "Ghost Types List";
        private const string TemplateGhost = "Spirit";
        private static readonly Dictionary<int, (Vector2 pos, Vector2 size)> Original = new Dictionary<int, (Vector2 pos, Vector2 size)>();
        private static readonly HashSet<int> Added = new HashSet<int>();
        private static readonly HashSet<int> Linked = new HashSet<int>();

        private static readonly HashSet<string> Warned = new HashSet<string>();

        /// <summary>Sorting is tried again every second, so each problem is only written once.</summary>

        /// <summary>Sorts the tab in every journal; returns how many worked, out of the journals that have pages.</summary>
        public static int Apply(IList<BookGhost> order, out int found)
        {
            int applied = 0;
            found = 0;
            foreach (JournalController journal in Journals())
            {
                found++;
                try { if (Apply(journal, order)) applied++; }
                catch (Exception ex) { ModLog.ErrorOnce($"Could not sort the journal's Ghosts tab: {ex}"); }
            }
            return applied;
        }

        private static IEnumerable<JournalController> Journals() =>
            Object.FindObjectsOfType<JournalController>(true).Where(j => j != null && j.pages != null && j.pages.Length > 0);

        private static List<GameObject> PagesOf(JournalController journal)
        {
            var list = new List<GameObject>();
            var pages = journal.pages;
            for (int i = 0; i < pages.Length; i++) if (pages[i] != null) list.Add(pages[i]);
            return list;
        }

        /// <summary>The grid of ghosts on each journal's evidence page, where the player picks one.</summary>
        public static List<Transform> EvidenceGrids()
        {
            var grids = new List<Transform>();
            foreach (JournalController journal in Journals())
                foreach (GameObject page in PagesOf(journal))
                {
                    Transform grid = Children(page.transform).FirstOrDefault(c => Same(c.name, "All Ghosts"));
                    if (grid != null) grids.Add(grid);
                }
            return grids;
        }

        private static bool Apply(JournalController journal, IList<BookGhost> order)
        {
            var pages = journal.pages;
            if (pages == null || pages.Length == 0) return false;
            int select = journal.ghostPageIndex;
            if (select < 0 || select >= pages.Length || pages[select] == null) return false;
            Transform grid = FindChild(pages[select].transform, GridName);
            if (grid == null) return false;

            var ghostPages = new List<GameObject>();
            for (int i = select + 1; i < pages.Length; i++) if (pages[i] != null) ghostPages.Add(pages[i]);
            if (ghostPages.Count == 0) return false;

            foreach (BookGhost ghost in order.Where(g => g.Custom))
                if (!ghostPages.Any(p => Is(p.name, ghost))) AddGhost(journal, ghost, ghostPages, grid);

            // The page the journal is on now, to keep it there.
            int current = journal.field_Public_Int32_0;
            GameObject shown = current > select && current < pages.Length ? pages[current] : null;

            var sorted = new List<GameObject>();
            foreach (BookGhost ghost in order)
            {
                GameObject page = ghostPages.FirstOrDefault(p => !sorted.Contains(p) && Is(p.name, ghost));
                if (page != null) sorted.Add(page);
            }
            var unknown = ghostPages.Where(p => !sorted.Contains(p)).ToList();
            if (unknown.Count > 0) ModLog.ErrorOnce($"Ghosts this mod does not know yet, listed last: {string.Join(", ", unknown.Select(p => p.name))}.");
            sorted.AddRange(unknown);

            var array = new Il2CppReferenceArray<GameObject>(select + 1 + sorted.Count);
            for (int i = 0; i <= select; i++) array[i] = pages[i];
            for (int i = 0; i < sorted.Count; i++) array[select + 1 + i] = sorted[i];
            journal.pages = array;
            if (shown != null) journal.field_Public_Int32_0 = Array.IndexOf(array.ToArray(), shown);

            // The grid: same order, and each button opens its own page wherever it now is in the list.
            var buttons = new List<RectTransform>();
            foreach (GameObject page in sorted)
            {
                Transform button = Children(grid).FirstOrDefault(b => Same(b.name, page.name));
                if (button == null) continue;
                button.SetSiblingIndex(buttons.Count);
                Link(journal, button, page);
                buttons.Add(button.GetComponent<RectTransform>());
            }
            Place(grid, buttons);
            NumberContents(journal, order, sorted);
            return true;
        }

        /// <summary>
        /// The contents pages at the front have a fixed page number behind every ghost. The first ghost comes right after
        /// the "Ghost types" page, so the others follow from that.
        /// </summary>
        private static void NumberContents(JournalController journal, IList<BookGhost> order, List<GameObject> sorted)
        {
            var rows = new List<Transform>();
            foreach (GameObject page in PagesOf(journal))
                if (page.name.StartsWith("Contents"))
                    foreach (Transform part in Children(page.transform)) rows.AddRange(Children(part));
            Transform grid = rows.FirstOrDefault(r => Same(r.name, "Ghost types"));
            if (grid == null || !int.TryParse(PageNumber(grid)?.text, out int gridPage)) return;
            foreach (Transform row in rows)
            {
                BookGhost ghost = order.FirstOrDefault(g => Is(row.name, g));
                int index = ghost == null ? -1 : sorted.FindIndex(p => Is(p.name, ghost));
                TextMeshProUGUI number = index < 0 ? null : PageNumber(row);
                if (number != null) number.text = (gridPage + 1 + index).ToString();
            }
        }

        private static TextMeshProUGUI PageNumber(Transform row)
        {
            Transform t = Children(row).FirstOrDefault(c => c.name.StartsWith("PageNumber"));
            return t != null ? t.GetComponent<TextMeshProUGUI>() : null;
        }

        /// <summary>A copy of the game's Spirit page and button, with the added ghost's name, text and evidence.</summary>
        private static void AddGhost(JournalController journal, BookGhost ghost, List<GameObject> ghostPages, Transform grid)
        {
            GameObject template = ghostPages.FirstOrDefault(p => Same(p.name, TemplateGhost)) ?? ghostPages[0];
            GameObject page = Object.Instantiate(template, template.transform.parent, false);
            page.name = ghost.Name;
            page.SetActive(false);
            page.transform.SetSiblingIndex(ghostPages.Max(p => p.transform.GetSiblingIndex()) + 1);
            StopTranslating(page);
            SetText(page.transform, "Title", ghost.Name);
            SetText(page.transform, "Description", ghost.Description);
            for (int i = 0; i < 3; i++) SetText(page.transform, "Evidence " + (i + 1), i < ghost.Evidence.Length ? ghost.Evidence[i] : "");
            ghostPages.Add(page);

            Transform buttonTemplate = Children(grid).FirstOrDefault(b => Same(b.name, template.name)) ?? Children(grid).FirstOrDefault();
            if (buttonTemplate == null) return;
            GameObject button = Object.Instantiate(buttonTemplate.gameObject, grid, false);
            button.name = ghost.Name;
            Added.Add(button.GetComponent<RectTransform>().GetInstanceID());
            StopTranslating(button);
            foreach (TextMeshProUGUI text in button.GetComponentsInChildren<TextMeshProUGUI>(true)) text.text = ghost.Name;
        }

        /// <summary>The game's buttons open their page through the journal; this does the same for the page found by name.</summary>
        private static void Link(JournalController journal, Transform button, GameObject page)
        {
            Button b = button.GetComponent<Button>();
            if (b == null || !Linked.Add(b.GetInstanceID())) return; // it opens the page itself, so it stays right when the order changes
            var click = new Button.ButtonClickedEvent();
            click.AddListener(DelegateSupport.ConvertDelegate<UnityAction>(new Action(() =>
            {
                try { journal.GoToPage(page); }
                catch (Exception ex) { ModLog.Error($"Could not open the journal page of {button.name}: {ex.Message}"); }
            })));
            b.onClick = click;
        }

        /// <summary>
        /// The game places its buttons itself (its grid component does not move them), in three columns and ten rows.
        /// They go back to those columns, in the new order, with the rows closer together when there are more than ten.
        /// </summary>
        private static void Place(Transform grid, List<RectTransform> buttons)
        {
            foreach (RectTransform r in buttons)
                if (r != null && !Original.ContainsKey(r.GetInstanceID())) Original[r.GetInstanceID()] = (r.anchoredPosition, r.sizeDelta);
            var game = buttons.Where(r => r != null && !Added.Contains(r.GetInstanceID())).Select(r => Original[r.GetInstanceID()]).ToList();
            if (game.Count == 0) return;
            float[] xs = game.Select(o => (float)Math.Round(o.pos.x, 1)).Distinct().OrderBy(x => x).ToArray();
            int columns = Math.Max(1, xs.Length);
            float[] ys = game.Select(o => (float)Math.Round(o.pos.y, 1)).Distinct().OrderByDescending(y => y).ToArray();
            float top = ys[0];
            float step = ys.Length > 1 ? (ys[0] - ys[ys.Length - 1]) / (ys.Length - 1) : game[0].size.y;
            int usualRows = ys.Length, rows = (buttons.Count + columns - 1) / columns;
            float newStep = rows > usualRows ? step * usualRows / rows : step;
            float height = game[0].size.y * newStep / step;
            for (int i = 0; i < buttons.Count; i++)
            {
                RectTransform r = buttons[i];
                if (r == null) continue;
                r.anchoredPosition = new Vector2(xs[i % columns], top + (step - newStep) / 2f - (i / columns) * newStep);
                r.sizeDelta = new Vector2(game[0].size.x, height);
            }
        }

        private static void StopTranslating(GameObject root)
        {
            foreach (Component c in root.GetComponentsInChildren<Component>(true))
            {
                if (c == null || !c.GetIl2CppType().Name.Contains("TextLocaliser")) continue;
                if (c.TryCast<Behaviour>() is Behaviour behaviour) behaviour.enabled = false;
                Object.Destroy(c);
            }
        }

        private static void SetText(Transform page, string child, string text)
        {
            Transform t = Children(page).FirstOrDefault(c => c.name.Trim() == child);
            TextMeshProUGUI tmp = t != null ? t.GetComponent<TextMeshProUGUI>() : null;
            if (tmp != null) tmp.text = text;
        }

        private static Transform FindChild(Transform parent, string name) => Children(parent).FirstOrDefault(c => c.name == name);

        private static IEnumerable<Transform> Children(Transform parent)
        {
            var list = new List<Transform>();
            for (int i = 0; i < parent.childCount; i++) list.Add(parent.GetChild(i));
            return list;
        }

        public static string Normalize(string value) =>
            string.IsNullOrEmpty(value) ? "" : new string(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

        private static bool Same(string a, string b) => Normalize(a) == Normalize(b);
        private static bool Is(string name, BookGhost ghost) => ghost.Aliases.Any(a => Same(a, name));
    }
}
