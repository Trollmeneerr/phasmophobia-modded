using MelonLoader;
using HarmonyLib;
using Il2Cpp;
using UnityEngine;
using System.Collections.Generic;
using System.Linq;




namespace GhostBookOrderMod
{
    public class Core : PhasmophobiaQOL.QolPart
    {
        private const string ModId = "GhostBookOrderMod";
        public override string Id => ModId;
        private bool UseAlphabeticalOrder = false;

        public override void OnInitializeMelon()
        {
            instance = this;
            ReadSwitch();
            ModToggles.ModToggleHelper.Register(ModId, "Ghost Book Order Mod", true, SetModEnabled);
            ModLog.Msg($"Ghosts in the journal: {OrderName}. Press {ModKeybinds.KeybindHelper.GetKeyLabel(ModId, "ToggleOrder", UnityEngine.InputSystem.Key.F4)} to switch between A to Z and release order.");
        }

        private const string AlphabeticalName = "A to Z", ReleaseName = "Release order";
        private static Core instance;

        private string OrderName => UseAlphabeticalOrder ? AlphabeticalName : ReleaseName;

        /// <summary>The mod's switch: on is release order; off is A to Z, which is how the game itself lists the ghosts.</summary>
        private void ReadSwitch() => UseAlphabeticalOrder = !ModToggles.ModToggleHelper.IsEnabled(ModId, !UseAlphabeticalOrder);

        /// <summary>On is release order, off is A to Z. Mod Manager calls this several times for one change.</summary>
        public void SetModEnabled(bool enabled)
        {
            if (enabled != UseAlphabeticalOrder) return;
            UseAlphabeticalOrder = !enabled;
            ModLog.Msg($"Ghost order changed to: {OrderName}.");
            ScheduleReorder(0f);
        }

        private void ScheduleReorder(float delay)
        {
            reorderPending = true;
            nextReorderAttemptTime = Time.unscaledTime + delay;
            reorderDeadlineTime = Time.unscaledTime + ReorderMaxWaitSeconds;
        }

        /// <summary>A journal can appear long after the scene loaded (joining a lobby, for example), so each one is sorted when it wakes up.</summary>
        [HarmonyPatch(typeof(JournalController), nameof(JournalController.Awake))]
        private static class JournalAwakePatch
        {
            private static void Postfix() => instance?.ScheduleReorder(ReorderInitialDelaySeconds);
        }

        /// <summary>The game's ghosts in the order they were added in. (The game's own journal lists them by name.)</summary>
        private static readonly List<BookGhost> GameOrder = new List<BookGhost>
        {
            new BookGhost("Spirit"), new BookGhost("Wraith"), new BookGhost("Phantom"), new BookGhost("Poltergeist"),
            new BookGhost("Banshee"), new BookGhost("Jinn"), new BookGhost("Mare"), new BookGhost("Revenant"),
            new BookGhost("Shade"), new BookGhost("Demon"), new BookGhost("Yurei"), new BookGhost("Oni"),
            new BookGhost("Yokai"), new BookGhost("Hantu"), new BookGhost("Goryo"), new BookGhost("Myling"),
            new BookGhost("Onryo"), new BookGhost("The Twins", "TheTwins", "Twins"), new BookGhost("Raiju"), new BookGhost("Obake"),
            new BookGhost("The Mimic", "TheMimic", "Mimic"), new BookGhost("Moroi"), new BookGhost("Deogen"), new BookGhost("Thaye"),
            new BookGhost("Gallu"), new BookGhost("Dayan"), new BookGhost("Obambo", "Obamo"), new BookGhost("Aswang"),
            new BookGhost("Kormos"), new BookGhost("Deildegast"),
        };

        /// <summary>The game's ghosts, then the ones CustomGhosts adds (by number); or all of them by name.</summary>
        private List<BookGhost> CurrentOrder
        {
            get
            {
                var all = GameOrder.Concat(CustomGhostsBook.Ghosts()).ToList();
                return UseAlphabeticalOrder ? all.OrderBy(g => g.Name, System.StringComparer.OrdinalIgnoreCase).ToList() : all;
            }
        }


        private const float ReorderRetrySeconds = 1.0f;
        private const float ReorderInitialDelaySeconds = 1.0f;
        private const float ReorderMaxWaitSeconds = 30.0f;

        private bool reorderPending;
        private float nextReorderAttemptTime;
        private float reorderDeadlineTime;

        private bool toggleFailed;
        private string lastResult;

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            ReadSwitch();
            ScheduleReorder(ReorderInitialDelaySeconds);
        }


        public override void OnUpdate()
        {
            HandleToggleInput();

            if (!reorderPending)
                return;

            float now = Time.unscaledTime;
            if (now < nextReorderAttemptTime)
                return;

            
            if (TryApplyGhostBookOrder())
            {
                reorderPending = false;
                return;
            }

            if (now >= reorderDeadlineTime)
            {
                reorderPending = false;
                // No journal at all is normal in a loading screen; one that could not be sorted is not.
                if (journalsFound > 0)
                    ModLog.ErrorOnce("The journal could not be sorted completely, so (part of) it keeps the game's order. A game update may have changed the journal.");
                return;
            }

            nextReorderAttemptTime = now + ReorderRetrySeconds;
        }


        private void HandleToggleInput()
        {
            try
            {
                if (ModKeybinds.KeybindHelper.WasPressed("GhostBookOrderMod", "ToggleOrder", UnityEngine.InputSystem.Key.F4))
                {
                    ModToggles.ModToggleHelper.SetEnabled(ModId, UseAlphabeticalOrder); // to the other order
                }
            }
            catch (System.Exception ex)
            {
                if (!toggleFailed) ModLog.Error($"The key to switch the ghost order does not work: {ex.Message}");
                toggleFailed = true;
            }
        }



        private int journalsFound;

        private bool TryApplyGhostBookOrder()
        {
            var order = CurrentOrder;

            // The "Ghosts" tab (the grid and the ghosts' own pages) and the evidence page (the grid of ghosts to choose from).
            int tabs = GhostTab.Apply(order, out journalsFound);
            int evidencePages = 0;
            foreach (Transform allGhosts in GhostTab.EvidenceGrids())
            {
                int index = 0;
                foreach (BookGhost ghost in order)
                {
                    Transform child = FindGhostBookChild(allGhosts, ghost.Aliases);
                    if (child == null) continue;
                    child.SetSiblingIndex(index++);
                }
                if (index > 0) evidencePages++;
            }
            if (journalsFound == 0 || tabs < journalsFound || evidencePages < journalsFound) return false;

            string result = $"Journal sorted: {OrderName}, {order.Count} ghosts.";
            if (result != lastResult) ModLog.Msg(result);
            lastResult = result;
            return true;
        }


        private Transform FindGhostBookChild(Transform parent, string[] aliases)
        {
            if (parent == null || aliases == null || aliases.Length == 0)
                return null;

            List<Transform> children = new List<Transform>();
            for (int i = 0; i < parent.childCount; i++)
            {
                children.Add(parent.GetChild(i));
            }

            List<string> normalizedAliases = aliases
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(NormalizeGhostBookName)
                .Distinct()
                .ToList();

            foreach (Transform child in children)
            {
                if (child == null)
                    continue;

                string normalizedChildName = NormalizeGhostBookName(child.name);
                if (normalizedAliases.Contains(normalizedChildName))
                    return child;
            }

            foreach (Transform child in children)
            {
                if (child == null)
                    continue;

                string normalizedChildName = NormalizeGhostBookName(child.name);
                if (normalizedAliases.Any(alias => normalizedChildName.Contains(alias)))
                    return child;
            }

            return null;
        }

        private string NormalizeGhostBookName(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            char[] normalized = value
                .Where(char.IsLetterOrDigit)
                .Select(char.ToLowerInvariant)
                .ToArray();

            return new string(normalized);
        }
    }
}

