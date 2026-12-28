using System;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;
using ModToggles;

namespace CameraScreens
{
    /// <summary>
    /// Photo and video cameras cost less. Each camera that is on makes the game draw the whole house once more in every frame.
    /// Here all screens together, also those in the truck, only get so many new pictures that they take a small part of the time.
    /// Photos, evidence and what other players see stay the same.
    /// </summary>
    public class Core : PhasmophobiaQOL.QolPart
    {
        public const string ModId = "CameraScreens", ModName = "Faster Cameras";
        public override string Id => ModId;

        private const int UsualPace = 10, UsualPercent = 10;
        private static readonly int[] Paces = { 5, 10, 15, 20, 25, 30 }; // low to high: the right arrow is more
        private static readonly int[] Percents = { 5, 10, 15, 20, 30, 0 }; // 0 is no limit
        private static readonly string[] PaceNames = Paces.Select(p => p.ToString()).ToArray(), PercentNames = Percents.Select(NameOfPercent).ToArray();

        private MelonPreferences_Entry<int> _pace, _percent;
        private MelonPreferences_Entry<bool> _shadows;

        public override void OnInitializeMelon()
        {
            var category = MelonPreferences.CreateCategory(ModId, ModName);
            _percent = category.CreateEntry("ScreenTime", UsualPercent, "The most time that camera screens may take, in percent (" + string.Join(" / ", Percents) + "; 0 is no limit)");
            _pace = category.CreateEntry("ScreenPace", UsualPace, "The most new pictures per second on camera screens (" + string.Join(" / ", Paces) + ")");
            _shadows = category.CreateEntry("ScreenShadows", false, "Shadows on camera screens");
            if (Array.IndexOf(Percents, _percent.Value) < 0) _percent.Value = UsualPercent;
            if (Array.IndexOf(Paces, _pace.Value) < 0) _pace.Value = UsualPace;

            bool canPace = Patches.CanPace;
            if (!canPace) ModLog.Error("Faster Cameras can't follow how this version of the game draws, so it does nothing.");
            else if (!Patches.CanPaceTruck) ModLog.Error("Faster Cameras can't follow the screens in the truck in this version of the game, so those may still be slow.");
            Use();

            ModMenuLink.RegisterSettings(ModId, () => new List<Dictionary<string, object>>
            {
                MenuRow.Choice("Most FPS that cameras may cost", NameOfPercent(_percent.Value), PercentNames, choice => Step(_percent, Percents, Array.IndexOf(PercentNames, choice)),
                    "Camera screens change less often when they would cost more than this. Lower is faster"),
                MenuRow.Choice("Most new pictures per second", _pace.Value.ToString(), PaceNames, choice => Step(_pace, Paces, Array.IndexOf(PaceNames, choice)),
                    "For all camera screens together, also those in the truck. Fewer is faster"),
                MenuRow.Toggle("Shadows on camera screens", _shadows.Value, on => Save(_shadows, on), "Off is faster, but light can shine through walls on the screen. Photos always have shadows")
            });

            ModToggleHelper.Register(ModId, ModName, true, SetModEnabled);
            Feeds.On = canPace && ModToggleHelper.IsEnabled(ModId, true);
        }

        private static string NameOfPercent(int percent) => percent == 0 ? "No limit" : percent + " %";

        /// <summary>The menu goes round: after the last value comes the first. For an amount that is strange, so here it stops.</summary>
        private void Step(MelonPreferences_Entry<int> entry, int[] values, int to)
        {
            if (!Turns.GoesRound(Array.IndexOf(values, entry.Value), to, values.Length)) Save(entry, values[to]);
        }

        private void Save<T>(MelonPreferences_Entry<T> entry, T value)
        {
            entry.Value = value;
            Use();
            MelonPreferences.Save();
        }

        private void Use() => (Feeds.Percent, Feeds.PerSecond, Feeds.Shadows) = (_percent.Value, _pace.Value, _shadows.Value);

        public void SetModEnabled(bool enabled)
        {
            Feeds.On = enabled && Patches.CanPace;
            ModLog.Msg(enabled ? "Faster Cameras is on" : "Faster Cameras is off");
        }

        public override void OnSceneWasLoaded(int buildIndex, string sceneName) => Feeds.NewScene();

        public override void OnLateUpdate() => Feeds.Follow();

        public override void OnDeinitializeMelon() => Feeds.PutBack();
    }
}
