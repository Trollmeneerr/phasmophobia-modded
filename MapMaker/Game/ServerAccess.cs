using System;
using System.IO;
using System.Linq;
using System.Reflection;
using MapMaker.Net;
using MelonLoader;

namespace MapMaker.Game
{
    /// <summary>The server of the Private Server mod, for its maps.</summary>
    internal static class ServerAccess
    {
        private const int LookAgain = 5000; // ms
        private static readonly object Turn = new();
        private static volatile IMapServer _server;
        private static volatile bool _done;
        private static long _next;

        /// <summary>
        /// Null without a private server. The same one the whole session, as that mod also keeps its server until the game closes.
        /// Quick enough to ask every frame: as long as there is none it looks once in five seconds, as that mod may load after this one.
        /// </summary>
        public static IMapServer Current
        {
            get
            {
                if (_done || Environment.TickCount64 < System.Threading.Volatile.Read(ref _next)) return _server;
                lock (Turn)
                {
                    if (_done || Environment.TickCount64 < _next) return _server;
                    try { Look(); }
                    catch (Exception ex) { _done = true; Core.Fail("CHECK BAD maps can't be put on the private server: " + ex.GetType().Name); }
                    System.Threading.Volatile.Write(ref _next, Environment.TickCount64 + LookAgain);
                    return _server;
                }
            }
        }

        private static void Look()
        {
            MelonBase mod = MelonBase.RegisteredMelons.FirstOrDefault(m => m.Info.Name == "Private Server");
            if (mod == null) return;
            PropertyInfo active = mod.GetType().GetProperty("Active", BindingFlags.Public | BindingFlags.Static);
            if (active == null) { _done = true; return; } // GameAccess.Lobby tells the player
            if (active.GetValue(null) is not { } entry) return; // no server, or that mod is still starting
            string host = (string)entry.GetType().GetProperty("Host").GetValue(entry);
            int port = (int)entry.GetType().GetProperty("Port").GetValue(entry);
            string key = ServerKey.Load(Path.Combine(World.EditorWorld.Folder, "server-key.txt"), Core.Warn,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Phasmophobia Map Maker", "server-key.txt"));
            // Not there in a Private Server mod from before 0.9.2.
            string password = entry.GetType().GetProperty("Key")?.GetValue(entry) as string;
            var accepts = entry.GetType().GetMethod("Accepts", new[] { typeof(byte[]) })?.CreateDelegate(typeof(Func<byte[], bool>), entry) as Func<byte[], bool>;
            _server = new MapServer($"{host}:{port}", key, serverKey: password, accepts: accepts) { Trouble = kind => Core.Warn("The maps on the private server can't be reached: " + kind) };
            _done = true;
        }
    }
}
