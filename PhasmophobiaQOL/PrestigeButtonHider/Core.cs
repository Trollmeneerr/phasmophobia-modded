using MelonLoader;
using UnityEngine;
using UnityEngine.UI;
using System;
using System.Collections.Generic;
using ModToggles;


namespace PrestigeButtonHider
{
    public sealed class Core : PhasmophobiaQOL.QolPart
    {
        private const string ModId = "PrestigeButtonHider";
        public override string Id => ModId;
        private const string MenuScene = "Main_Menu";
        private const string ButtonName = "Prestige Button";

        public static bool IsEnabled { get; private set; } = true;

        // The groups this mod put on the buttons of the menu that is open now.
        private readonly List<CanvasGroup> _hidden = new();

        public override void OnInitializeMelon()
        {
            IsEnabled = ModToggleHelper.IsEnabled(ModId, true);
            ModToggleHelper.Register(ModId, "Prestige Button Hider", true, SetModEnabled);
            ModLog.Msg(IsEnabled
                ? "On: the Prestige buttons in the main menu will be hidden."
                : "Off: the Prestige buttons stay visible. Turn the mod on in the mod menu to hide them.");
        }

        // ModManager calls this more than once for a single click, so only react to a real change.
        public void SetModEnabled(bool enabled)
        {
            if (IsEnabled == enabled) return;
            IsEnabled = enabled;

            if (enabled) HideButtons(false);
            else ShowButtons();
        }

        public override void OnSceneWasInitialized(int buildIndex, string sceneName)
        {
            // The old menu's buttons are gone after a scene change.
            _hidden.RemoveAll(group => group == null);

            if (IsEnabled) HideButtons(sceneName == MenuScene);
        }

        // The menu has three of these buttons: on the ID card, on the ID card after a contract, and on the prestige screen.
        // The game turns the ID card ones on and off by itself (only when you can prestige), so their active state is left
        // alone. A CanvasGroup keeps them invisible and unclickable whenever the game turns them on.
        private void HideButtons(bool warnIfMissing)
        {
            try
            {
                int count = 0;
                foreach (var button in Resources.FindObjectsOfTypeAll<Button>())
                {
                    if (button == null || button.name != ButtonName) continue;

                    var go = button.gameObject;
                    if (!go.scene.IsValid()) continue;

                    var group = go.GetComponent<CanvasGroup>();
                    if (group == null) group = go.AddComponent<CanvasGroup>();
                    SetVisible(group, false);
                    if (!_hidden.Contains(group)) _hidden.Add(group);
                    count++;
                }

                if (count > 0)
                    ModLog.Msg($"Hid {count} Prestige button(s). Turn this mod off in the mod menu when you want to prestige.");
                else if (warnIfMissing)
                    ModLog.Error($"No '{ButtonName}' found in the main menu, so nothing is hidden and you can still prestige by accident. A game update probably renamed it.");
            }
            catch (Exception ex)
            {
                ModLog.Error($"Could not hide the Prestige buttons, so you can still prestige by accident: {ex}");
            }
        }

        private void ShowButtons()
        {
            try
            {
                foreach (var group in _hidden)
                    if (group != null) SetVisible(group, true);
                _hidden.Clear();
                ModLog.Msg("The Prestige buttons are visible again. The ID card one only shows when you can prestige.");
            }
            catch (Exception ex)
            {
                ModLog.Error($"Could not bring the Prestige buttons back. Restart the game with this mod off to get them back: {ex}");
            }
        }

        private static void SetVisible(CanvasGroup group, bool visible)
        {
            group.alpha = visible ? 1f : 0f;
            group.interactable = visible;
            group.blocksRaycasts = visible;
        }
    }
}
