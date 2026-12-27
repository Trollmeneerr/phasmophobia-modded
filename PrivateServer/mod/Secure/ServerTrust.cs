using System;

namespace PrivateServer.Secure
{
    /// <summary>
    /// Whether a certificate is that of the chosen server. Without a code from an invite, the first server that answers is
    /// remembered. Used from many threads.
    /// </summary>
    public sealed class ServerTrust
    {
        private readonly object _turn = new();
        private readonly Action<string> _remember;
        private string _code;

        /// <param name="code">The code of the server, or "" when it isn't known yet.</param>
        /// <param name="remember">Saves the code of the first connection.</param>
        public ServerTrust(string code, Action<string> remember) => (_code, _remember) = (code ?? "", remember);

        /// <summary>True after another server than the known one answered.</summary>
        public bool Refused { get; private set; }

        public bool Accepts(byte[] certificate)
        {
            if (certificate == null || certificate.Length == 0) return false;
            string code = Invite.CodeOf(certificate);
            lock (_turn)
            {
                if (_code == "")
                {
                    _code = code;
                    _remember(code);
                }
                Refused = code != _code;
                return !Refused;
            }
        }

        /// <summary>The player says that the server is right: the next connection is remembered.</summary>
        public void Forget()
        {
            lock (_turn) (_code, Refused) = ("", false);
        }
    }
}
