using System;
using System.Collections.Generic;
using System.Diagnostics;
using Il2Cpp;
using MelonLoader;
using ModKeybinds;
using ModToggles;
using Key = UnityEngine.InputSystem.Key;


namespace RealisticSound
{
    /// <summary>
    /// Walls make sounds softer and duller, and a sound around the corner comes in by the doorway. Only what this player
    /// hears changes: nothing is sent to others, and the ghost hears the same as before.
    /// </summary>
    public class Core : PhasmophobiaQOL.QolPart
    {
        public const string ModId = "RealisticSound", ModName = "Realistic Sound";
        public override string Id => ModId;
        private const string Light = "Light", Normal = "Normal", Strong = "Strong";
        private const Key SwitchKey = Key.Numpad8;
        private const double ReportSeconds = 30;

        private static readonly string[] Strengths = { Light, Normal, Strong };

        private MelonPreferences_Entry<string> _strength;
        private MelonPreferences_Entry<bool> _sides;
        private bool _enabled, _failed;
        private long _spent, _worst, _reportAt;
        private int _frames;

        public override void OnInitializeMelon()
        {
            var category = MelonPreferences.CreateCategory(ModId, ModName);
            _strength = category.CreateEntry("Strength", Normal, "How much walls muffle (" + string.Join(" / ", Strengths) + ")");
            if (Array.IndexOf(Strengths, _strength.Value) < 0)
            {
                ModLog.Warning($"The Strength setting '{_strength.Value}' isn't one of: {string.Join(", ", Strengths)}. Using '{Normal}'.");
                _strength.Value = Normal;
            }
            UseStrength();
            _sides = category.CreateEntry("FromTheDoorway", true, "Sounds behind a wall come from the side of the doorway");
            Sounds.Sides = _sides.Value;
            ModMenuLink.RegisterSettings(ModId, () => new List<Dictionary<string, object>>
            {
                MenuRow.Choice("How much walls muffle", _strength.Value, Strengths, choice =>
                {
                    _strength.Value = choice;
                    UseStrength();
                    MelonPreferences.Save();
                }, "How soft and dull a sound behind a wall gets. The ghost and its footsteps stay clearer. Only for you; the ghost hears the same"),
                MenuRow.Toggle("Sounds come from the doorway", _sides.Value, on =>
                {
                    _sides.Value = Sounds.Sides = on;
                    MelonPreferences.Save();
                }, "On: from the side of the opening that a sound comes through. Off: from where it really is, straight through the wall")
            });

            // Off until the player switches it on: it is still a trial.
            ModToggleHelper.Register(ModId, ModName, false, SetModEnabled);
            _enabled = ModToggleHelper.IsEnabled(ModId, false);
            KeybindHelper.RegisterKeybind(ModId, ModName, "ToggleMod", "Realistic Sound On/Off", SwitchKey);
        }

        private void UseStrength() => Sounds.Strength = _strength.Value switch { Light => 0.5f, Strong => 1f, _ => 0.75f };

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            _failed = false;
            ForgetTimes();
            try { Sounds.Reset(); }
            catch (Exception ex) { Stop(ex); }
        }

        public override void OnUpdate()
        {
            if (KeybindHelper.WasPressed(ModId, "ToggleMod", SwitchKey)) ModToggleHelper.SetEnabled(ModId, !_enabled);
        }

        public override void OnLateUpdate()
        {
            if (!_enabled || _failed) return;
            long start = Stopwatch.GetTimestamp();
            try { Sounds.Update(); }
            catch (Exception ex)
            {
                Stop(ex);
                return;
            }
            long now = Stopwatch.GetTimestamp(), spent = now - start;
            _spent += spent;
            if (spent > _worst) _worst = spent;
            _frames++;
            if (now >= _reportAt) Report();
        }

        /// <summary>Twice a minute, so that the log shows what this mod really costs.</summary>
        private void Report()
        {
            if (_reportAt != 0 && ModLog.On && LevelController.field_Public_Static_LevelController_0 != null)
            {
                double ms = 1000.0 / Stopwatch.Frequency;
                ModLog.Msg($"Realistic Sound, time per frame: {_spent * ms / _frames:0.000} ms on average, {_worst * ms:0.00} ms at worst, {_frames} frames. {Sounds.Status}");
            }
            ForgetTimes();
            _reportAt = Stopwatch.GetTimestamp() + (long)(ReportSeconds * Stopwatch.Frequency);
        }

        private void ForgetTimes() => (_spent, _worst, _frames, _reportAt) = (0, 0, 0, 0);

        /// <summary>Until the next scene; sound goes on as in the normal game.</summary>
        private void Stop(Exception ex)
        {
            _failed = true;
            ModLog.Error($"Walls don't muffle sounds any more until the next map: {ex}");
            PutBack();
        }

        private static void PutBack()
        {
            try { Sounds.PutBack(); }
            catch (Exception ex) { ModLog.Error($"Some sounds may stay muffled until the next map: {ex}"); }
        }

        public void SetModEnabled(bool enabled)
        {
            _enabled = enabled;
            ForgetTimes();
            if (!enabled) PutBack();
            ModLog.Msg(enabled ? "Realistic Sound is on" : "Realistic Sound is off");
        }
    }
}
