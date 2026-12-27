using System;
using System.Collections.Concurrent;
using System.Linq;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppExitGames.Client.Photon;
using Il2CppPhoton.Pun;
using Il2CppPhoton.Realtime;
using UnityEngine.Networking;

namespace PrivateServer
{
    /// <summary>Sends every Photon connection to the private server, through the secure relay on this PC.</summary>
    [HarmonyPatch(typeof(PhotonPeer), nameof(PhotonPeer.Connect), typeof(string), typeof(string), typeof(string),
        typeof(Il2CppSystem.Object), typeof(Il2CppSystem.Object))]
    internal static class PhotonConnectPatch
    {

        private static bool Prefix(PhotonPeer __instance, ref string __0, ref string __1, ref string __2,
            ref Il2CppSystem.Object __3, ref Il2CppSystem.Object __4, ref bool __result)
        {
            if (!SteamOwnership.IsConfirmed())
            {
                ModLog.Error("Steam did not confirm that this account owns Phasmophobia, so online play is off. Start Steam, log in and restart the game.");
                __result = false;
                return false;
            }

            ServerEntry server = Core.Active;
            if (server == null)
            {
                ModLog.Warning("No private server set, so online play is off. Set one in Mod Manager > Settings > Server address.");
                __result = false;
                return false;
            }

            // The server hands out placeholder addresses that name the next role; anything else is the first login step.
            string role = __0 == null ? "name"
                : __0.StartsWith("private-master.", StringComparison.Ordinal) ? "master"
                : __0.StartsWith("private-game.", StringComparison.Ordinal) ? "game" : "name";
            ModLog.Msg($"Photon {role}: {server.Name}");

            __0 = $"127.0.0.1:{server.Relay.Port}";
            __1 = null;
            __2 = "private-" + role;
            __3 = null;
            __4 = null;
            __instance.TransportProtocol = ConnectionProtocol.Tcp;
            PhotonLogin.Apply(PhotonNetwork.NetworkingClient);
            return true;
        }
    }

    [HarmonyPatch(typeof(LoadBalancingClient), nameof(LoadBalancingClient.CallAuthenticate))]
    internal static class PhotonLogin
    {
        private static void Prefix(LoadBalancingClient __instance) => Apply(__instance);

        public static void Apply(LoadBalancingClient client)
        {
            if (client == null || Core.Active == null) return;
            client.AuthMode = AuthModeOption.Auth;
            client.EnableProtocolFallback = false;
            client.ServerPortOverrides = new PhotonPortDefinition(); // the game asks for Photon's alternative ports (27001 and up)
        }
    }

    /// <summary>Sends Unity Services calls to the private server: https://host/path becomes https://server:port/host/path.</summary>
    [HarmonyPatch(typeof(UnityWebRequest), nameof(UnityWebRequest.SendWebRequest))]
    internal static class WebRequestPatch
    {
        private static readonly string[] UnityDomains = { ".unity.com", ".unity3d.com" };

        private static void Prefix(UnityWebRequest __instance)
        {
            try
            {
                if (!Uri.TryCreate(__instance.url, UriKind.Absolute, out Uri url) || !url.Scheme.StartsWith("http")) return;
                if (!UnityDomains.Any(d => url.Host.EndsWith(d, StringComparison.OrdinalIgnoreCase))) return;

                ServerEntry server = Core.Active;
                if (server == null) return; // the network guard blocks the original address
                ModLog.Msg($"{__instance.method} {url.Host}{url.AbsolutePath}");
                __instance.url = $"https://{server.Name}/{url.Host}{url.PathAndQuery}";
                __instance.certificateHandler = ServerCertificate.Create();
                __instance.SetRequestHeader("X-Server-Key", server.Key);
            }
            catch (Exception ex)
            {
                // The request then fails on its own, because the network guard blocks the original address.
                ModLog.Error($"Could not redirect a web request: {ex}");
            }
        }
    }

    /// <summary>
    /// The server makes its own certificate, which Windows doesn't know. Requests this mod sends to the chosen server
    /// accept only the certificate that belongs to it; every other certificate check in the game is left alone.
    /// </summary>
    [HarmonyPatch(typeof(CertificateHandler), nameof(CertificateHandler.ValidateCertificateNative))]
    internal static class ServerCertificate
    {
        private delegate IntPtr CreateHandler(IntPtr self);
        private static CreateHandler _create;
        private static readonly ConcurrentDictionary<IntPtr, byte> Ours = new();

        /// <summary>The game has no constructor for this class (it was stripped), so this does what it would do.</summary>
        public static CertificateHandler Create()
        {
            _create ??= IL2CPP.ResolveICall<CreateHandler>("UnityEngine.Networking.CertificateHandler::Create");
            IntPtr self = IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<CertificateHandler>.NativeClassPtr);
            var handler = new CertificateHandler(self);
            handler.m_Ptr = _create(self);
            Ours[self] = 0;
            return handler;
        }

        private static bool Trusted(Il2CppStructArray<byte> certificate)
        {
            try
            {
                return certificate != null && Core.Active is { } server && server.Accepts(certificate);
            }
            catch (Exception ex)
            {
                ModLog.Error($"The server's certificate can't be checked, so it is refused: {ex.Message}");
                return false;
            }
        }

        private static bool Prefix(CertificateHandler __instance, Il2CppStructArray<byte> __0, ref bool __result)
        {
            if (!Ours.ContainsKey(__instance.Pointer)) return true;
            __result = Trusted(__0);
            return false;
        }
    }
}
