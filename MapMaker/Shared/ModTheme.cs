using System;
using System.IO;

namespace ModShared
{
    /// <summary>
    /// The one choice of colours for the launcher, the map editor and the other mods: a word in UserData/Theme.txt. The launcher
    /// has the same names in its own code. Everyone who never chose gets Phasmophobia.
    /// </summary>
    internal static class ModTheme
    {
        public static readonly string[] Ids = { "phasmophobia", "blender", "blue" }, Names = { "Phasmophobia", "Blender", "Blue" };
        private const long ReadAgainMs = 1000;
        private static string _path, _id = Ids[0];
        private static DateTime _written;
        private static long _next;

        /// <summary>The colours of small messages on the screen, 0xRRGGBB: behind, edge, and text.</summary>
        public static (int Back, int Edge, int Text) Message => Id switch
        {
            "blender" => (0x303030, 0x545454, 0xFFFFFF),
            "blue" => (0x0B0D12, 0x2563EB, 0xFAFAFA),
            _ => (0x181A1A, 0xF6B610, 0xE3FBFF)
        };

        /// <summary>First thing, with the game's UserData folder.</summary>
        public static void Start(string userData)
        {
            _path = Path.Combine(userData, "Theme.txt");
            _next = 0;
            _written = default;
            _id = Ids[0];
        }

        /// <summary>The choice now. May be asked every frame: it looks at the file at most once per second, and only reads it when it changed.</summary>
        public static string Id
        {
            get
            {
                if (_path == null || Environment.TickCount64 < _next) return _id;
                _next = Environment.TickCount64 + ReadAgainMs;
                try
                {
                    DateTime written = File.GetLastWriteTimeUtc(_path); // a fixed old date without the file
                    if (written == _written) return _id;
                    _written = written;
                    string id = File.Exists(_path) && new FileInfo(_path).Length < 100 ? File.ReadAllText(_path).Trim().ToLowerInvariant() : "";
                    _id = Array.IndexOf(Ids, id) >= 0 ? id : Ids[0];
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // the next look is a second later
                return _id;
            }
        }

        /// <summary>Saves the choice for everything. Throws when it can't be saved; then it still counts until the game stops.</summary>
        public static void Set(string id)
        {
            if (Array.IndexOf(Ids, id) < 0) throw new ArgumentException("There is no such theme");
            _id = id;
            if (_path == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            File.WriteAllText(_path, id);
            _written = File.GetLastWriteTimeUtc(_path);
        }
    }
}
