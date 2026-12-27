using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Il2Cpp;
using Il2CppPhoton.Pun;
using MelonLoader;
using UnityEngine;
using Hashtable = Il2CppExitGames.Client.Photon.Hashtable;

namespace CustomCassettes
{
    public sealed class TapeInfo
    {
        public string Title;
        public float Length;
        public int ViewId;
        public Vector3 Position;
    }

    /// <summary>
    /// In multiplayer the host decides which tapes there are and where they lie, and shares that as a room property.
    /// Every player then has the same tapes with the same network IDs, also without the same songs. Songs aren't sent.
    /// </summary>
    public static class SharedTapes
    {
        private const string Key = "customCassettes", SongsKey = "customCassettesSongs";
        public const int MaxShared = 50;

        public static bool IsMultiplayer => PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode;
        /// <summary>Whether this player decides about the tapes: alone, or as the host.</summary>
        public static bool IsHost => !IsMultiplayer || PhotonNetwork.IsMasterClient;
        public static bool IsAlone => !IsMultiplayer || PhotonNetwork.CurrentRoom.PlayerCount <= 1;

        /// <summary>Extra tapes don't belong in lobbies on the official servers.</summary>
        public static bool OnPrivateServer => MelonBase.RegisteredMelons.Any(m => m.Info.Name == "Private Server");

        /// <summary>Which level a list is for: its scene and the network ID of its cassette player.</summary>
        public static string LevelOf(CassettePlayer player) => $"{player.gameObject.scene.name}:{TapeSpawner.IdOf(player)}";

        public static void Publish(string level, int templateId, List<TapeInfo> tapes)
        {
            var lines = new List<string> { $"{templateId.ToString(CultureInfo.InvariantCulture)}|{level}" };
            // File names can't contain '|' or line breaks.
            lines.AddRange(tapes.Select(t => string.Join("|", t.Title, t.ViewId.ToString(CultureInfo.InvariantCulture),
                Text(t.Length), Text(t.Position.x), Text(t.Position.y), Text(t.Position.z))));
            Set(string.Join("\n", lines));
        }

        /// <summary>
        /// Tells the others early which songs the tapes will have, so they can read them behind their loading screen too.
        /// It stays after the match, so from the second one on everybody knows it in time.
        /// </summary>
        public static void PublishSongs(IEnumerable<string> titles)
        {
            if (!IsMultiplayer || !PhotonNetwork.IsMasterClient) return;
            string value = string.Join("\n", titles);
            if (value != Get(SongsKey)) Set(value, SongsKey);
        }

        /// <summary>The titles from <see cref="PublishSongs"/>, or null when the host hasn't told them.</summary>
        public static HashSet<string> Songs()
        {
            string value = IsMultiplayer ? Get(SongsKey) : "";
            return value == "" ? null : new HashSet<string>(value.Split('\n'), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Removes the list of the previous match, so nobody uses it in the next one.</summary>
        public static void Clear()
        {
            if (IsMultiplayer && PhotonNetwork.IsMasterClient && Get() != "") Set("");
        }

        /// <summary>The host's tapes, or null while the host hasn't shared any for this level.</summary>
        public static List<TapeInfo> Read(string level, out int templateId)
        {
            templateId = 0;
            string[] lines = IsMultiplayer ? Get().Split('\n') : new string[0];
            if (lines.Length < 2) return null;
            string[] first = lines[0].Split('|');
            if (first.Length != 2 || first[1] != level || !int.TryParse(first[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out templateId)) return null;

            var tapes = new List<TapeInfo>();
            foreach (string line in lines.Skip(1).Take(MaxShared))
            {
                string[] p = line.Split('|');
                if (p.Length != 6 || !int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)
                    || id <= 0 || id >= PhotonNetwork.MAX_VIEW_IDS
                    || !Number(p[2], out float length) || !Number(p[3], out float x) || !Number(p[4], out float y) || !Number(p[5], out float z)) continue;
                tapes.Add(new TapeInfo { Title = p[0], ViewId = id, Length = Mathf.Clamp(length, 1f, 900f), Position = new Vector3(x, y, z) });
            }
            return tapes;
        }

        private static string Text(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static bool Number(string text, out float value) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && float.IsFinite(value);

        private static string Get(string key = Key)
        {
            Il2CppSystem.Object value = PhotonNetwork.CurrentRoom.CustomProperties[(Il2CppSystem.String)key];
            return value == null ? "" : value.ToString();
        }

        private static void Set(string value, string key = Key)
        {
            var changes = new Hashtable();
            changes[(Il2CppSystem.String)key] = (Il2CppSystem.String)value;
            PhotonNetwork.CurrentRoom.SetCustomProperties(changes, null, null);
        }
    }
}
