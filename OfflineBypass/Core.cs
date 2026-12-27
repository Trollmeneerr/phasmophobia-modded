using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MelonLoader;

[assembly: MelonInfo(typeof(OfflineBypass.Core), "Offline Bypass", PackVersion.Number, "TheFridge")]
[assembly: MelonGame("Kinetic Games", "Phasmophobia")]
[assembly: MelonPriority(-10000)] // before the other mods
[assembly: HarmonyDontPatchAll]

namespace OfflineBypass
{
    /// <summary>
    /// Lets the game run with MelonLoader. With the Private Server mod, that mod decides what can be reached: only the
    /// player's own server. Without it this mod keeps the game offline: only this PC can be reached. When neither block
    /// works, the game closes. Nothing is logged, except why the game had to close.
    /// </summary>
    public sealed class Core : MelonMod
    {
        private bool _ready, _offline;

        /// <summary>Never lets the game continue when something fails: it could then still reach the internet.</summary>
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
            if (GameVersion.Changed()) throw new InvalidOperationException(GameVersion.Text);
            _offline = ServerMod.Assembly() == null;
            if (_offline) NetworkGuard.Install();
            LoaderChecks.Install(HarmonyInstance);
            _ready = true;
        }

        /// <summary>All mods have started now, so one of the two blocks must be there.</summary>
        public override void OnLateInitializeMelon()
        {
            if (_offline || ServerMod.Blocks()) return;
            Close(new InvalidOperationException("The Private Server mod did not start, so nothing keeps the game away from the official servers."));
        }

        public override void OnUpdate()
        {
            if (_ready) LoaderChecks.Clear();
        }

        private static void Close(Exception ex)
        {
            try
            {
                ModLog.Error($"Offline Bypass could not start, closing the game: {ex}");
                MessageBoxW(IntPtr.Zero, "Offline Bypass could not start, so the game will close.\n\n" + ex.Message +
                                         "\n\nTo play without mods, use \"Play without mods\" in the launcher.", "Offline Bypass", 0x10);
            }
            finally
            {
                try { Process.GetCurrentProcess().Kill(); }
                finally { Environment.FailFast("Offline Bypass could not start"); }
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBoxW(IntPtr window, string text, string caption, uint type);
    }
}
