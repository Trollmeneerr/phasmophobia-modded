using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Il2Cpp;
using Il2CppExitGames.Client.Photon;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Pun;
using Il2CppPhoton.Realtime;
using MapMaker.Net;
using MelonLoader;

namespace MapMaker.Game
{
    /// <summary>The lobby's board, and messages between players. See Tools/HOW-BOARD.md.</summary>
    internal static partial class GameAccess
    {
        // ── Where custom maps may be played with others ─────────────────────────

#if !OFFLINE
        private static PropertyInfo _server;
        private static bool _looked;

        /// <summary>The PrivateServer mod is on and has a server; it blocks every other one, so what is connected is that server.</summary>
        private static bool OnPrivateServer
        {
            get
            {
                if (!_looked)
                {
                    _looked = true;
                    MelonBase mod = MelonBase.RegisteredMelons.FirstOrDefault(m => m.Info.Name == "Private Server");
                    _server = mod?.GetType().GetProperty("Active", BindingFlags.Public | BindingFlags.Static);
                    if (mod != null && _server == null) Core.Fail("CHECK BAD this version of the Private Server mod doesn't say which server it uses, so custom maps stay off with other players");
                }
                return _server?.GetValue(null) != null && PhotonNetwork.IsConnected;
            }
        }

#else
        private const bool OnPrivateServer = false;

#endif
        /// <summary>Alone in singleplayer, or in a room on the private server. Never on the official servers.</summary>
        public static bool MayPlayTogether => PhotonNetwork.InRoom && (PhotonNetwork.OfflineMode || OnPrivateServer);

        // ── The board ───────────────────────────────────────────────────────────

        public static LevelSelectionManager Board => MainManager.field_Public_Static_MainManager_0?.field_Public_LevelSelectionManager_0;
        public static ServerManager Server => MainManager.field_Public_Static_MainManager_0?.field_Public_ServerManager_0;

        /// <summary>The pin that the game has for its own Test_Level and never shows, and one to take an example from.</summary>
        public static (Contract own, Contract example) FindPins(LevelSelectionManager board)
        {
            Contract own = null, example = null;
            foreach (Contract contract in board.field_Public_Il2CppReferenceArray_1_Contract_0)
            {
                if (contract == null || contract.field_Public_Map_0 == null) continue;
                if (contract.name == Build.MapBuilder.BaseScene) own = contract;
                else if (example == null && MapSwitch.SceneOf(contract.field_Public_Map_0)?.Contains("Tanglewood") == true) example = contract;
            }
            return (own, example);
        }

        /// <summary>The game shows the rooms and floors of this pin's map at the top of the board, also when it did so already.</summary>
        public static void PointAt(Contract pin)
        {
            LevelSelectionManager board = Board;
            if (board == null) return;
            board.field_Private_Contract_0 = null;
            board.ContractHovered(pin);
        }

        public static Map MapOf(Contract pin) => pin.field_Public_Map_0;
        public static void SetMap(Contract pin, Map map) => pin.field_Public_Map_0 = map;

        /// <summary>Makes it a pin that can be voted for, as the game does with those the player has the level for.</summary>
        public static void Unlock(Contract pin) { if (!pin.field_Public_Boolean_0) pin.UnlockContract(); }

        public static Contract ContractAt(int index)
        {
            var contracts = Board?.field_Public_Il2CppReferenceArray_1_Contract_0;
            return contracts != null && index >= 0 && index < contracts.Length ? contracts[index] : null;
        }

        /// <summary>The contracts with the most votes, out of which the host's game takes one.</summary>
        public static Il2CppSystem.Collections.Generic.List<Contract> Chosen => Board?.field_Public_List_1_Contract_0;

        /// <returns>Null as long as the game doesn't know this player's place in the lobby.</returns>
        public static bool? VotedFor(Contract pin)
        {
            Network network = Network.field_Private_Static_Network_0;
            return network == null ? null : network.GetLocalPlayerSpot()?.votedContracts?.Contains(pin);
        }

        /// <summary>
        /// Who the game's loading screen waits for. It goes on when everybody in the room has reported that the level is there,
        /// and there are as many of those as there are places taken in the lobby.
        /// </summary>
        public static (bool done, string who) WhoHasLoaded()
        {
            Network network = Network.field_Private_Static_Network_0;
            if (network == null) return (false, "the game has no list of players");
            var reported = network.field_Private_Dictionary_2_Int32_Boolean_0;
            int places = network.field_Public_List_1_PlayerSpot_0?.Count ?? 0, all = reported?.Count ?? 0, told = 0;
            var text = new System.Text.StringBuilder();
            foreach (var player in PhotonNetwork.PlayerList)
            {
                int number = player.ActorNumber;
                bool here = all > 0 && reported.ContainsKey(number) && reported[number];
                if (here) told++;
                text.Append($" {number} {(here ? "loaded" : "NOT loaded")},");
            }
            return (network.field_Private_Boolean_4 || told == all && all == places, $"{told} of {all}:{text} {places} place(s) taken in the lobby, {PhotonNetwork.PlayerList.Length} player(s) in the room, this one is {PhotonNetwork.LocalPlayer.ActorNumber}");
        }

        // ── Messages ────────────────────────────────────────────────────────────

        /// <summary>The room for <see cref="MapTable"/>, over the same connection as the game's own messages.</summary>
        internal sealed class Room : IRoom, IDisposable
        {
            private const byte Code = 151; // the game itself uses 1, Photon's part 200 and up
            private const int Longest = 64 * 1024;
            private static readonly IntPtr ByteArray = IL2CPP.il2cpp_object_get_class(new Il2CppStructArray<byte>(1).Pointer);
            private readonly List<int> _players = new();
            private readonly Dictionary<int, string> _names = new();
            private readonly Il2CppSystem.Action<EventData> _listener;
            private LoadBalancingClient _client;
            private int _faults;

            public Action<int, byte[]> Received = (_, _) => { };
            public int Me { get; private set; }
            public int Host { get; private set; }
            public IReadOnlyList<int> Players => _players;

            public Room()
            {
                _listener = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<EventData>>((Action<EventData>)Listen);
                Look();
            }

            public string NameOf(int player) => _names.GetValueOrDefault(player, "player " + player);

            /// <summary>Who is there now; twice a second.</summary>
            public void Look()
            {
                _players.Clear();
                foreach (Il2CppPhoton.Realtime.Player player in PhotonNetwork.PlayerList)
                {
                    int number = player.ActorNumber;
                    _players.Add(number);
                    if (!_names.ContainsKey(number)) _names[number] = Data.MapFile.CleanName(player.NickName, "player " + number);
                }
                Me = PhotonNetwork.LocalPlayer.ActorNumber;
                Host = PhotonNetwork.MasterClient?.ActorNumber ?? Me;
#if !OFFLINE
                LoadBalancingClient client = PhotonNetwork.NetworkingClient;
                if (PhotonNetwork.OfflineMode || client == null || _client != null && client.Pointer == _client.Pointer) return;
                Dispose();
                client.add_EventReceived(_listener);
                _client = client;
#endif
            }

#if OFFLINE
            public void Send(int to, byte[] message) { } // there is nobody to send to

#else
            public void Send(int to, byte[] message)
            {
                if (_client == null || !MayPlayTogether) return;
                var options = new RaiseEventOptions();
                if (to != 0) options.TargetActors = new Il2CppStructArray<int>(new[] { to });
                PhotonNetwork.RaiseEvent(Code, new Il2CppSystem.Object(new Il2CppStructArray<byte>(message).Pointer), options, SendOptions.SendReliable);
            }

#endif
            /// <summary>What the game does itself in ServerManager.LoadScene (off) and when the level is there (on).</summary>
            public void Hear(bool on)
            {
                if (!PhotonNetwork.OfflineMode && PhotonNetwork.IsMessageQueueRunning != on) PhotonNetwork.IsMessageQueueRunning = on;
            }

#if OFFLINE
            private void Listen(EventData message) { }

#else
            /// <summary>Hears everything the game sends too, so it first looks whether it's ours.</summary>
            private void Listen(EventData message)
            {
                if (message.Code != Code) return;
                try
                {
                    Il2CppSystem.Object data = message.CustomData;
                    if (data == null || IL2CPP.il2cpp_object_get_class(data.Pointer) != ByteArray) return;
                    var bytes = new Il2CppStructArray<byte>(data.Pointer);
                    if (bytes.Length <= Longest) Received(message.Sender, bytes);
                }
                catch (Exception ex) { if (_faults++ < 5) Core.Fail("A message about custom maps went wrong: " + ex); }
            }

#endif
            public void Dispose()
            {
                if (_client == null) return;
                _client.remove_EventReceived(_listener);
                _client = null;
            }
        }
    }
}
