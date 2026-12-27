using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using Il2Cpp;
using Il2CppExitGames.Client.Photon;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Pun;
using Il2CppPhoton.Realtime;
using Unity.Services.Vivox;
using UnityEngine;

namespace PrivateServer.Voice
{
    /// <summary>
    /// Voice chat over the private server instead of Vivox. Only the way the sound travels is ours: who may speak and be heard,
    /// push-to-talk, volume, distance, rooms and the walkie-talkie stay the game's own. Everything here runs on the game's
    /// main thread, unless it says otherwise.
    /// </summary>
    internal static class VoiceChat
    {
        private const byte EventCode = 152, Version = 2;
        private const float SlowEvery = 0.5f;
        private const int AskEvery = 3000, AskTimes = 4, DeviceEvery = 2000;

        private static readonly List<VoiceTalker> Talkers = new();
        private static readonly ConcurrentQueue<string> Log = new();
        private static readonly ConcurrentDictionary<int, VoiceStream> Streams = new(); // read by the voice thread
        private static readonly object EncoderLock = new();

        private static Il2CppSystem.Action<EventData> _listener;
        private static LoadBalancingClient _listeningTo;
        private static float _slow, _frame;
        private static IntPtr _room;
        private static int _actor, _asked;
        private static long _nextAsk, _nextDevice;
        private static bool _toldHeard, _toldSpeak;
        private static string _toldGame;

        private static VoiceLink _link;
        private static VoiceCapture _capture;
        private static VoiceEncoder _encoder;
        private static VoiceEncoder.SendFrame _send;
        private static VoiceTalker _me;

        // Shared with the microphone thread.
        private static volatile int _transmit = -1;
        private static int _sending = -1;
        private static volatile float _myLevel;

        /// <summary>True when Vivox is replaced. False: nothing of the game was changed.</summary>
        public static bool Installed { get; private set; }

        /// <summary>The lobby has no walkie-talkie channel. This is how the game itself checks it.</summary>
        private static bool InMenu => MainManager.field_Public_Static_MainManager_0;

        /// <summary>Voice is an extra: when this fails, the rest of the mod and the game go on without it.</summary>
        public static void Install()
        {
            var harmony = new HarmonyLib.Harmony("PrivateServer.Voice");
            try
            {
                VoiceNative.Load(Path.Combine(Application.dataPath, "Plugins", "x86_64"));
                _encoder = new VoiceEncoder();
                _send = Send;
                VoicePatches.Apply(harmony);
                Installed = true;
                ModLog.Msg("Voice chat: goes through the private server; Vivox is not used.");
            }
            catch (Exception ex)
            {
                harmony.UnpatchSelf();
                ModLog.Error($"Voice chat is off, because it could not start: {ex}");
                return;
            }
            MicrophoneSetting.Install();
        }

        // ---- every frame ----

        public static void Update()
        {
            if (!Installed) return;
            float delta = Time.unscaledDeltaTime;
            if ((_slow += delta) >= SlowEvery)
            {
                _slow = 0;
                UpdateRoom();
            }
            if (_link == null) return;

            // Stay as far ahead as the slowest recent frame needs, plus the size of Unity's sound buffer.
            _frame = Math.Max(Math.Min(delta, 0.1f), _frame * 0.99f);
            int lead = Math.Min(2048 + (int)(_frame * 1.2f * VoiceFormat.Rate), 5 * VoiceFormat.Frame);
            long now = Environment.TickCount64;
            for (int i = 0; i < Talkers.Count; i++)
            {
                VoiceTalker talker = Talkers[i];
                for (int channel = 0; channel < 2; channel++)
                {
                    if (talker.Outlets[channel] is not { } outlet || !outlet.Update(now, lead, talker.Audible) || _toldHeard) continue;
                    _toldHeard = true;
                    ModLog.Msg($"Voice: playing the first sound of player {talker.Actor} ({ChannelName(channel)}).");
                }
            }
        }

        private static string ChannelName(int channel) => channel == 0 ? "nearby" : "walkie-talkie";

        // ---- twice per second ----

        private static void UpdateRoom()
        {
            while (Log.TryDequeue(out string line)) ModLog.Msg(line);

            Room room = PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode ? PhotonNetwork.CurrentRoom : null;
            if (room == null)
            {
                if (_room != IntPtr.Zero) LeaveRoom();
                return;
            }
            int actor = PhotonNetwork.LocalPlayer.ActorNumber;
            if (room.Pointer != _room || actor != _actor)
            {
                LeaveRoom();
                (_room, _actor, _asked, _nextAsk) = (room.Pointer, actor, 0, 0);
            }

            long now = Environment.TickCount64;
            if (_link == null)
            {
                Ask(now);
                return;
            }
            Attach();
            UpdateMicrophone(room.PlayerCount > 1, now);
        }

        /// <summary>
        /// Asks the server for a voice token. The message is for player 0, who doesn't exist: a server without voice sends
        /// it to nobody.
        /// </summary>
        private static void Ask(long now)
        {
            if (now < _nextAsk || _asked > AskTimes) return;
            if (_asked++ == AskTimes)
            {
                StopListening();
                ModLog.Msg("Voice: this server has no voice chat (it needs the version with voice).");
                return;
            }
            _nextAsk = now + AskEvery;
            if (_listeningTo == null)
            {
                _listener ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<EventData>>((Action<EventData>)Answer);
                _listeningTo = PhotonNetwork.NetworkingClient;
                _listeningTo.add_EventReceived(_listener);
            }
            var options = new RaiseEventOptions { TargetActors = new Il2CppStructArray<int>(new[] { 0 }) };
            var message = new Il2CppStructArray<byte>(new[] { Version });
            PhotonNetwork.RaiseEvent(EventCode, new Il2CppSystem.Object(message.Pointer), options, SendOptions.SendReliable);
        }

        /// <summary>Gets every Photon event, so it only listens while it waits for the answer.</summary>
        private static void Answer(EventData message)
        {
            if (message.Code != EventCode || _link != null) return;
            try
            {
                byte[] data = message.CustomData?.TryCast<Il2CppStructArray<byte>>();
                if (data is not { Length: 1 + 16 + VoiceSeal.KeySize } || data[0] != Version)
                {
                    ModLog.Error("Voice: the server's voice chat is a version this mod doesn't know.");
                    _asked = AskTimes + 1;
                    return;
                }
                _link = new VoiceLink(Core.Active.Host, Core.Active.Port, Core.Active.Relay.Port, data.AsSpan(1, 16).ToArray(), data.AsSpan(17).ToArray(), Heard, line => Log.Enqueue($"Voice: {line}."));
            }
            catch (Exception ex)
            {
                ModLog.Error($"Voice: could not read the server's answer: {ex}");
                _asked = AskTimes + 1;
            }
        }

        private static void StopListening()
        {
            _listeningTo?.remove_EventReceived(_listener);
            _listeningTo = null;
        }

        private static void LeaveRoom()
        {
            StopListening();
            StopMicrophone();
            _link?.Dispose();
            _link = null;
            // Players who aren't attached yet can already belong to the next room.
            for (int i = Talkers.Count - 1; i >= 0; i--)
                if (Talkers[i].Attached || !Talkers[i].Audio) Remove(Talkers[i]);
            _room = IntPtr.Zero;
            _toldHeard = _toldSpeak = false;
        }

        // ---- players ----

        public static VoiceTalker Find(PlayerAudio audio)
        {
            IntPtr pointer = audio.Pointer;
            for (int i = 0; i < Talkers.Count; i++)
                if (Talkers[i].Pointer == pointer) return Talkers[i];
            return null;
        }

        /// <summary>The player and channel of a stand-in participant; null for one that isn't ours.</summary>
        public static VoiceTalker Find(VivoxParticipant participant, out int channel)
        {
            IntPtr pointer = participant.Pointer;
            for (int i = 0; i < Talkers.Count; i++)
                if ((channel = Talkers[i].ChannelOf(pointer)) >= 0) return Talkers[i];
            channel = -1;
            return null;
        }

        public static VoiceTalker Add(PlayerAudio audio)
        {
            if (Find(audio) is { } known) return known;
            var talker = new VoiceTalker(audio);
            Talkers.Add(talker);
            return talker;
        }

        public static void Remove(VoiceTalker talker)
        {
            if (talker == null) return;
            Talkers.Remove(talker);
            for (int channel = 0; channel < 2; channel++)
            {
                if (talker.Outlets[channel] is not { } outlet) continue;
                Streams.TryRemove(Key(talker.Actor, channel), out _);
                if (outlet.Stream.Received > 0)
                    ModLog.Msg($"Voice: player {talker.Actor} ({ChannelName(channel)}): {outlet.Stream.Received} packets, {outlet.Stream.Lost} lost, {outlet.Stream.Late} too late.");
            }
            talker.Destroy();
            if (talker != _me) return;
            _me = null;
            _transmit = -1;
        }

        /// <summary>Gives new players their voice, once the game knows who they are.</summary>
        private static void Attach()
        {
            for (int i = Talkers.Count - 1; i >= 0; i--)
            {
                VoiceTalker talker = Talkers[i];
                if (talker.Attached) continue;
                if (!talker.Audio)
                {
                    Remove(talker);
                    continue;
                }
                PhotonView view = talker.Audio.player ? talker.Audio.player.photonView : null;
                if (!view || view.Owner is not { } owner || !Il2Cpp.Network.prop_Network_0) continue;
                if (Il2Cpp.Network.prop_Network_0.GetSpotPlayerFromPhotonPlayer(owner) is not { } spot) continue;

                talker.Attached = true; // also when it fails below: trying again every time would only fill the log
                talker.Actor = owner.ActorNumber;
                talker.Mine = view.IsMine;
                talker.Blocked = spot.playerIsBlocked;
                if (talker.Mine) _me = talker;
                try
                {
                    talker.Audio.SetupLocalParticipant(talker.AddParticipant(0));
                    if (!InMenu) talker.Audio.SetupGlobalParticipant(talker.AddParticipant(1));
                    if (!talker.Mine && talker.Audio.player.field_Public_Boolean_0) talker.Audio.ToggleMuteAllChannels(false); // dead
                    ModLog.Msg($"Voice: player {talker.Actor} is ready{(talker.Mine ? " (you)" : "")}{(InMenu ? " in the lobby" : "")}.");
                }
                catch (Exception ex)
                {
                    ModLog.Error($"Voice: could not set up player {talker.Actor}: {ex}");
                }
            }
        }

        /// <summary>The game asks Vivox for an object that plays a participant's voice; it gets ours.</summary>
        public static GameObject CreateOutlet(VoiceTalker talker, int channel, string name)
        {
            if (talker.Outlets[channel] is { } old) return old.GameObject;
            var outlet = new VoiceOutlet(name);
            talker.Outlets[channel] = outlet;
            talker.Participants[channel].ParticipantTapAudioSource = outlet.Source;
            talker.Participants[channel].m_ParticipantTapGameObject = outlet.GameObject;
            Streams[Key(talker.Actor, channel)] = outlet.Stream;
            return outlet.GameObject;
        }

        private static int Key(int actor, int channel) => actor * 2 + channel;

        /// <summary>How loud a participant is, on Vivox's scale. The game takes 0.4 off, and ghosts listen to the rest.</summary>
        public static double Energy(VoiceTalker talker, int channel)
        {
            float level = talker.Mine ? (_transmit == channel ? _myLevel : 0)
                : talker.Audible && talker.Outlets[channel] is { } outlet ? outlet.Stream.Level(Environment.TickCount64) : 0;
            return level < 0.002f ? 0 : Math.Min(1, 0.4 + level * 10); // playing alone, the game itself uses RMS x 10
        }

        // ---- muting: the same rules as the game's own method, without Vivox ----

        public static void ToggleMute(PlayerAudio audio, bool on, int channel)
        {
            if (channel == 1 && InMenu || !audio.player) return;
            VoiceTalker talker = Add(audio);
            PhotonView view = audio.player.photonView;
            if (!view || view.Owner is not { } owner || !Il2Cpp.Network.prop_Network_0 || PhotonNetwork.OfflineMode) return;
            if (on)
            {
                if (Il2Cpp.Network.prop_Network_0.GetSpotPlayerFromPhotonPlayer(owner) is not { } spot || spot.playerIsBlocked) return;
                // The living don't hear the dead.
                if (audio.player.field_Public_Boolean_0 && Il2Cpp.Network.prop_Network_0.field_Public_Player_0 is { } me
                    && !me.field_Public_Boolean_0 && !me.field_Public_Boolean_1) return;
            }

            if (!view.IsMine)
            {
                talker.Muted = !on;
                return;
            }
            _me = talker;
            _transmit = on ? channel : -1; // one channel at a time: nearby or walkie-talkie
            if (!on || _toldSpeak || _link == null) return;
            _toldSpeak = true;
            ModLog.Msg($"Voice: your microphone is on ({ChannelName(channel)}).");
        }

        public static void SetBlocked(int actor, bool blocked)
        {
            for (int i = 0; i < Talkers.Count; i++)
                if (Talkers[i].Attached && Talkers[i].Actor == actor) Talkers[i].Blocked = blocked;
        }

        // ---- microphone ----

        /// <summary>Listens only when someone can hear it, or when the game doesn't listen itself (ghosts react to your voice).</summary>
        private static void UpdateMicrophone(bool others, long now)
        {
            bool needed = _me is { Attached: true } && _me.Audio && (others || !_me.Audio.field_Private_Boolean_0);
            if (!needed)
            {
                StopMicrophone();
                return;
            }
            if (now < _nextDevice) return;
            _nextDevice = now + DeviceEvery;
            string device = MicrophoneSetting.Saved, game = MicrophoneSetting.Effective;
            if (string.IsNullOrEmpty(device)) device = game; // never chosen: the one the game uses
            if (game != _toldGame)
            {
                _toldGame = game;
                ModLog.Msg($"Voice: microphone in the settings: {device ?? "none"}; the game itself listens with: {game ?? "none"}.");
            }
            if (_capture != null) _capture.Use(device);
            else _capture = new VoiceCapture(device, Recorded, line => Log.Enqueue($"Voice: {line}."));
        }

        /// <summary>A microphone was chosen in the settings: use it at the next look, within half a second.</summary>
        public static void MicrophoneChosen() => _nextDevice = 0;

        private static void StopMicrophone()
        {
            _capture?.Dispose();
            _capture = null;
            _nextDevice = 0;
            _myLevel = 0;
        }

        /// <summary>Microphone thread.</summary>
        private static void Recorded(Span<short> frame)
        {
            lock (EncoderLock) // when the microphone restarts, the old thread may still be finishing
            {
                int channel = _transmit;
                if (channel != _sending)
                {
                    _encoder.Stop(_send);
                    _sending = channel;
                }
                if (channel < 0)
                {
                    _myLevel = 0;
                    return;
                }
                float level = VoiceEncoder.Level(frame);
                _myLevel = level;
                if (_link is { Connected: true }) _encoder.Add(frame, level, _send);
            }
        }

        /// <summary>Microphone thread.</summary>
        private static void Send(ReadOnlySpan<byte> sound)
        {
            if (_sending >= 0) _link?.Send(_sending, sound);
        }

        /// <summary>Voice thread.</summary>
        private static void Heard(int actor, int channel, ushort sequence, ReadOnlySpan<byte> sound)
        {
            if (Streams.TryGetValue(Key(actor, channel), out VoiceStream stream)) stream.Add(sequence, sound, Environment.TickCount64);
        }

        public static void Quit()
        {
            if (!Installed) return;
            _capture?.Dispose();
            _link?.Dispose();
        }
    }
}
