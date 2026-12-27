using System;
using System.Linq;
using System.Reflection;
using MelonLoader;

namespace OfflineBypass
{
    /// <summary>The Private Server mod. It has its own block, and two of them can't be in one game.</summary>
    internal static class ServerMod
    {
        /// <summary>Null when it isn't installed or can't be loaded. All mods are loaded before the first one starts.</summary>
        public static Assembly Assembly() => MelonAssembly.LoadedAssemblies
            .FirstOrDefault(a => a.LoadedMelons.Count > 0 && a.Assembly.GetName().Name == "PrivateServer")?.Assembly;

        /// <summary>Whether its block is in place.</summary>
        public static bool Blocks() => Assembly()?.GetType("PrivateServer.NetworkGuard")
            ?.GetField("_ready", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) is true;
    }
}
