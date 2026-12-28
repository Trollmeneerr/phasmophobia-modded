using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using MelonLoader;
using ModToggles;
using UnityEngine;

namespace SmootherFrames
{
    /// <summary>
    /// Less to draw in a level. The game already skips what is outside the view or behind walls, draws many things in one go and
    /// uses its objects again, so this only does what it leaves: tiny shadows, and simpler models for what is far away.
    /// </summary>
    public class Core : PhasmophobiaQOL.QolPart
    {
        public const string ModId = "SmootherFrames", ModName = "Smoother Frames";
        public override string Id => ModId;

        private const float LookEvery = 1f, Settles = 3f, Longest = 30f, ReportEvery = 30f; // seconds
        private const string Own = "Game's own";
        // The game has 2: a model changes to a simpler one twice as far away as it was made for.
        private static readonly (string Name, float? Most)[] Distances = { (Own, null), ("Sooner", 1.5f), ("Soonest", 1f) };
        private static readonly string[] DistanceNames = Distances.Select(d => d.Name).ToArray();

        private MelonPreferences_Entry<bool> _shadows;
        private MelonPreferences_Entry<string> _distance;
        private bool _skip; // not saved: if it goes wrong, a new start of the game is always good

        private readonly Lowered _models = new();
        private readonly FrameTimes _times = new();
        private bool _enabled, _failed, _ready;
        private IntPtr _level;
        private float _nextLook, _since, _readyAt, _reportAt;

        public override void OnInitializeMelon()
        {
            var category = MelonPreferences.CreateCategory(ModId, ModName);
            _shadows = category.CreateEntry("SmallThingsNoShadow", true, "Small things that never move cast no shadow");
            _distance = category.CreateEntry("SimplerModels", Own, "How near simpler models are used (" + string.Join(" / ", DistanceNames) + ")");
            if (Array.IndexOf(DistanceNames, _distance.Value) < 0) _distance.Value = Own;

            ModMenuLink.RegisterSettings(ModId, () => new List<Dictionary<string, object>>
            {
                MenuRow.Toggle("Small things cast no shadow", _shadows.Value, on => { _shadows.Value = on; Save(); },
                    "Only tiny things that never move, such as books and sockets. Lamps then have less to draw"),
                MenuRow.Choice("Simpler models", _distance.Value, DistanceNames, choice => { _distance.Value = choice; Save(); },
                    "Things far away have simpler models. Sooner is faster, but you may see things change as you walk"),
                MenuRow.Toggle("Skip hidden things (test)", _skip, on => { _skip = on; Changed(); },
                    "The graphics card skips what is behind other things. Can give errors in the picture, or stop the game. Off again after a restart", expert: true)
            });

            ModToggleHelper.Register(ModId, ModName, true, SetModEnabled);
            _enabled = ModToggleHelper.IsEnabled(ModId, true);
        }

        private void Save()
        {
            MelonPreferences.Save();
            Changed();
        }

        /// <summary>The next frame looks at everything again, and the measuring starts again.</summary>
        private void Changed()
        {
            _nextLook = 0f;
            _reportAt = 0f;
        }

        public void SetModEnabled(bool enabled)
        {
            _enabled = enabled;
            Changed();
            ModLog.Msg(enabled ? "Smoother Frames is on" : "Smoother Frames is off");
        }

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            _failed = false;
            Changed();
        }

        private bool HasWork => SmallShadows.Started || _models.On || HiddenSkip.On;

        public override void OnUpdate()
        {
            if (_failed || !_enabled && !HasWork && !ModLog.On) return;
            try
            {
                float now = Time.unscaledTime;
                if (now >= _nextLook)
                {
                    _nextLook = now + LookEvery;
                    Look(now);
                }
                if (!_ready) return;
                SmallShadows.Step();
                if (ModLog.On) Measure(now);
            }
            catch (Exception ex)
            {
                _failed = true;
                ModLog.Error($"Smoother Frames does nothing until the next map: {ex}");
                PutBack();
            }
        }

        /// <summary>Once a second: is there a level, and is everything as it was chosen?</summary>
        private void Look(float now)
        {
            LevelController level = LevelController.field_Public_Static_LevelController_0;
            IntPtr at = level == null ? IntPtr.Zero : level.Pointer;
            if (at != _level)
            {
                (_level, _since, _readyAt, _ready, _reportAt) = (at, now, 0f, false, 0f);
                SmallShadows.Drop();
            }
            if (!_ready && at != IntPtr.Zero)
            {
                // The ghost comes last, so then everything of the map is there. Some maps have none.
                if (_readyAt == 0f && level.field_Public_GhostAI_0 != null) _readyAt = now + Settles;
                _ready = _readyAt != 0f && now >= _readyAt || now - _since >= Longest;
            }

            bool works = _enabled && _ready;
            if (!works || !_shadows.Value)
            {
                if (SmallShadows.Started) SmallShadows.PutBack();
            }
            else if (!SmallShadows.Started) SmallShadows.Begin();
            Models(works ? Distances[Array.IndexOf(DistanceNames, _distance.Value)].Most : null);
            HiddenSkip.Follow(works && _skip);
        }

        private void Models(float? most)
        {
            if (most == null && !_models.On) return;
            if (_models.Next(QualitySettings.lodBias, most) is { } to) QualitySettings.lodBias = to;
        }

        /// <summary>For the log only: how long frames take, to compare with this mod off.</summary>
        private void Measure(float now)
        {
            if (SmallShadows.Busy) return;
            if (_reportAt == 0f)
            {
                _times.Clear();
                _reportAt = now + ReportEvery;
                return; // this frame did the work of a change
            }
            _times.Add(Time.unscaledDeltaTime * 1000.0);
            if (now < _reportAt) return;
            string what = _enabled ? $"on, {SmallShadows.Count} small things without a shadow, model distance {QualitySettings.lodBias:0.0#}, hidden things {(HiddenSkip.On ? "skipped" : "as the game does")}" : "off";
            ModLog.Msg($"Frame time: {_times.Average:0.00} ms on average, {_times.Slowest(0.01):0.00} ms for the slowest 1 %, {_times.Frames} frames. Smoother Frames {what}");
            _reportAt = 0f;
        }

        private void PutBack()
        {
            try
            {
                SmallShadows.PutBack();
                Models(null);
                HiddenSkip.Follow(false);
            }
            catch (Exception ex)
            {
                ModLog.Error($"Some shadows or models may stay changed until the next map: {ex}");
            }
        }

        public override void OnDeinitializeMelon() => PutBack();
    }
}
