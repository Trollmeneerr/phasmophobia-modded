extern alias interop; // UnityEngine.CoreModule has a type with the same name

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Runtime.InteropServices;
using MelonLoader.NativeUtils;
using NativeCallback = interop::System.Runtime.InteropServices.UnmanagedCallersOnlyAttribute;
using NativeLibrary = System.Runtime.InteropServices.NativeLibrary;

namespace PrivateServer
{
    /// <summary>
    /// Allow-list firewall inside the game process. Hooks Windows' socket functions, so it covers everything the
    /// game loads: Unity, Photon, Vivox, analytics. Only this PC, the private server and hosts other mods allow are reachable.
    /// The hooks run on any thread, so they never touch game objects and only queue their log lines.
    /// </summary>
    public static unsafe class NetworkGuard
    {
        private const int HostNotFound = 11001, AccessDenied = 10013, SocketError = -1;
        private const int AddrInfoNext = 40, AddrInfoExNext = 64;

        private static readonly ConcurrentDictionary<string, byte> Hosts = new(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<IPAddress, byte> Addresses = new();
        private static readonly ConcurrentDictionary<string, byte> Reported = new();
        private static readonly ConcurrentQueue<string> Log = new(), Blocked = new();
        private static readonly ConcurrentDictionary<string, byte> NotFound = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<NativeHook<Action>> Installed = new(); // keeps the hooks alive
        private static readonly Guid SendMsgId = new("a441e712-754f-43ca-84a7-0dee44cf606d");
        private const uint GetExtensionFunction = 0xC8000006, GetExtensionTable = 0xC8000024;
        private const int SummarySeconds = 5, OperationNotSupported = 10045;

        /// <summary>False while the hooks are being installed, and for good when one fails: then they block everything.</summary>
        private static volatile bool _ready; // Offline Bypass looks at this by its name
        private static long _nextSummary;
        private static bool _explained;

        private static delegate* unmanaged<byte*, byte*, IntPtr, IntPtr*, int> _getAddrInfo;
        private static delegate* unmanaged<char*, char*, IntPtr, IntPtr*, int> _getAddrInfoW;
        private static delegate* unmanaged<char*, char*, uint, IntPtr, IntPtr, IntPtr*, IntPtr, IntPtr, IntPtr, IntPtr, int> _getAddrInfoExW;
        private static delegate* unmanaged<byte*, byte*, uint, IntPtr, IntPtr, IntPtr*, IntPtr, IntPtr, IntPtr, IntPtr, int> _getAddrInfoExA;
        private static delegate* unmanaged<byte*, IntPtr> _getHostByName;
        private static delegate* unmanaged<IntPtr, byte*, int, int> _connect;
        private static delegate* unmanaged<IntPtr, byte*, int, IntPtr, IntPtr, IntPtr, IntPtr, int> _wsaConnect;
        private static delegate* unmanaged<IntPtr, byte*, int, IntPtr, uint, IntPtr, IntPtr, int> _connectEx;
        private static delegate* unmanaged<IntPtr, byte*, int, int, byte*, int, int> _sendTo;
        private static delegate* unmanaged<IntPtr, IntPtr, uint, IntPtr, uint, byte*, int, IntPtr, IntPtr, int> _wsaSendTo;
        private static delegate* unmanaged<IntPtr, IntPtr*, uint, IntPtr, IntPtr, IntPtr, int> _wsaSendMsg;
        private static delegate* unmanaged<IntPtr, uint, Guid*, uint, IntPtr, uint, IntPtr, IntPtr, IntPtr, int> _wsaIoctl;

        /// <summary>
        /// Throws if any hook can't be installed. The caller must not let the game continue in that case.
        /// Without a server host only this PC and hosts other mods allow are reachable.
        /// </summary>
        public static void Install(string serverHost)
        {
            foreach (string host in new[] { "localhost", Environment.MachineName }) Hosts[host] = 0;
            Allow(serverHost);

            IntPtr ws2 = NativeLibrary.Load("ws2_32.dll");
            IntPtr connectEx = FindConnectEx();
            _getAddrInfo = (delegate* unmanaged<byte*, byte*, IntPtr, IntPtr*, int>)Hook(Export(ws2, "getaddrinfo"), (IntPtr)(delegate* unmanaged<byte*, byte*, IntPtr, IntPtr*, int>)&GetAddrInfo);
            _getAddrInfoW = (delegate* unmanaged<char*, char*, IntPtr, IntPtr*, int>)Hook(Export(ws2, "GetAddrInfoW"), (IntPtr)(delegate* unmanaged<char*, char*, IntPtr, IntPtr*, int>)&GetAddrInfoW);
            _getAddrInfoExW = (delegate* unmanaged<char*, char*, uint, IntPtr, IntPtr, IntPtr*, IntPtr, IntPtr, IntPtr, IntPtr, int>)Hook(Export(ws2, "GetAddrInfoExW"), (IntPtr)(delegate* unmanaged<char*, char*, uint, IntPtr, IntPtr, IntPtr*, IntPtr, IntPtr, IntPtr, IntPtr, int>)&GetAddrInfoExW);
            _getHostByName = (delegate* unmanaged<byte*, IntPtr>)Hook(Export(ws2, "gethostbyname"), (IntPtr)(delegate* unmanaged<byte*, IntPtr>)&GetHostByName);
            _connect = (delegate* unmanaged<IntPtr, byte*, int, int>)Hook(Export(ws2, "connect"), (IntPtr)(delegate* unmanaged<IntPtr, byte*, int, int>)&Connect);
            _wsaConnect = (delegate* unmanaged<IntPtr, byte*, int, IntPtr, IntPtr, IntPtr, IntPtr, int>)Hook(Export(ws2, "WSAConnect"), (IntPtr)(delegate* unmanaged<IntPtr, byte*, int, IntPtr, IntPtr, IntPtr, IntPtr, int>)&WsaConnect);
            _connectEx = (delegate* unmanaged<IntPtr, byte*, int, IntPtr, uint, IntPtr, IntPtr, int>)Hook(connectEx, (IntPtr)(delegate* unmanaged<IntPtr, byte*, int, IntPtr, uint, IntPtr, IntPtr, int>)&ConnectEx);
            _sendTo = (delegate* unmanaged<IntPtr, byte*, int, int, byte*, int, int>)Hook(Export(ws2, "sendto"), (IntPtr)(delegate* unmanaged<IntPtr, byte*, int, int, byte*, int, int>)&SendTo);
            _wsaSendTo = (delegate* unmanaged<IntPtr, IntPtr, uint, IntPtr, uint, byte*, int, IntPtr, IntPtr, int>)Hook(Export(ws2, "WSASendTo"), (IntPtr)(delegate* unmanaged<IntPtr, IntPtr, uint, IntPtr, uint, byte*, int, IntPtr, IntPtr, int>)&WsaSendTo);
            _wsaSendMsg = (delegate* unmanaged<IntPtr, IntPtr*, uint, IntPtr, IntPtr, IntPtr, int>)Hook(Export(ws2, "WSASendMsg"), (IntPtr)(delegate* unmanaged<IntPtr, IntPtr*, uint, IntPtr, IntPtr, IntPtr, int>)&WsaSendMsg);
            _getAddrInfoExA = (delegate* unmanaged<byte*, byte*, uint, IntPtr, IntPtr, IntPtr*, IntPtr, IntPtr, IntPtr, IntPtr, int>)Hook(Export(ws2, "GetAddrInfoExA"), (IntPtr)(delegate* unmanaged<byte*, byte*, uint, IntPtr, IntPtr, IntPtr*, IntPtr, IntPtr, IntPtr, IntPtr, int>)&GetAddrInfoExA);
            _wsaIoctl = (delegate* unmanaged<IntPtr, uint, Guid*, uint, IntPtr, uint, IntPtr, IntPtr, IntPtr, int>)Hook(Export(ws2, "WSAIoctl"), (IntPtr)(delegate* unmanaged<IntPtr, uint, Guid*, uint, IntPtr, uint, IntPtr, IntPtr, IntPtr, int>)&WsaIoctl);
            _ready = true;
        }

        /// <summary>How many different addresses were blocked in this session.</summary>
        public static int BlockedCount => Reported.Count;

        /// <summary>True when the last lookup of this allowed host failed.</summary>
        public static bool LookupFailed(string host) => NotFound.ContainsKey(host);

        /// <summary>
        /// Call from the main thread. Blocked addresses are collected for a few seconds and then logged on one line;
        /// each address is listed once per session.
        /// </summary>
        public static void FlushLog(bool now = false)
        {
            while (Log.TryDequeue(out string line)) ModLog.Error(line);

            if (Blocked.IsEmpty || !now && Environment.TickCount64 < _nextSummary) return;
            _nextSummary = Environment.TickCount64 + SummarySeconds * 1000;
            var targets = new List<string>();
            while (Blocked.TryDequeue(out string target)) targets.Add(target);
            ModLog.Msg($"Blocked {targets.Count} new address{(targets.Count == 1 ? "" : "es")} ({BlockedCount} this session): {string.Join(", ", targets)}");
            if (_explained) return;
            _explained = true;
            ModLog.Msg("Blocked addresses are normal: the game and Steam keep trying official services, and this mod stops them.");
        }

        /// <summary>
        /// For other mods, through reflection: lets them reach one more host, such as a chat server. Mods already run
        /// inside the game, so this gives them nothing they couldn't do anyway; it only stops this guard from blocking them.
        /// </summary>
        public static void AllowHost(string host) => Allow(host?.Trim());

        private static void Allow(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return;
            Hosts[host] = 0;
            try
            {
                foreach (IPAddress address in Dns.GetHostAddresses(host)) Addresses[address] = 0;
                NotFound.TryRemove(host, out _);
            }
            catch (Exception ex)
            {
                NotFound[host] = 0;
                Log.Enqueue($"Could not find {host} ({ex.Message.TrimEnd('.')}). Check the address for typos and your internet connection.");
            }
        }

        private static IntPtr Export(IntPtr library, string name) => NativeLibrary.GetExport(library, name);

        private static IntPtr Hook(IntPtr target, IntPtr detour)
        {
            // The delegate type is unused: the trampoline is called through typed function pointers.
            var hook = new NativeHook<Action>(target, detour);
            hook.Attach();
            IntPtr trampoline = hook.TrampolineHandle;
            if (trampoline == target || trampoline == IntPtr.Zero) throw new InvalidOperationException("A network hook could not be installed");
            Installed.Add(hook);
            return trampoline;
        }

        // ---- decisions ----

        private static bool HostAllowed(string host)
        {
            if (!_ready) return false;
            if (string.IsNullOrEmpty(host) || IPAddress.TryParse(host, out _)) return true; // addresses are checked on connect
            if (Hosts.ContainsKey(host.TrimEnd('.'))) return true;
            Report(host, host);
            return false;
        }

        private static bool AddressAllowed(byte* sockaddr, int length)
        {
            if (!_ready) return false;
            IPAddress address = ReadAddress(sockaddr, length, out int port);
            if (address == null) return !IsInternet(sockaddr, length);
            if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)) return true;
            if (Addresses.ContainsKey(address)) return true;
            // The port isn't part of the key: the game tries many ports of the same address.
            Report(address.ToString(), new IPEndPoint(address, port).ToString());
            return false;
        }

        /// <summary>An internet address that couldn't be read is blocked; local pipes and connected sockets have none.</summary>
        private static bool IsInternet(byte* sockaddr, int length) =>
            sockaddr != null && length >= 2 && (sockaddr[0] | sockaddr[1] << 8) is 2 or 23;

        /// <summary>Null for anything that isn't IPv4 or IPv6, such as local pipes.</summary>
        private static IPAddress ReadAddress(byte* sockaddr, int length, out int port)
        {
            port = 0;
            if (sockaddr == null || length < 16) return null;
            int family = sockaddr[0] | sockaddr[1] << 8;
            port = sockaddr[2] << 8 | sockaddr[3];
            if (family == 2) return new IPAddress(new ReadOnlySpan<byte>(sockaddr + 4, 4));
            if (family != 23 || length < 24) return null;
            var address = new IPAddress(new ReadOnlySpan<byte>(sockaddr + 8, 16));
            return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        }

        private static void Learn(string host, IntPtr info, int nextOffset)
        {
            NotFound.TryRemove(host, out _);
            for (; info != IntPtr.Zero; info = Marshal.ReadIntPtr(info, nextOffset))
            {
                IPAddress address = ReadAddress((byte*)Marshal.ReadIntPtr(info, 32), (int)Marshal.ReadInt64(info, 16), out _);
                if (address != null) Addresses[address] = 0;
            }
        }

        private static bool IsName(string host) => !string.IsNullOrEmpty(host) && !IPAddress.TryParse(host, out _);

        private static void Report(string key, string shown)
        {
            if (Reported.TryAdd(key, 0)) Blocked.Enqueue(shown);
        }

        private static int Fail(int error, int result)
        {
            WSASetLastError(error);
            return result;
        }

        // ---- hooks ----

        [NativeCallback]
        private static int GetAddrInfo(byte* node, byte* service, IntPtr hints, IntPtr* result)
        {
            string host = Marshal.PtrToStringAnsi((IntPtr)node);
            if (!HostAllowed(host)) return Fail(HostNotFound, HostNotFound);
            int code = _getAddrInfo(node, service, hints, result);
            if (code == 0 && IsName(host)) Learn(host, *result, AddrInfoNext);
            return code;
        }

        [NativeCallback]
        private static int GetAddrInfoW(char* node, char* service, IntPtr hints, IntPtr* result)
        {
            string host = Marshal.PtrToStringUni((IntPtr)node);
            if (!HostAllowed(host)) return Fail(HostNotFound, HostNotFound);
            int code = _getAddrInfoW(node, service, hints, result);
            if (code == 0 && IsName(host)) Learn(host, *result, AddrInfoNext);
            return code;
        }

        [NativeCallback]
        private static int GetAddrInfoExW(char* node, char* service, uint ns, IntPtr provider, IntPtr hints, IntPtr* result,
            IntPtr timeout, IntPtr overlapped, IntPtr completion, IntPtr handle)
        {
            string host = Marshal.PtrToStringUni((IntPtr)node);
            if (!HostAllowed(host)) return Fail(HostNotFound, HostNotFound);
            int code = _getAddrInfoExW(node, service, ns, provider, hints, result, timeout, overlapped, completion, handle);
            // Asynchronous lookups finish later; their hosts were already resolved by Allow().
            if (code == 0 && overlapped == IntPtr.Zero && IsName(host)) Learn(host, *result, AddrInfoExNext);
            return code;
        }

        [NativeCallback]
        private static IntPtr GetHostByName(byte* name)
        {
            if (HostAllowed(Marshal.PtrToStringAnsi((IntPtr)name))) return _getHostByName(name);
            WSASetLastError(HostNotFound);
            return IntPtr.Zero;
        }

        [NativeCallback]
        private static int Connect(IntPtr socket, byte* address, int length) =>
            AddressAllowed(address, length) ? _connect(socket, address, length) : Fail(AccessDenied, SocketError);

        [NativeCallback]
        private static int WsaConnect(IntPtr socket, byte* address, int length, IntPtr a, IntPtr b, IntPtr c, IntPtr d) =>
            AddressAllowed(address, length) ? _wsaConnect(socket, address, length, a, b, c, d) : Fail(AccessDenied, SocketError);

        [NativeCallback]
        private static int ConnectEx(IntPtr socket, byte* address, int length, IntPtr data, uint size, IntPtr sent, IntPtr overlapped) =>
            AddressAllowed(address, length) ? _connectEx(socket, address, length, data, size, sent, overlapped) : Fail(AccessDenied, 0);

        [NativeCallback]
        private static int SendTo(IntPtr socket, byte* data, int size, int flags, byte* address, int length) =>
            AddressAllowed(address, length) ? _sendTo(socket, data, size, flags, address, length) : Fail(AccessDenied, SocketError);

        [NativeCallback]
        private static int WsaSendTo(IntPtr socket, IntPtr buffers, uint count, IntPtr sent, uint flags, byte* address, int length,
            IntPtr overlapped, IntPtr completion) =>
            AddressAllowed(address, length)
                ? _wsaSendTo(socket, buffers, count, sent, flags, address, length, overlapped, completion)
                : Fail(AccessDenied, SocketError);

        /// <summary>WSAMSG starts with the address pointer, followed by its length.</summary>
        [NativeCallback]
        private static int WsaSendMsg(IntPtr socket, IntPtr* message, uint flags, IntPtr sent, IntPtr overlapped, IntPtr completion) =>
            message == null || AddressAllowed((byte*)message[0], *(int*)(message + 1))
                ? _wsaSendMsg(socket, message, flags, sent, overlapped, completion)
                : Fail(AccessDenied, SocketError);

        [NativeCallback]
        private static int GetAddrInfoExA(byte* node, byte* service, uint ns, IntPtr provider, IntPtr hints, IntPtr* result,
            IntPtr timeout, IntPtr overlapped, IntPtr completion, IntPtr handle) =>
            HostAllowed(Marshal.PtrToStringAnsi((IntPtr)node))
                ? _getAddrInfoExA(node, service, ns, provider, hints, result, timeout, overlapped, completion, handle)
                : Fail(HostNotFound, HostNotFound);

        /// <summary>
        /// Windows also hands out functions that send to any address without passing the hooks above: its own copy of
        /// WSASendMsg, and the registered I/O table. Programs that ask for them are told that they don't exist.
        /// </summary>
        [NativeCallback]
        private static int WsaIoctl(IntPtr socket, uint code, Guid* input, uint inputSize, IntPtr output, uint outputSize,
            IntPtr returned, IntPtr overlapped, IntPtr completion)
        {
            bool bypass = code == GetExtensionTable
                          || code == GetExtensionFunction && input != null && inputSize >= sizeof(Guid) && *input == SendMsgId;
            return bypass || _wsaIoctl == null
                ? Fail(OperationNotSupported, SocketError)
                : _wsaIoctl(socket, code, input, inputSize, output, outputSize, returned, overlapped, completion);
        }

        // ---- native ----

        /// <summary>ConnectEx isn't exported; Windows hands out its address through a socket.</summary>
        private static IntPtr FindConnectEx()
        {
            using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork,
                System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
            var id = new Guid("25a207b9-ddf3-4660-8ee9-76e58c74063e");
            IntPtr function = IntPtr.Zero;
            if (WSAIoctl(socket.Handle, GetExtensionFunction, &id, sizeof(Guid), &function, IntPtr.Size, out _, IntPtr.Zero, IntPtr.Zero) != 0)
                throw new InvalidOperationException("ConnectEx not found");
            return function;
        }

        [DllImport("ws2_32.dll")]
        [SuppressGCTransition]
        private static extern void WSASetLastError(int error);

        [DllImport("ws2_32.dll")]
        private static extern int WSAIoctl(IntPtr socket, uint code, void* input, int inputSize, void* output, int outputSize,
            out int returned, IntPtr overlapped, IntPtr completion);
    }
}
