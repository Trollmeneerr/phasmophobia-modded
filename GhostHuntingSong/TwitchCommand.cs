using System;
using System.Linq;

namespace GhostHuntingSong
{
    /// <summary>
    /// Adds "!huntmusic song" to the Twitch Integration mod: the ghost hunts with that song. Does nothing without it.
    /// </summary>
    public static class TwitchCommand
    {
        public static void Register(SongLibrary songs)
        {
            try
            {
                Type actions = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "TwitchIntegration")
                    ?.GetType("TwitchIntegration.ModActions");
                actions?.GetMethod("Register")?.Invoke(null, new object[]
                {
                    Core.ModId, "huntmusic", "Hunt with a song", "!huntmusic <song>", "hunt",
                    (Func<string[]>)SongLibrary.Titles,
                    (Func<string, string>)(input => SongAliases.Resolve(input, SongLibrary.Titles())),
                    // Loads the song while the hunt waits to start.
                    (Action<string>)songs.PlayNext,
                    (Func<string, bool>)(title => songs.Current?.Title == title || songs.IsBroken(title)),
                    (Func<string, string>)(title =>
                    {
                        songs.PlayNext(title);
                        Core.ArmForNextHunt();
                        if (!songs.IsBroken(title)) return $"with {title}";
                        return songs.Current == null ? $"without music: '{title}' can't be played" : $"with {songs.Current.Title}, because '{title}' can't be played";
                    })
                });
            }
            catch (Exception ex)
            {
                ModLog.Error($"Could not add !huntmusic to Twitch: {ex.Message}");
            }
        }
    }
}
