using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MelonLoader;
using MelonLoader.Utils;
using PrivateServer.Secure;
using PrivateServer.Voice;
using UnityEngine;

[assembly: MelonInfo(typeof(PrivateServer.Core), "Private Server", PackVersion.Number, "TheFridge")]
[assembly: MelonGame("Kinetic Games", "Phasmophobia")]
[assembly: HarmonyDontPatchAll]

namespace PrivateServer
{
    /// <summary>The server of this session, fixed until the game closes.</summary>
    public sealed class ServerEntry
    {
        public string Host { get; init; }
        public int Port { get; init; }
        public string Name => $"{Host}:{Port}";

        /// <summary>The key of the password, in hex, for the header X-Server-Key. Map Maker reads this by its name.</summary>
        public string Key { get; init; }

        public ServerTrust Trust { get; init; }
        public SecureRelay Relay { get; init; }

        /// <summary>Whether this certificate is that of the server. Map Maker calls this by its name.</summary>
        public bool Accepts(byte[] certificate) => Trust.Accepts(certificate);
    }

    /// <summary>
    /// Plays on the private server in UserData/PrivateServer.json. The official servers can't be reached while this
    /// mod is installed; without a server every connection is blocked.
    /// </summary>
    public class Core : MelonMod
    {
        public const string ModId = "PrivateServer";
        private const int SaveBackups = 20;

        /// <summary>The saved settings; changes apply after a restart.</summary>
        public static Settings Settings { get; private set; }

        /// <summary>The server of this session, or null: then nothing is reachable.</summary>
        public static ServerEntry Active { get; private set; }

        /// <summary>Why the game is closing: shown to the player when a step below fails.</summary>
        private static string _step = "loading the mod";

        private bool _voice;

        /// <summary>
        /// Never lets the game continue when something fails. Start is a separate method, so a part of the game that
        /// is missing after an update also ends up in the catch here.
        /// </summary>
        public override void OnInitializeMelon()
        {
            try
            {
                Start();
            }
            catch (Exception ex)
            {
                Close(ex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Start()
        {
            ModLog.Start(LoggerInstance);
            _step = "reading the settings";
            Settings = Settings.Load();

            _step = "blocking the official servers";
            NetworkGuard.Install(Settings.Host == "" ? null : Settings.Host);
            if (Settings.Host != "") Active = Connect();
            _step = "making the separate save";
            SeparateSave.Prepare();
            _step = "sending the game to the private server";
            HarmonyInstance.PatchAll(Assembly.GetExecutingAssembly());
            if (Active != null) InstallVoice();
            BackUpSave();
            ServerSetting.Register();
            if (Active != null) ModLog.Msg($"Private server: {Active.Name}. Everything else is blocked.");
            else if (Settings.Problem != null) ModLog.Error($"{Settings.Problem}. Every connection is blocked. Set the server in Mod Manager > Settings > Server address, then restart.");
            else ModLog.Msg("No private server set, so every connection is blocked. Set one in Mod Manager > Settings > Server address, then restart.");
        }

        private static ServerEntry Connect()
        {
            Settings settings = Settings;
            string address = settings.Address;
            byte[] key = Invite.KeyOf(settings.Password);
            var trust = new ServerTrust(settings.Code, code => settings.Remember(address, code));
            return new ServerEntry
            {
                Host = settings.Host, Port = settings.Port, Key = Convert.ToHexString(key), Trust = trust,
                Relay = new SecureRelay(settings.Host, settings.Port, key, trust, (problem, details) =>
                {
                    // On a thread of the relay.
                    if (problem == RelayProblem.None) ModLog.Msg("Connected to the private server through TLS.");
                    else ModLog.Error($"{ServerSetting.Explain(problem)}{(details == "" ? "" : $" ({details})")}");
                })
            };
        }

        /// <summary>Voice is an extra: without it, the game goes on. A separate method, so a missing part of the game ends up here.</summary>
        private void InstallVoice()
        {
            try
            {
                StartVoice();
            }
            catch (Exception ex)
            {
                ModLog.Error($"Voice chat is off, because it could not load: {ex}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void StartVoice()
        {
            VoiceChat.Install();
            _voice = VoiceChat.Installed;
        }

        /// <summary>Never falls back to the official servers: the game closes, also when showing the message fails.</summary>
        private void Close(Exception ex)
        {
            try
            {
                ModLog.Error($"Private server mode failed while {_step}, closing the game: {ex}");
                MessageBoxW(IntPtr.Zero, $"Private server mode failed while {_step}, so the game will close. This keeps you off the official servers.\n\n" +
                                         ex.Message + "\n\nWhat to do: if the game was just updated, the mods need an update too. Otherwise " +
                                         "start it again, and if it keeps happening send MelonLoader\\Latest.log to the person who made your mods.\n\n" +
                                         "To play without mods, start Phasmophobia the normal way.", "Private Server", 0x10);
            }
            finally
            {
                try { Process.GetCurrentProcess().Kill(); }
                finally { Environment.FailFast("Private server mode could not start"); }
            }
        }

        public override void OnSceneWasInitialized(int buildIndex, string sceneName)
        {
            if (sceneName == "Main_Menu") MenuTitle.Apply();
        }

        public override void OnUpdate()
        {
            NetworkGuard.FlushLog();
            if (_voice) VoiceChat.Update();
        }

        public override void OnApplicationQuit()
        {
            NetworkGuard.FlushLog(true);
            if (_voice) VoiceChat.Quit();
        }

        /// <summary>Keeps a copy of the save from before each session. The game can go on without one.</summary>
        private void BackUpSave()
        {
            try
            {
                string root = Path.Combine(MelonEnvironment.UserDataDirectory, "PrivateServerSaveBackups");
                string target = Path.Combine(root, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
                Directory.CreateDirectory(target);
                foreach (string file in Directory.GetFiles(Application.persistentDataPath, "SaveFile*"))
                    File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
                foreach (string old in Directory.GetDirectories(root).OrderByDescending(d => d, StringComparer.Ordinal).Skip(SaveBackups))
                    Directory.Delete(old, true);
            }
            catch (Exception ex)
            {
                ModLog.Error($"Could not back up the modded save, so this session has no copy to go back to: {ex.Message}");
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr window, string text, string caption, uint type);
    }
}
