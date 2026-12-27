using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace MapMaker.Net
{
    /// <summary>
    /// The player's secret for the private server: who has it can replace and remove this player's maps there. Made once, by
    /// chance, and kept in a file. A copy is kept outside the game's folder, so that who installs the game again still owns their maps.
    /// </summary>
    public static class ServerKey
    {
        private const int Length = 32, MostBytes = 4096;
        private const string Note = "# Your secret key for your maps on the private server. Don't share this file: who has it can replace and remove your maps.";

        /// <returns>64 hex. When it can't be kept, one for this session only: maps put on the server with it can't be taken off later.</returns>
        /// <param name="spare">Where the copy is, or null for none.</param>
        public static string Load(string path, Action<string> warn, string spare = null)
        {
            string copy = null;
            try
            {
                if (spare != null && File.Exists(spare) && (copy = Read(spare)) == null && !File.Exists(path))
                    warn("The copy of the key for your maps on the private server is damaged, so there is a new one. Maps you put there before can't be replaced or removed any more.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                spare = null; // never write over what can't be read
                if (!File.Exists(path))
                {
                    // Not kept: the next time that copy can probably be read, and a new key would take its place for good.
                    warn($"The copy of the key for your maps on the private server can't be read now ({ex.GetType().Name}). Start the game again before you publish.");
                    return Convert.ToHexString(RandomNumberGenerator.GetBytes(Length));
                }
            }
            string key = LoadOwn(path, copy, warn, out bool kept);
            if (spare == null || !kept || key == copy) return key;
            try
            {
                if (File.Exists(spare)) File.Move(spare, $"{spare}.older-{DateTime.Now:yyyyMMdd-HHmmss-fff}"); // it may own other maps
                Write(spare, key);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) { warn($"No copy of the key for your maps on the private server could be made ({ex.GetType().Name})."); }
            return key;
        }

        private static string LoadOwn(string path, string copy, Action<string> warn, out bool saved)
        {
            string made = copy ?? Convert.ToHexString(RandomNumberGenerator.GetBytes(Length));
            saved = true;
            try
            {
                if (File.Exists(path))
                {
                    if (Read(path) is { } kept) return kept;
                    File.Move(path, $"{path}.damaged-{DateTime.Now:yyyyMMdd-HHmmss-fff}");
                    warn("The key for your maps on the private server was damaged, so " + (copy != null ? "its copy is used." : "there is a new one. Maps you put there before can't be replaced or removed any more."));
                }
                Write(path, made);
                return made;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                warn($"The key for your maps on the private server can't be read or saved ({ex.GetType().Name}), so " + (copy != null ? "its copy is used." : "this one is for this session only."));
                saved = false;
                return made;
            }
        }

        /// <summary>Beside it first, so that a crash never leaves half a key.</summary>
        private static void Write(string path, string key)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string half = $"{path}.{Guid.NewGuid():N}.new";
            try
            {
                File.WriteAllText(half, Note + Environment.NewLine + key + Environment.NewLine);
                File.Move(half, path);
            }
            catch { File.Delete(half); throw; }
        }

        private static string Read(string path) => new FileInfo(path).Length > MostBytes ? null
            : File.ReadAllLines(path).Select(l => l.Trim()).FirstOrDefault(l => l != "" && l[0] != '#') is { Length: 2 * Length } key && key.All(Uri.IsHexDigit) ? key.ToUpperInvariant() : null;
    }
}
