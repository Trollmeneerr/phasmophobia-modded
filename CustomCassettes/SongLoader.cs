using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace CustomCassettes
{
    public static class SongLoader
    {
        public static bool IsSupported(string path) => GetAudioType(path) != AudioType.UNKNOWN;

        private static AudioType GetAudioType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".mp3" => AudioType.MPEG,
            ".ogg" => AudioType.OGGVORBIS,
            ".wav" => AudioType.WAV,
            _ => AudioType.UNKNOWN
        };

        public static AudioClip Silence(string title, float seconds)
        {
            const int rate = 8000;
            AudioClip clip = AudioClip.Create(title, (int)(seconds * rate), 1, rate, false);
            clip.name = title;
            return clip;
        }

        public static IEnumerator Load(string path, Action<AudioClip> onLoaded, Action<string> onError)
        {
            UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, GetAudioType(path));
            yield return request.SendWebRequest();

            AudioClip clip = null;
            string error = null;
            try
            {
                if (request.result == UnityWebRequest.Result.Success)
                    clip = DownloadHandlerAudioClip.GetContent(request);
                else
                    error = request.error;
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            request.Dispose();

            if (clip == null || clip.length <= 0f)
            {
                onError(error ?? "the file could not be decoded");
                yield break;
            }

            clip.name = Path.GetFileNameWithoutExtension(path);
            clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
            onLoaded(clip);
        }
    }
}
