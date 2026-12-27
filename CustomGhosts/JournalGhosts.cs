using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppTMPro;
using MelonLoader;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace CustomGhosts
{
    /// <summary>
    /// The journal's evidence page has one button per ghost type, made in the scene, and the journal keeps them in an array
    /// (allGhostTypeButtons) that it builds everything else from when it wakes up: which button belongs to which ghost,
    /// the highlighting of a ghost's evidence when you point at it, crossing out by evidence, and the sync of everyone's
    /// choices. So each added ghost gets a copy of one of the game's buttons, with its type set, added to that array just
    /// before the journal wakes up; from then on the game treats it like its own.
    /// </summary>
    public static class JournalGhosts
    {
        private const int Columns = 3;

        // The texts of the buttons made here. Searching every scene for them took 17-40 ms every three seconds.
        private static readonly List<(TextMeshProUGUI text, string name)> _names = new();

        public static void Prepare(JournalController journal)
        {
            GhostCatalog.Inject(); // the journal can wake up before the scene counts as loaded
            var buttons = journal.allGhostTypeButtons;
            if (buttons == null || buttons.Length == 0) return;
            var list = new List<GhostButton>();
            foreach (GhostButton b in buttons) if (b != null) list.Add(b);
            if (GhostTypes.All.All(g => list.Any(b => (int)Type(b) == g.Id))) return;

            GhostButton template = list.FirstOrDefault(b => !GhostTypes.IsCustom(Type(b)) && b.gameObject.activeSelf);
            if (template == null) return;
            Transform parent = template.transform.parent;

            foreach (CustomGhost ghost in GhostTypes.All)
            {
                if (list.Any(b => (int)Type(b) == ghost.Id)) continue;
                GameObject copy = Object.Instantiate(template.gameObject, parent, false);
                copy.name = ghost.Name;
                GhostButton button = copy.GetComponent<GhostButton>();
                button.field_Public_EnumNPublicSealedvaSpWrPhPoBaJiMaReShUnique_0 = ghost.Type;
                SetName(button, ghost.Name);
                foreach (var text in copy.GetComponentsInChildren<TextMeshProUGUI>(true)) _names.Add((text, ghost.Name));
                list.Add(button);
            }

            var array = new Il2CppReferenceArray<GhostButton>(list.Count);
            for (int i = 0; i < list.Count; i++) array[i] = list[i];
            journal.allGhostTypeButtons = array;
            Layout(parent, list, template);
            Core.Log($"Journal: {list.Count} ghost buttons.");
        }

        /// <summary>The game's own texts are set from their key; the copies keep theirs fixed.</summary>
        private static void SetName(GhostButton button, string name)
        {
            foreach (var text in button.GetComponentsInChildren<TextMeshProUGUI>(true))
                text.text = name;
            foreach (var component in button.GetComponentsInChildren<Component>(true))
            {
                string type = component.GetIl2CppType().Name;
                if (type.Contains("Locali") && component.TryCast<Behaviour>() is Behaviour behaviour) behaviour.enabled = false;
            }
        }

        /// <summary>Keeps the copies' names; something may have set their text from the template's key.</summary>
        public static void KeepNames()
        {
            for (int i = _names.Count - 1; i >= 0; i--)
            {
                var (text, name) = _names[i];
                if (text == null) _names.RemoveAt(i); // its map is gone
                else if (text.text != name) text.text = name;
            }
        }

        private static Il2Cpp.ValueTypePublicSealedObLiOb1InLi1BoStObUnique.EnumNPublicSealedvaSpWrPhPoBaJiMaReShUnique Type(GhostButton b) =>
            b.field_Public_EnumNPublicSealedvaSpWrPhPoBaJiMaReShUnique_0;

        /// <summary>The same area as the game's 30 buttons, with as many rows as needed; the new ghosts come last.</summary>
        private static void Layout(Transform parent, List<GhostButton> buttons, GhostButton template)
        {
            int rows = (buttons.Count + Columns - 1) / Columns;
            GridLayoutGroup grid = parent.GetComponent<GridLayoutGroup>();
            if (grid != null)
            {
                int oldRows = (buttons.Count(b => !GhostTypes.IsCustom(Type(b))) + Columns - 1) / Columns;
                float height = grid.cellSize.y + grid.spacing.y;
                float newHeight = height * oldRows / rows;
                grid.cellSize = new Vector2(grid.cellSize.x, newHeight - grid.spacing.y);
                Core.Log($"Journal: grid of {rows} rows of {newHeight:F1} (was {oldRows} of {height:F1}).");
                return;
            }

            var rects = buttons.Where(b => !GhostTypes.IsCustom(Type(b))).Select(b => b.GetComponent<RectTransform>()).ToList();
            float[] xs = rects.Select(r => (float)Math.Round(r.anchoredPosition.x, 1)).Distinct().OrderBy(x => x).Take(Columns).ToArray();
            float top = rects.Max(r => r.anchoredPosition.y), bottom = rects.Min(r => r.anchoredPosition.y);
            float oldRow = template.GetComponent<RectTransform>().sizeDelta.y;
            int usualRows = (int)Math.Round((top - bottom) / oldRow) + 1;
            float row = oldRow * usualRows / rows;

            // Keep each of the game's buttons in its place in the grid, only closer together; the new ones fill the end.
            var ordered = buttons.Where(b => !GhostTypes.IsCustom(Type(b)))
                .OrderByDescending(b => Math.Round(b.GetComponent<RectTransform>().anchoredPosition.y))
                .ThenBy(b => b.GetComponent<RectTransform>().anchoredPosition.x)
                .Concat(buttons.Where(b => GhostTypes.IsCustom(Type(b))).OrderBy(b => (int)Type(b))).ToList();
            for (int i = 0; i < ordered.Count; i++)
            {
                RectTransform r = ordered[i].GetComponent<RectTransform>();
                r.anchoredPosition = new Vector2(xs[Math.Min(i % Columns, xs.Length - 1)], top + (oldRow - row) / 2f - (i / Columns) * row);
                r.sizeDelta = new Vector2(r.sizeDelta.x, row);
            }
            Core.Log($"Journal: {rows} rows of {row:F1} (was {usualRows} of {oldRow:F1}).");
        }
    }

    [HarmonyPatch(typeof(JournalController), nameof(JournalController.Awake))]
    internal static class JournalAwakePatch
    {
        private static void Prefix(JournalController __instance)
        {
            try { JournalGhosts.Prepare(__instance); }
            catch (Exception ex) { Core.Fail($"Journal: {ex}"); }
        }
    }
}
