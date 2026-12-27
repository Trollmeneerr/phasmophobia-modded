using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2Cpp;
using MelonLoader;

[assembly: MelonInfo(typeof(ModManager.Core), "Mod Manager", PackVersion.Number, "TheFridge")]
[assembly: MelonGame("Kinetic Games", "Phasmophobia")]

namespace ModManager
{
    /// <summary>Adds a "Mod Manager" button to the journal's pause menu, with a switch, settings and keys for every mod.</summary>
    public class Core : MelonMod
    {
        private static readonly List<ModMenu> Menus = new();

        public override void OnInitializeMelon()
        {
            ModLog.Start(LoggerInstance);
            ModTheme.Start(MelonLoader.Utils.MelonEnvironment.UserDataDirectory);
            try
            {
                HarmonyInstance.Patch(AccessTools.Method(typeof(LocalJournalController), nameof(LocalJournalController.OpenCloseJournal)),
                    prefix: new HarmonyMethod(typeof(Core), nameof(KeepOpenWhileTyping)));
            }
            catch (Exception ex)
            {
                ModLog.Error($"The journal will close when you type its key (J) in a text field: {ex.Message}");
            }
        }

        /// <summary>The journal and pause keys don't close the book while the player types or picks a key with them.</summary>
        private static bool KeepOpenWhileTyping()
        {
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            return !(KeybindManager.IsTyping && keyboard != null && keyboard.anyKey.wasPressedThisFrame);
        }

        public override void OnLateInitializeMelon()
        {
            // By now all mods have registered their switches and keys.
            ModToggleManager.Load();
            KeybindManager.Load();
            ModLog.Msg("Open the pause menu and choose Mod Manager.");
        }

        public override void OnUpdate()
        {
            for (int i = Menus.Count - 1; i >= 0; i--)
            {
                if (!Menus[i].Exists)
                {
                    Menus.RemoveAt(i);
                    continue;
                }
                try
                {
                    Menus[i].Update();
                }
                catch (Exception ex)
                {
                    ModLog.ErrorOnce($"The mod pages in the pause menu have a problem: {ex}");
                }
            }
        }

        [HarmonyPatch(typeof(JournalController), nameof(JournalController.Start))]
        private static class JournalStart
        {
            private static void Postfix(JournalController __instance)
            {
                try
                {
                    // Every player in the lobby has a journal; only your own needs the button. In the main menu it has no owner yet.
                    var view = __instance.field_Public_PhotonView_0;
                    if (view != null && view.ViewID != 0 && !view.IsMine) return;
                    Menus.Add(new ModMenu(__instance));
                }
                catch (Exception ex)
                {
                    ModLog.Error($"Could not add the Mod Manager button: {ex}");
                }
            }
        }
    }
}
