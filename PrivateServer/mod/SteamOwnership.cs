using System;
using System.Runtime.InteropServices;

namespace PrivateServer
{
    /// <summary>Private servers are for people who own the game: asks the running Steam client.</summary>
    public static class SteamOwnership
    {
        private const uint Phasmophobia = 739630;
        private static bool _confirmed;

        /// <summary>True when Steam was asked and did not confirm it.</summary>
        public static bool Refused { get; private set; }

        public static bool IsConfirmed()
        {
            if (_confirmed) return true;
            Refused = true; // until Steam says yes
            try
            {
                IntPtr apps = SteamAPI_SteamApps_v008();
                IntPtr utils = SteamAPI_SteamUtils_v010();
                _confirmed = apps != IntPtr.Zero && utils != IntPtr.Zero
                             && SteamAPI_ISteamUtils_GetAppID(utils) == Phasmophobia
                             && SteamAPI_ISteamApps_BIsSubscribedApp(apps, Phasmophobia);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                ModLog.Error($"Steam check failed: {ex.Message}");
            }
            Refused = !_confirmed;
            return _confirmed;
        }

        [DllImport("steam_api64")]
        private static extern IntPtr SteamAPI_SteamApps_v008();

        [DllImport("steam_api64")]
        private static extern IntPtr SteamAPI_SteamUtils_v010();

        [DllImport("steam_api64")]
        private static extern uint SteamAPI_ISteamUtils_GetAppID(IntPtr self);

        [DllImport("steam_api64")]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool SteamAPI_ISteamApps_BIsSubscribedApp(IntPtr self, uint app);
    }
}
