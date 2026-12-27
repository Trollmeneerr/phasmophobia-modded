using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Unity.Services.Vivox.AudioTaps;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PrivateServer.Voice
{
    /// <summary>
    /// Plays one player's voice on one channel through the AudioSource that the game sets up itself, so the game's distance,
    /// room, wall and radio effects all apply. Works like the game's own feeder: a clip of one second that loops, in which
    /// the sound is written just ahead of where it is playing.
    /// </summary>
    internal sealed unsafe class VoiceOutlet
    {
        private const int Length = VoiceFormat.Rate, Block = 6 * VoiceFormat.Frame; // a frame, and silence after it in case the game hangs

        private static Il2CppStructArray<float> _silence, _block; // only used on the game's main thread

        public readonly VoiceStream Stream = new();
        private readonly GameObject _object;
        private readonly AudioSource _source;
        private readonly AudioClip _clip;
        private bool _playing;
        private int _position;
        private long _played, _written;

        public GameObject GameObject => _object;
        public AudioSource Source => _source;

        public VoiceOutlet(string name)
        {
            _silence ??= new Il2CppStructArray<float>(Block);
            _block ??= new Il2CppStructArray<float>(Block);
            _object = new GameObject(name);
            _object.SetActive(false); // nothing on it may start before it is complete
            _source = _object.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.loop = true;
            _clip = AudioClip.Create(name, Length, 1, VoiceFormat.Rate, false);
            _source.clip = _clip;
            _object.AddComponent<VivoxParticipantTap>().enabled = false; // the game keeps this one to find the AudioSource again
            _object.SetActive(true);
        }

        /// <summary>Where an IL2CPP array keeps its values. The game's garbage collector never moves objects.</summary>
        private static float* Values(Il2CppStructArray<float> array) => (float*)(array.Pointer + 4 * IntPtr.Size);

        /// <summary>Every frame. Returns true when it started to play just now.</summary>
        /// <param name="lead">How many samples to stay ahead of what is playing.</param>
        public bool Update(long now, int lead, bool audible)
        {
            if (!_playing && !Stream.HasSound) return false;
            if (!audible || !_source || !_source.isActiveAndEnabled)
            {
                Stream.Drop();
                Stop();
                return false;
            }

            bool started = false;
            if (!_playing)
            {
                if (Stream.Read(Values(_block), now) != VoiceRead.Sound) return false;
                _source.timeSamples = 0;
                (_position, _played, _written) = (0, 0, lead);
                _clip.SetData(_silence, 0);
                Write();
                _source.Play();
                started = _playing = true;
            }
            else if (!_source.isPlaying) // switched off and on again in between
            {
                _playing = false;
                return false;
            }

            int position = _source.timeSamples;
            _played += (position - _position + Length) % Length;
            _position = position;
            while (_written - _played < lead)
            {
                if (Stream.Read(Values(_block), now) != VoiceRead.Sound)
                {
                    if (_written <= _played) Stop(); // all played; before old sound in the clip comes round again
                    break;
                }
                if (_written - _played < VoiceFormat.Frame) // after a pause or a hang: get ahead again
                {
                    _written = _played + lead;
                    _clip.SetData(_silence, (int)(_played % Length));
                }
                Write();
            }
            return started;
        }

        private void Write()
        {
            _clip.SetData(_block, (int)(_written % Length));
            _written += VoiceFormat.Frame;
        }

        private void Stop()
        {
            if (_playing && _source) _source.Stop();
            _playing = false;
        }

        public void Destroy()
        {
            Stop();
            Stream.Dispose();
            if (_clip) Object.Destroy(_clip);
            if (_object) Object.Destroy(_object);
        }
    }
}
