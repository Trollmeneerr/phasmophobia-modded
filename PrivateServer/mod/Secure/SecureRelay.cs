using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace PrivateServer.Secure
{
    public enum RelayProblem { None, Offline, WrongPassword, TooManyTries, OtherServer, OldServer }

    /// <summary>
    /// The game can't encrypt its own connections. So it connects to this relay, on this PC only, which passes everything on
    /// through TLS. First the server's certificate is checked, and only then the password's key is sent (see the server's PortSharing.cs).
    /// </summary>
    public sealed class SecureRelay : IDisposable
    {
        private const byte Start = 0xFD, Version = 1;
        private const int BufferSize = 16 * 1024;
        private static readonly TimeSpan ConnectTime = TimeSpan.FromSeconds(10), NextAddress = TimeSpan.FromSeconds(3);

        private readonly string _host;
        private readonly int _port;
        private readonly byte[] _greeting;
        private readonly ServerTrust _trust;
        private readonly Action<RelayProblem, string> _say;
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private int _problem;

        /// <summary>The port on this PC that the game connects to.</summary>
        public int Port { get; }

        /// <summary>Why the last connection failed.</summary>
        public RelayProblem Problem => (RelayProblem)Volatile.Read(ref _problem);

        /// <param name="say">Called on any thread when the problem changes, with details for the log. Never holds the key.</param>
        public SecureRelay(string host, int port, byte[] key, ServerTrust trust, Action<RelayProblem, string> say)
        {
            (_host, _port, _trust, _say) = (host, port, trust, say);
            _greeting = new byte[2 + key.Length];
            (_greeting[0], _greeting[1]) = (Start, Version);
            key.CopyTo(_greeting, 2);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            Task.Run((Func<Task>)Listen);
        }

        public void Dispose() => _listener.Stop();

        private async Task Listen()
        {
            while (true)
            {
                Socket game;
                try { game = await _listener.AcceptSocketAsync().ConfigureAwait(false); }
                catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException) { return; }
                catch (SocketException)
                {
                    if (!_listener.Server.IsBound) return;
                    await Task.Delay(100).ConfigureAwait(false);
                    continue;
                }
                _ = Carry(game);
            }
        }

        private async Task Carry(Socket game)
        {
            await Task.Yield();
            using var local = new NetworkStream(game, true);
            try
            {
                game.NoDelay = true;
                using SslStream server = await Connect().ConfigureAwait(false);
                if (server == null) return;
                // When one side stops, the other has to stop too. What the server said last still arrives.
                Task up = local.CopyToAsync(server, BufferSize), down = server.CopyToAsync(local, BufferSize);
                await Task.WhenAny(up, down).ConfigureAwait(false);
                if (down.IsCompleted && game.Connected) game.Shutdown(SocketShutdown.Send);
                server.Dispose();
                local.Dispose();
                await Task.WhenAll(up, down).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Normal end of a connection; Connect has already told why the server didn't answer.
            }
        }

        /// <summary>Null when the server can't be used; <see cref="Problem"/> then says why.</summary>
        private async Task<SslStream> Connect()
        {
            using var limit = new CancellationTokenSource(ConnectTime);
            SslStream stream = null;
            bool refused = false;
            bool Check(object sender, X509Certificate certificate, X509Chain chain, SslPolicyErrors errors) =>
                !(refused = !_trust.Accepts(certificate?.GetRawCertData()));
            try
            {
                stream = new SslStream(await Reach(limit.Token).ConfigureAwait(false), false, Check);
                await stream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = _host, CertificateRevocationCheckMode = X509RevocationMode.NoCheck
                }, limit.Token).ConfigureAwait(false);
                await stream.WriteAsync(_greeting, limit.Token).ConfigureAwait(false);
                await stream.FlushAsync(limit.Token).ConfigureAwait(false);
                var answer = new byte[1];
                int size = await stream.ReadAsync(answer, limit.Token).ConfigureAwait(false);
                RelayProblem problem = size == 0 ? RelayProblem.OldServer : answer[0] switch
                {
                    1 => RelayProblem.None, 2 => RelayProblem.WrongPassword, 3 => RelayProblem.TooManyTries, _ => RelayProblem.OldServer
                };
                Tell(problem, "");
                if (problem == RelayProblem.None) return stream;
            }
            catch (Exception ex)
            {
                Tell(refused ? RelayProblem.OtherServer : RelayProblem.Offline, ex is OperationCanceledException ? "no answer in time" : ex.Message);
            }
            stream?.Dispose();
            return null;
        }

        /// <summary>An ordinary lookup, because the network guard only knows the addresses of those.</summary>
        private async Task<NetworkStream> Reach(CancellationToken stop)
        {
            IPAddress[] all = IPAddress.TryParse(_host, out IPAddress number) ? new[] { number }
                : (await Task.Run(() => Dns.GetHostAddresses(_host), stop).WaitAsync(stop).ConfigureAwait(false)).OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ToArray();
            for (int i = 0; i < all.Length; i++)
            {
                var socket = new Socket(all[i].AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                bool last = i == all.Length - 1;
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                if (!last) limit.CancelAfter(NextAddress);
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(all[i], _port), limit.Token).ConfigureAwait(false);
                    return new NetworkStream(socket, true);
                }
                catch (Exception ex)
                {
                    socket.Dispose();
                    if (last || stop.IsCancellationRequested || ex is not (SocketException or OperationCanceledException)) throw;
                }
            }
            throw new SocketException((int)SocketError.HostNotFound);
        }

        private void Tell(RelayProblem problem, string details)
        {
            if (Interlocked.Exchange(ref _problem, (int)problem) != (int)problem) _say(problem, details);
        }
    }
}
