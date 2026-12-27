using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PrivateServer.Secure
{
    /// <summary>
    /// What a server gives its players: address:port#password.code. The code is made from the server's certificate, so a fake
    /// server is noticed. Only the address, or the address and the password, also works. The launcher has the same rules (ModFiles.cs).
    /// </summary>
    public static class Invite
    {
        private const string Letters = "abcdefghijkmnpqrstuvwxyz23456789"; // as in the server's Access.cs
        private const int CodeLength = 20;
        private static readonly Regex Secret = new("^([A-Za-z0-9_-]{8,64})?(?:\\.([a-km-np-z2-9]{20}))?$");

        /// <summary>Splits an invite. Password and code are "" when they aren't in it. Returns what is wrong with it, or null.</summary>
        public static string Read(string text, out string address, out string password, out string code)
        {
            text = (text ?? "").Trim();
            int split = text.IndexOf('#');
            address = (split < 0 ? text : text[..split]).Trim();
            password = code = "";
            if (split < 0) return null;
            Match secret = Secret.Match(text[(split + 1)..].Trim());
            if (!secret.Success) return "the part after the # isn't right; copy the whole invite again";
            if (address == "") return "the address is missing; copy the whole invite again";
            (password, code) = (secret.Groups[1].Value, secret.Groups[2].Value);
            return null;
        }

        /// <summary>What the server knows the password by.</summary>
        public static byte[] KeyOf(string password)
        {
            if (string.IsNullOrEmpty(password)) return new byte[32];
            using var sha = SHA256.Create();
            return sha.ComputeHash(Encoding.UTF8.GetBytes("phasmo-server-password:" + password));
        }

        /// <summary>The first 100 bits of the certificate's SHA-256.</summary>
        public static string CodeOf(byte[] certificate)
        {
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(certificate);
            var code = new char[CodeLength];
            for (int i = 0; i < CodeLength; i++)
            {
                int value = 0;
                for (int bit = i * 5; bit < i * 5 + 5; bit++) value = value << 1 | hash[bit / 8] >> 7 - bit % 8 & 1;
                code[i] = Letters[value];
            }
            return new string(code);
        }
    }
}
