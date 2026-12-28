using System;
using System.Linq;
using System.Security.Cryptography;
using MapMaker.Data;

namespace MapMaker.Net
{
    /// <summary>Which pictures a server has of a map: the start of the SHA-256 of each one, or null where there is none.</summary>
    public sealed record MapPictures(string Cover = null, string Loading = null, string Support = null)
    {
        private const int TagLength = 16;
        public const int MostBytes = 3 * 512 * 1024, MostSide = 2048;

        public string this[MapPhoto kind] => kind switch { MapPhoto.Cover => Cover, MapPhoto.Loading => Loading, _ => Support };

        public static string TagOf(byte[] jpg) => Convert.ToHexString(SHA256.HashData(jpg))[..TagLength];

        /// <returns>In capitals; null when it isn't one. Only what passes here gets near a file name.</returns>
        public static string Tag(string text) => text?.Length == TagLength && text.All(Uri.IsHexDigit) ? text.ToUpperInvariant() : null;

        /// <summary>A JPEG with sizes that a server takes and that are safe to show. Looks only at how the file is built.</summary>
        public static bool IsFine(byte[] file)
        {
            if (file == null || file.Length is < 20 or > MostBytes || file[0] != 0xFF || file[1] != 0xD8 || file[^2] != 0xFF || file[^1] != 0xD9) return false;
            bool sized = false;
            for (int at = 2; at + 4 <= file.Length;)
            {
                if (file[at] != 0xFF) return false;
                int kind = file[at + 1];
                if (kind == 0xFF) { at++; continue; } // filling
                if (kind is < 0xC0 or >= 0xD0 and <= 0xD9) return false; // none of these comes before the picture itself
                int length = file[at + 2] << 8 | file[at + 3];
                if (length < 2 || at + 2 + length > file.Length) return false;
                if (kind == 0xDA) return sized;
                if (kind <= 0xCF && kind is not (0xC4 or 0xC8 or 0xCC))
                {
                    if (sized || length < 11) return false;
                    int height = file[at + 5] << 8 | file[at + 6], width = file[at + 7] << 8 | file[at + 8];
                    if (width is 0 or > MostSide || height is 0 or > MostSide || file[at + 9] is not (1 or 3)) return false;
                    sized = true;
                }
                at += 2 + length;
            }
            return false;
        }
    }
}
