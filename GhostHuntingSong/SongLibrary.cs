using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CustomCassettes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Pun;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;
using Hashtable = Il2CppExitGames.Client.Photon.Hashtable;
using Object = UnityEngine.Object;

namespace GhostHuntingSong
{
    public sealed class Song
    {
        public string Title;
        public AudioClip Clip;
        public float Loudness;
        public float[] Beats;
        public SongColors Colors;
    }

    /// <summary>
    /// Keeps the chosen song loaded. The songs are those of the Custom Cassettes mod. With friends the host's choice
    /// counts, shared as a room property. Songs aren't sent: without the host's song you hear your own choice.
    /// </summary>
    public sealed class SongLibrary
    {
        private const string DefaultSong = "Caramelldansen", RoomKey = "ghostSong", PlayKey = "ghostSongPlay";

        /// <summary>The menu choice for no song in normal hunts. Songs viewers ask for through Twitch still play.</summary>
        public const string None = "None";

        public static readonly string Folder = Path.Combine(MelonEnvironment.UserDataDirectory, "CustomCassettes");

        private readonly MelonPreferences_Entry<string> _choice;
        private readonly HashSet<string> _broken = new(StringComparer.OrdinalIgnoreCase); // titles that couldn't be loaded
        private string _wanted, _missing, _next;
        private bool _reportedEmpty;
        private float _nextCheck;

        public Song Current { get; private set; }

        /// <summary>True when the player chose None. Core still lets a hunt play that a viewer asked for.</summary>
        public bool Off => _choice.Value == None;

        public SongLibrary(MelonPreferences_Category category)
        {
            _choice = category.CreateEntry("Song", DefaultSong, "Song (file name without .mp3)");
            Directory.CreateDirectory(Folder);
        }

        public Dictionary<string, object> MenuRow() => ModShared.MenuRow.Choice("Song during a hunt", _choice.Value, new[] { None }.Concat(Titles()).ToArray(), Choose,
            "The song the ghost plays while it hunts. With friends, the host's choice counts. None: only songs that Twitch viewers ask for");

        /// <summary>A song for the next hunt only, asked for through Twitch; afterwards the chosen song again.</summary>
        public void PlayNext(string title)
        {
            _next = title;
            _nextCheck = 0f;
        }

        public void ClearNext()
        {
            if (_next == null) return;
            _next = null;
            _nextCheck = 0f;
        }

        /// <summary>True when the file of this song couldn't be loaded.</summary>
        public bool IsBroken(string title) => _broken.Contains(title);

        private static IEnumerable<string> Files() => Directory.Exists(Folder) ? Directory.GetFiles(Folder).Where(SongLoader.IsSupported) : Array.Empty<string>();

        public static string[] Titles() => Files()
            .Select(Path.GetFileNameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToArray();

        private string FindFile(string title) => Files().FirstOrDefault(f => !IsBroken(Path.GetFileNameWithoutExtension(f))
            && string.Equals(Path.GetFileNameWithoutExtension(f), title, StringComparison.OrdinalIgnoreCase));

        private void Choose(string title)
        {
            _choice.Value = title;
            _broken.Remove(title); // choosing it again tries again
            MelonPreferences.Save();
            _nextCheck = 0f;
        }

        public void Update()
        {
            if (Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + 1f;

            string title = SharedChoice(_next ?? _choice.Value);
            if (title == None) return; // nothing to load; the song of an earlier hunt may stay loaded
            string file = FindFile(title);
            bool found = file != null;
            file ??= FindFile(_choice.Value) ?? FindFile(DefaultSong) ?? Files().FirstOrDefault(f => !IsBroken(Path.GetFileNameWithoutExtension(f)));
            if (file == null)
            {
                if (!_reportedEmpty) ModLog.Warning($"There are no songs that can be played in {Folder}, so hunts have no music. Put an .mp3, .ogg or .wav file there.");
                _reportedEmpty = true;
                return;
            }
            _reportedEmpty = false;
            if (!found && title != _missing)
            {
                _missing = title;
                ModLog.Warning($"The song '{title}' {(IsBroken(title) ? "can't be played" : "isn't in " + Folder)}, so '{Path.GetFileNameWithoutExtension(file)}' is used.");
            }
            if (file == _wanted) return;
            _wanted = file;
            if (Current != null && Current.Title == Path.GetFileNameWithoutExtension(file)) return; // still loaded
            MelonCoroutines.Start(Load(file));
        }

        private static string SharedChoice(string mine) => Shared(RoomKey, mine);

        /// <summary>
        /// Whether a hunt has music: the host decides for everyone, so a hunt a viewer asked for is heard by all.
        /// </summary>
        public static bool SharedPlay(bool mine) => Shared(PlayKey, mine ? "yes" : "no") != "no";

        /// <summary>The host's value of a room property; the host's own value when this player is the host.</summary>
        private static string Shared(string key, string mine)
        {
            if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode || !MelonBase.RegisteredMelons.Any(m => m.Info.Name == "Private Server"))
                return mine;

            Il2CppSystem.Object value = PhotonNetwork.CurrentRoom.CustomProperties[(Il2CppSystem.String)key];
            string shared = value == null ? "" : value.ToString();
            if (!PhotonNetwork.IsMasterClient) return shared == "" ? mine : shared;
            if (shared != mine)
            {
                var changes = new Hashtable();
                changes[(Il2CppSystem.String)key] = (Il2CppSystem.String)mine;
                PhotonNetwork.CurrentRoom.SetCustomProperties(changes, null, null);
            }
            return mine;
        }

        private IEnumerator Load(string file)
        {
            AudioClip clip = null;
            yield return SongLoader.Load(file, c => clip = c, error => ModLog.Error($"Could not load '{Path.GetFileName(file)}': {error}"));
            if (clip == null)
            {
                _broken.Add(Path.GetFileNameWithoutExtension(file));
                if (_wanted == file) _wanted = null; // so another song is loaded instead
                yield break;
            }

            // A few blocks per frame, so the game doesn't stutter.
            const int frames = 32768;
            var analyzer = new SongAnalyzer(clip.frequency, clip.channels);
            var buffer = new Il2CppStructArray<float>(frames * clip.channels);
            for (int at = 0; at + frames <= clip.samples && file == _wanted; at += frames)
            {
                if (!clip.GetData(buffer, at)) break;
                analyzer.Add(buffer);
                yield return null;
            }
            if (file != _wanted)
            {
                Object.Destroy(clip);
                yield break;
            }

            string title = Path.GetFileNameWithoutExtension(file);
            AudioClip old = Current?.Clip;
            Current = new Song { Title = title, Clip = clip, Loudness = analyzer.Loudness, Beats = analyzer.FindBeats(), Colors = SongColors.Load(title) };
            if (old != null) Object.Destroy(old);
            ModLog.Msg($"Ghost song: '{title}' ({clip.length:F0}s, level {20 * Math.Log10(Current.Loudness):F1} dB, {Current.Beats.Length} light beats, lights: {Current.Colors}).");
        }
    }
}
