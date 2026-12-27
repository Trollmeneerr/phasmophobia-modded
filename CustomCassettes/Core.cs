using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2Cpp;
using Il2CppPhoton.Pun;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;

[assembly: MelonInfo(typeof(CustomCassettes.Core), "Custom Cassettes", PackVersion.Number, "TheFridge")]
[assembly: MelonGame("Kinetic Games", "Phasmophobia")]

namespace CustomCassettes
{
    /// <summary>
    /// Adds one extra cassette tape for every audio file in UserData/CustomCassettes, on every map with a cassette player:
    /// 42 Edgefield Road, and maps of the Map Maker where one was put down.
    /// </summary>
    public class Core : MelonMod
    {
        private const string ModId = "CustomCassettes";
        private const float LevelReadyTimeout = 120f;
        private const int MostTapes = SharedTapes.MaxShared;

        private static readonly string SongFolder = Path.Combine(MelonEnvironment.UserDataDirectory, "CustomCassettes");

        private readonly Dictionary<string, AudioClip> _clips = new(StringComparer.OrdinalIgnoreCase);
        private MelonPreferences_Entry<int> _maxTapes;
        private TapeVolume _volume;
        private readonly PlayerPower _power = new();
        private int _levelToken;
        private string _reading; // the song that is read now
        /// <summary>The first cassette player of this level. Gone when the level is, and null without one.</summary>
        private CassettePlayer _player;

        public override void OnInitializeMelon()
        {
            ModLog.Start(LoggerInstance);
            ModTheme.Start(MelonLoader.Utils.MelonEnvironment.UserDataDirectory);
            var category = MelonPreferences.CreateCategory("CustomCassettes", "Custom Cassettes");
            _maxTapes = category.CreateEntry("MaxTapes", 8, "Maximum number of custom tapes");
            _volume = new TapeVolume(category);

            ModToggles.ModToggleHelper.Register(ModId, "Custom Cassettes", true, null);
            Directory.CreateDirectory(SongFolder);
            LoadingHold.Wanted = ReadBehindScreen;
            ModMenuLink.RegisterSettings(ModId, () => new List<Dictionary<string, object>>
            {
                _volume.MenuRow(),
                MenuRow.Choice("Custom tapes at most", _maxTapes.Value.ToString(), Steps(new[] { 0, 4, 8, 12, 16, 20, 30, 40, MostTapes }, _maxTapes.Value, ""), v =>
                {
                    _maxTapes.Value = int.Parse(v);
                    MelonPreferences.Save();
                }, "One tape for each song in UserData/CustomCassettes. Used from the next contract", expert: true)
            });

            int found = FindSongs(int.MaxValue).Count, used = FindSongs(Math.Min(_maxTapes.Value, MostTapes)).Count;
            ModLog.Msg($"Found {found} song(s) in {SongFolder}");
            if (found > used)
                ModLog.Warning($"Only the first {used} songs (by name) get a tape. For more, raise 'Custom tapes at most' in Mod Manager > Settings (with General > Menu on Expert), or MaxTapes in UserData/MelonPreferences.cfg (at most {MostTapes}).");
        }

        /// <summary>The choices of a setting, with the current value between them when that is another one.</summary>
        internal static string[] Steps(int[] steps, int current, string unit) =>
            steps.Append(current).Distinct().OrderBy(s => s).Select(s => s + unit).ToArray();

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            // Seasonal scenes ("Edgefield_Street_House Holiday", "Test_Level None") load on top of the level and must not
            // cancel or repeat the spawn. Before the player is found, the search simply starts again.
            if (sceneName != "Main_Menu" && _player != null) return;

            int token = ++_levelToken;
            _player = null;
            _volume.Forget();
            _power.Forget();
            if (sceneName == "Main_Menu")
            {
                LoadingHold.Forget();
                _reading = null;
                SharedTapes.Clear();
            }
            else if (ModToggles.ModToggleHelper.IsEnabled(ModId, true)) MelonCoroutines.Start(AddTapes(token));
        }

        public override void OnUpdate()
        {
            LoadingHold.Update();
            if (_player == null) return;
            _volume.Update();
            string message = _power.Update();
            if (message != null) _volume.Show(message);
        }

        public override void OnGUI()
        {
            if (_player != null) _volume.Draw();
        }

        private static List<string> FindSongs(int max)
        {
            if (!Directory.Exists(SongFolder)) return new List<string>();
            return Directory.GetFiles(SongFolder)
                .Where(SongLoader.IsSupported)
                .OrderBy(p => Path.GetFileName(p).ToLowerInvariant(), StringComparer.Ordinal)
                .Take(Math.Max(0, max))
                .ToList();
        }

        private IEnumerator AddTapes(int token)
        {
            float deadline = Time.realtimeSinceStartup + LevelReadyTimeout;
            while (!IsLevelReady())
            {
                if (token != _levelToken) yield break;
                if (Time.realtimeSinceStartup > deadline) yield break; // no level, such as the menu's own scenes
                yield return new WaitForSeconds(0.25f);
            }

            // The Map Maker builds its house while the level loads. Without a cassette player there is nothing to do, and no
            // song is read. A map that is only open for its furniture is switched off, so its player isn't found.
            yield return new WaitForSeconds(0.5f);
            if (token != _levelToken) yield break;
            List<CassettePlayer> players = TapeSpawner.FindPlayers();
            if (players.Count == 0) yield break;
            _player = players[0];
            _volume.Use(players);
            try
            {
                _power.Use(players);
            }
            catch (Exception ex)
            {
                ModLog.Error($"The cassette player can't be given power, so tapes may stay silent until you switch the breaker off and on: {ex}");
            }
            string level = SharedTapes.LevelOf(_player);
            while (LoadingHold.IsHeld) yield return null;
            if (token != _levelToken || _player == null) yield break;

            if (!SharedTapes.IsAlone && !SharedTapes.OnPrivateServer)
            {
                ModLog.Msg("With other players, tapes are only added on a private server.");
                _volume.Show("Custom tapes with other players only work on a private server");
                yield break;
            }

            _volume.ClearMissing();
            if (_maxTapes.Value <= 0 && SharedTapes.IsHost) yield break; // the player turned the tapes off
            List<string> songs = FindSongs(Math.Min(_maxTapes.Value, MostTapes));
            List<TapeInfo> shared = null;
            int templateId = 0;
            if (!SharedTapes.IsHost)
            {
                deadline = Time.realtimeSinceStartup + LevelReadyTimeout;
                while ((shared = SharedTapes.Read(level, out templateId)) == null)
                {
                    if (token != _levelToken) yield break;
                    if (Time.realtimeSinceStartup > deadline)
                    {
                        ModLog.Msg("The host has no custom tapes (or an older version of this mod), so none were added.");
                        yield break;
                    }
                    yield return new WaitForSeconds(0.25f);
                }
                songs = FindSongs(int.MaxValue).Where(s => shared.Any(t => IsSong(t, s))).ToList();
            }
            else if (songs.Count == 0)
            {
                ModLog.Warning($"No .mp3/.ogg/.wav files in {SongFolder}, so no tapes were added.");
                _volume.Show("No custom tapes: put songs in UserData/CustomCassettes");
                yield break;
            }

            // Usually done behind the loading screen; this is for what the host has more, or a map where that didn't work.
            int late = songs.Count(s => !IsRead(s));
            if (late > 0) ModLog.Msg($"{late} song(s) are read after the map has opened.");
            yield return ReadSongs(songs, () => token == _levelToken);
            if (token != _levelToken) yield break;

            // Let the original tapes finish Start() and settle before copying them.
            yield return new WaitForSeconds(1f);
            if (token != _levelToken || _player == null) yield break;

            try
            {
                if (shared != null)
                {
                    ShowResult(TapeSpawner.SpawnShared(_player, shared, templateId, FindClip));
                    yield break;
                }
                List<TapeInfo> tapes = TapeSpawner.Spawn(_player, songs, _clips, out templateId);
                if (SharedTapes.IsMultiplayer && tapes.Count > 0) SharedTapes.Publish(level, templateId, tapes);
                ShowResult(tapes.Count);
            }
            catch (Exception ex)
            {
                ModLog.Error($"Adding tapes failed: {ex}");
                ShowResult(0);
            }
        }

        private bool IsRead(string song) => _clips.TryGetValue(song, out AudioClip clip) && clip != null;

        /// <summary>One after another, and never the same one twice at the same time.</summary>
        private IEnumerator ReadSongs(List<string> songs, Func<bool> goOn)
        {
            foreach (string song in songs)
            {
                while (_reading != null && goOn()) yield return null;
                if (!goOn()) yield break;
                if (IsRead(song)) continue;
                _reading = song;
                yield return SongLoader.Load(song, clip => AddClip(song, clip),
                    error => ModLog.Error($"Could not load '{Path.GetFileName(song)}': {error}"));
                _reading = null;
                LoadingHold.Progress();
            }
        }

        /// <summary>
        /// Called when the level is loaded and the loading screen still shows. Only a map with a cassette player needs the
        /// songs, and they stay in memory, so usually just the first such map of a session loads longer.
        /// </summary>
        /// <returns>True when the loading screen has to wait for songs.</returns>
        private bool ReadBehindScreen()
        {
            if (!ModToggles.ModToggleHelper.IsEnabled(ModId, true) || !IsLevelReady()) return false;
            if (!SharedTapes.IsAlone && !SharedTapes.OnPrivateServer) return false;
            if (TapeSpawner.FindPlayers().Count == 0) return false;
            List<string> songs = FindSongs(Math.Min(_maxTapes.Value, MostTapes));
            if (SharedTapes.IsHost) SharedTapes.PublishSongs(songs.Select(Path.GetFileNameWithoutExtension));
            else songs = HostSongs() ?? songs; // not known yet: most likely the same ones
            if (SharedTapes.IsHost && songs.All(IsRead)) return false;
            MelonCoroutines.Start(ReadThenGoOn(songs, LoadingHold.Number));
            return true;
        }

        private IEnumerator ReadThenGoOn(List<string> songs, int wait)
        {
            float began = Time.realtimeSinceStartup;
            int read = songs.Count(s => !IsRead(s));
            // The loading screen first gets a picture, with the level behind it.
            yield return null;
            yield return ReadSongs(songs, () => LoadingHold.Number == wait);
            if (LoadingHold.Number != wait) yield break;
            // Meanwhile the host has said which songs it uses.
            if (!SharedTapes.IsHost && HostSongs() is { } more) yield return ReadSongs(more, () => LoadingHold.Number == wait);
            if (LoadingHold.Number != wait) yield break;
            if (read > 0) ModLog.Msg($"{read} song(s) read behind the loading screen in {Time.realtimeSinceStartup - began:0.0} s.");
            LoadingHold.Release();
        }

        /// <summary>This player's files of the songs the host uses, or null when the host hasn't said that.</summary>
        private static List<string> HostSongs()
        {
            HashSet<string> titles = SharedTapes.Songs();
            return titles == null ? null : FindSongs(int.MaxValue).Where(s => titles.Contains(Path.GetFileNameWithoutExtension(s))).ToList();
        }

        private void ShowResult(int count) => _volume.Show(count == 0
            ? "Custom tapes could not be added; MelonLoader/Latest.log says why"
            : count == 1 ? "1 custom tape added near the cassette player" : $"{count} custom tapes added near the cassette player");

        private void AddClip(string song, AudioClip clip)
        {
            _clips[song] = clip;
            try
            {
                ModLog.Msg($"'{clip.name}' average level: {20 * Math.Log10(TapeVolume.Measure(clip)):F1} dB");
            }
            catch (Exception ex)
            {
                ModLog.Error($"Could not measure how loud '{clip.name}' is: {ex.Message}");
            }
        }

        private static bool IsSong(TapeInfo tape, string path) =>
            string.Equals(Path.GetFileNameWithoutExtension(path), tape.Title, StringComparison.OrdinalIgnoreCase);

        /// <summary>This player's own copy of the song, or silence of the same length.</summary>
        private AudioClip FindClip(TapeInfo tape)
        {
            AudioClip own = _clips.Where(c => IsSong(tape, c.Key) && c.Value != null).Select(c => c.Value).FirstOrDefault();
            if (own != null) return own;
            ModLog.Warning($"You don't have the song '{tape.Title}', so that tape is silent for you. Put it in {SongFolder} under the same name.");
            AudioClip silence = SongLoader.Silence(tape.Title, tape.Length);
            _volume.AddMissing(silence);
            return silence;
        }

        private static bool IsLevelReady() =>
            GameController.field_Public_Static_GameController_0 != null
            && LevelController.field_Public_Static_LevelController_0 != null;
    }
}
