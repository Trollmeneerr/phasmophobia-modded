using System;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppPhoton.Pun;
using MelonLoader;
using ModToggles;

[assembly: MelonInfo(typeof(SmootherMultiplayer.Core), "Smoother Multiplayer", PackVersion.Number, "TheFridge")]
[assembly: MelonGame("Kinetic Games", "Phasmophobia")]
[assembly: HarmonyDontPatchAll]

namespace SmootherMultiplayer
{
    /// <summary>Less work, and less waiting if the player wants it, when playing with others. Each part works without the others.</summary>
    public sealed class Core : MelonMod
    {
        private const string ModId = "SmootherMultiplayer", ModName = "Smoother Multiplayer";

        private MelonPreferences_Entry<bool> _actions, _resting;
        private bool _on, _failed;

        public override void OnInitializeMelon()
        {
            ModLog.Start(LoggerInstance);
            var category = MelonPreferences.CreateCategory(ModId, ModName);
            _actions = category.CreateEntry("SendActionsSooner", false, "Send what you do sooner");
            _resting = category.CreateEntry("SkipRestingThings", true, "Skip work for things that lie still");

            try { Resting.Start(); }
            catch (Exception ex) { ModLog.Error($"Things that lie still can't be skipped in this version of the game, so they take as much work as before: {ex}"); }
            try { HarmonyInstance.CreateClassProcessor(typeof(Packing)).Patch(); }
            catch (Exception ex) { ModLog.Warning($"The work for multiplayer can't be measured in this version of the game. That is only for the log: {ex}"); }

            ModMenuLink.RegisterSettings(ModId, Rows);
            ModToggleHelper.Register(ModId, ModName, true, SetModEnabled);
            _on = ModToggleHelper.IsEnabled(ModId, true);
            Use();
        }

        private List<Dictionary<string, object>> Rows()
        {
            var rows = new List<Dictionary<string, object>>
            {
                MenuRow.Toggle("Send what you do sooner", _actions.Value, on => Save(_actions, on), "Doors, switches and equipment react a little sooner for the others. A little more work for your PC"),
                Resting.Works
                    ? MenuRow.Toggle("Skip things that lie still", _resting.Value, on => Save(_resting, on), "Less work for your PC. Switch it off if things seem to be in the wrong place", expert: true)
                    : MenuRow.Info("Skip things that lie still", "Off", "Doesn't work in this version of the game", expert: true)
            };
            if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
                rows.Add(MenuRow.Info("Ping", $"{PhotonNetwork.GetPing()} ms", "How long a message to the server and back takes"));
            return rows;
        }

        private void Save(MelonPreferences_Entry<bool> entry, bool value)
        {
            entry.Value = value;
            Use();
            MelonPreferences.Save();
        }

        private void Use()
        {
            Resting.On = _on && _resting.Value;
            Pace.FastActions = _actions.Value;
            Pace.Again();
            Meter.Clear(); // so the log doesn't mix on and off
        }

        public void SetModEnabled(bool enabled)
        {
            _on = enabled;
            Use();
            ModLog.Msg(enabled ? "Smoother Multiplayer is on" : "Smoother Multiplayer is off");
        }

        public override void OnSceneWasInitialized(int buildIndex, string sceneName)
        {
            if (!_failed) Meter.Clear();
        }

        public override void OnUpdate()
        {
            if (_failed) return;
            try
            {
                Pace.Update(_on);
                Meter.Update(_on);
            }
            catch (Exception ex)
            {
                _failed = true;
                Resting.On = false;
                ModLog.Error($"Smoother Multiplayer stopped until the game is started again: {ex}");
                try { Pace.PutBack(); } catch (Exception again) { ModLog.Error($"The game's own pace couldn't be put back: {again}"); }
            }
        }
    }
}
