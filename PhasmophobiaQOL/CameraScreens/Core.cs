using System;
using System.Collections.Generic;
using System.Linq;
using MelonLoader;
using ModToggles;

namespace CameraScreens
{
    /// <summary>
    /// The screens of photo and video cameras cost less. Each camera that is on makes the game draw the whole house once
    /// more in every frame. Here its screen gets a smaller picture, and a new one only some times per second.
    /// Photos, evidence and what other players see stay the same.
    /// </summary>
    public class Core : PhasmophobiaQOL.QolPart
    {
        public const string ModId = "CameraScreens", ModName = "Faster Cameras";
        public override string Id => ModId;

        private const int UsualPercent = 20, UsualPace = 10;
        private static readonly int[] Percents = { 10, 20, 30, 40, 50, 60, 70, 80, 90, 100 }; // low to high: the right arrow is more
        private static readonly int[] Paces = { 5, 10, 15, 20, 25, 30 };
        private static readonly string[] PercentNames = Percents.Select(NameOfPercent).ToArray(), PaceNames = Paces.Select(p => p.ToString()).ToArray();

        private MelonPreferences_Entry<int> _percent, _pace;
        private MelonPreferences_Entry<bool> _shadows;

        public override void OnInitializeMelon()
        {
            var category = MelonPreferences.CreateCategory(ModId, ModName);
            // Not the names of 1.3.0 (PictureSize, PicturesPerSecond, Shadows): what was saved there would hide the new values.
            _percent = category.CreateEntry("ScreenSize", UsualPercent, "Size of the picture on camera screens, in percent (" + string.Join(" / ", Percents) + ")");
            _pace = category.CreateEntry("ScreenPace", UsualPace, "New pictures per second on camera screens (" + string.Join(" / ", Paces) + ")");
            _shadows = category.CreateEntry("ScreenShadows", false, "Shadows on camera screens");
            if (Array.IndexOf(Percents, _percent.Value) < 0) _percent.Value = UsualPercent;
            if (Array.IndexOf(Paces, _pace.Value) < 0) _pace.Value = UsualPace;

            bool canPace = Patches.CanPace, canResize = Patches.CanResize;
            if (!canPace) ModLog.Error("Faster Cameras can't follow how this version of the game draws, so it does nothing.");
            else if (!canResize) ModLog.Error("Camera screens keep their full size: this version of the game can't be told to save photos and videos in full quality.");
            Feeds.CanResize = canPace && canResize;
            Use();

            ModMenuLink.RegisterSettings(ModId, () => new List<Dictionary<string, object>>
            {
                Feeds.CanResize
                    ? MenuRow.Choice("Picture size on camera screens", NameOfPercent(_percent.Value), PercentNames, choice => Step(_percent, Percents, Array.IndexOf(PercentNames, choice)),
                        "Smaller is faster and less sharp. Photos and videos in your journal keep their full quality")
                    : MenuRow.Info("Picture size on camera screens", "Full", "Can't be changed in this version of the game"),
                MenuRow.Choice("New pictures per second", _pace.Value.ToString(), PaceNames, choice => Step(_pace, Paces, Array.IndexOf(PaceNames, choice)),
                    "How often a camera screen changes. Fewer is faster"),
                MenuRow.Toggle("Shadows on camera screens", _shadows.Value, on => Save(_shadows, on), "Off is faster, but light can shine through walls on the screen. Photos always have shadows")
            });

            ModToggleHelper.Register(ModId, ModName, true, SetModEnabled);
            Feeds.On = canPace && ModToggleHelper.IsEnabled(ModId, true);
        }

        private static string NameOfPercent(int percent) => percent + " %";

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
