using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace PrivateServer.Voice
{
    /// <summary>
    /// The voice connection to the private server for one room: UDP, or TCP through the secure relay when UDP doesn't get through. It has its own
    /// thread, so a slow frame in the game never delays a packet. Every packet is encrypted. The
    /// packets are described in the server's VoiceRelay.cs.
    /// </summary>
    public sealed class VoiceLink : IDisposable
    {
        public delegate void Heard(int actor, int channel, ushort sequence, ReadOnlySpan<byte> sound);

        private const byte FirstTcpByte = 0xFC;
        private const int TokenSize = 16, StampSize = 4, LengthHead = 2;
        private const int VoiceHead = 3, RelayHead = 7; // of the secret part: channel, sequence and, from the server, the player
        private const int HelloSize = 1 + TokenSize + StampSize + VoiceSeal.Extra, MaxPacket = 1 + RelayHead + VoiceFormat.MaxSound + VoiceSeal.Extra;
        private const int HelloEvery = 5000, HelloRetry = 300, UdpTries = 7, SilentAfter = 16000, RetryAfter = 5000;

        private readonly string _host;
        private readonly int _port, _relayPort;
        private readonly VoiceSeal _seal;
        private readonly Heard _heard;
        private readonly Action<string> _say;
        private readonly bool _udpAllowed;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly ManualResetEventSlim _stop = new();
        private readonly byte[] _hello = new byte[LengthHead + HelloSize];
        private readonly byte[] _out = new byte[LengthHead + 1 + VoiceHead + VoiceFormat.MaxSound + VoiceSeal.Extra];
        private readonly byte[] _plain = new byte[VoiceHead + VoiceFormat.MaxSound];
        private readonly object _sending = new();
        private Socket _socket;
        private bool _tcp, _known;
        private long _lastReply, _nextHello;
        private volatile bool _connected;
        private ushort _sequence;

        /// <summary>True while the server answers.</summary>
        public bool Connected => _connected;

        /// <summary>Round trip of the last hello, in milliseconds.</summary>
        public int RoundTrip { get; private set; }

        /// <param name="token">16 bytes from the server, only good for this player in this room.</param>
        /// <param name="key">32 bytes from the server, only for this player's voice in this room.</param>
        /// <param name="relayPort">The secure relay on this PC, for TCP.</param>
        /// <param name="heard">Called on the voice thread for every packet of another player.</param>
        /// <param name="say">Called on the voice thread when the connection changes.</param>
        public VoiceLink(string host, int port, int relayPort, byte[] token, byte[] key, Heard heard, Action<string> say, bool udpAllowed = true)
        {
            (_host, _port, _relayPort, _heard, _say, _udpAllowed) = (host, port, relayPort, heard, say, udpAllowed);
            _seal = new VoiceSeal(key);
            BinaryPrimitives.WriteUInt16LittleEndian(_hello, HelloSize);
            _hello[LengthHead] = VoiceSeal.Hello;
            token.AsSpan(0, TokenSize).CopyTo(_hello.AsSpan(LengthHead + 1));
            new Thread(Run) { IsBackground = true, Name = "Voice connection" }.Start();
        }

        /// <summary>Sends one frame on a channel (0 nearby, 1 walkie-talkie); an empty one means the end. One thread at a time.</summary>
        public void Send(int channel, ReadOnlySpan<byte> sound)
        {
            if (!_connected || sound.Length > VoiceFormat.MaxSound) return;
            lock (_sending)
            {
                if (_socket == null) return;
                _plain[0] = (byte)channel;
                BinaryPrimitives.WriteUInt16LittleEndian(_plain.AsSpan(1), _sequence++);
                sound.CopyTo(_plain.AsSpan(VoiceHead));
                int size = 1 + VoiceHead + sound.Length + VoiceSeal.Extra;
                BinaryPrimitives.WriteUInt16LittleEndian(_out, (ushort)size);
                _out[LengthHead] = VoiceSeal.Voice;
                _seal.Close(_out.AsSpan(LengthHead, size), 1, _plain.AsSpan(0, VoiceHead + sound.Length));
                Transmit(_out.AsSpan(0, LengthHead + size));
            }
        }

        private void Transmit(ReadOnlySpan<byte> withLength)
        {
            try
            {
                Socket socket = _socket;
                if (socket == null) return;
                if (!_tcp) socket.Send(withLength[LengthHead..]);
                else if (socket.Poll(0, SelectMode.SelectWrite)) socket.Send(withLength); // a full connection drops sound instead of waiting
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                // The voice thread notices that the server stopped answering.
            }
        }

        private void SayHello(long now)
        {
            _nextHello = now + (_connected ? HelloEvery : HelloRetry);
            lock (_sending)
            {
                Span<byte> stamp = stackalloc byte[StampSize];
                BinaryPrimitives.WriteUInt32LittleEndian(stamp, (uint)now);
                _seal.Close(_hello.AsSpan(LengthHead), 1 + TokenSize, stamp);
                Transmit(_hello);
            }
        }

        private void Run()
        {
            bool told = false;
            while (!_stop.IsSet)
            {
                try
                {
                    if (_udpAllowed) Use(false);
                    if (!_stop.IsSet) Use(true);
                    if (!told && !_known && !_stop.IsSet)
                    {
                        _say("the server doesn't answer over UDP or TCP, trying again");
                        told = true;
                    }
                }
                catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
                {
                    if (!told && !_stop.IsSet) _say($"no voice connection ({ex.Message}), trying again");
                    told = true;
                }
                catch (Exception ex)
                {
                    _say($"voice connection stopped: {ex}");
                    return;
                }
                _stop.Wait(RetryAfter);
            }
        }

        /// <summary>Connects and stays until the server stops answering.</summary>
        private void Use(bool tcp)
        {
            Socket socket = null;
            try
            {
                if (tcp)
                {
                    socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true, SendTimeout = 1000 };
                    socket.Connect(IPAddress.Loopback, _relayPort);
                    socket.Send(stackalloc byte[] { FirstTcpByte });
                }
                else
                {
                    IPAddress[] addresses = IPAddress.TryParse(_host, out IPAddress number) ? new[] { number } : Dns.GetHostAddresses(_host);
                    socket = new Socket(addresses[0].AddressFamily, SocketType.Dgram, ProtocolType.Udp);
                    // Windows otherwise reports an unreachable port as an error on this socket.
                    if (OperatingSystem.IsWindows()) socket.IOControl(unchecked((int)0x9800000C), new byte[4], null);
                    socket.Connect(addresses[0], _port);
                }
                lock (_sending) (_socket, _tcp) = (socket, tcp);
                if (!_stop.IsSet) Listen(socket, tcp);
            }
            finally
            {
                bool was = _connected;
                _connected = false;
                lock (_sending) _socket = null;
                socket?.Dispose();
                if (was && !_stop.IsSet) _say("voice connection lost, connecting again");
            }
        }

        private void Listen(Socket socket, bool tcp)
        {
            var buffer = new byte[4096];
            int have = 0, tries = 0;
            _lastReply = _clock.ElapsedMilliseconds;
            _nextHello = 0;
            while (!_stop.IsSet)
            {
                long now = _clock.ElapsedMilliseconds;
                if (now >= _nextHello)
                {
                    if (!_connected && tries++ >= UdpTries) return;
                    SayHello(now);
                }
                if (_connected && now - _lastReply > SilentAfter) return;
                if (!socket.Poll((int)Math.Clamp(_nextHello - now, 1, 250) * 1000, SelectMode.SelectRead)) continue;

                int size = socket.Receive(buffer.AsSpan(have));
                if (!tcp)
                {
                    Take(buffer.AsSpan(0, size), "UDP");
                    continue;
                }
                if (size == 0) return;
                have += size;
                int at = 0;
                while (have - at >= LengthHead)
                {
                    int length = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(at));
                    if (length > MaxPacket) return;
                    if (have - at < LengthHead + length) break;
                    Take(buffer.AsSpan(at + LengthHead, length), "TCP");
                    at += LengthHead + length;
                }
                Buffer.BlockCopy(buffer, at, buffer, 0, have -= at);
            }
        }

        private void Take(ReadOnlySpan<byte> packet, string way)
        {
            Span<byte> secret = stackalloc byte[RelayHead + VoiceFormat.MaxSound];
            int size = packet.Length - 1 - VoiceSeal.Extra;
            if (size < StampSize || size > secret.Length || packet[0] is not (VoiceSeal.HelloReply or VoiceSeal.Relayed)) return;
            secret = secret[..size];
            if (!_seal.Open(packet, 1, secret)) return; // changed on the way, or here before
            if (packet[0] == VoiceSeal.HelloReply)
            {
                if (size != StampSize) return;
                _lastReply = _clock.ElapsedMilliseconds;
                RoundTrip = (int)((uint)_lastReply - BinaryPrimitives.ReadUInt32LittleEndian(secret));
                if (_connected) return;
                _connected = true;
                _nextHello = _lastReply + HelloEvery;
                _say($"voice {(_known ? "is back" : "connected")} over {way}, {RoundTrip} ms to the server and back");
                _known = true;
            }
            else if (size >= RelayHead && secret[0] <= 1)
            {
                _heard(BinaryPrimitives.ReadInt32LittleEndian(secret[3..]), secret[0], BinaryPrimitives.ReadUInt16LittleEndian(secret[1..]), secret[RelayHead..]);
            }
        }

        public void Dispose()
        {
            _stop.Set(); // the thread closes the connection within a quarter of a second
            _connected = false;
        }
    }
}
