using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using MapMaker.Data;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

namespace MapMaker.Game
{
    /// <summary>Writes to the log whether the parts of a match that can be measured are in order.</summary>
    internal static partial class SelfCheck
    {
        private const int Floors = 1; // the ghost's floors, without where the bone can lie: that is another kind of area
        private static Vector3? _ghostWas;
        private static string _doorSaid;

        private static Vector3 _huntAt;
        private static float _huntSince, _huntWalked;

        public static void Reset()
        {
            (_ghostWas, _huntSince, _doorSaid) = (null, 0f, null);
            ForgetGhost();
        }

        /// <summary>A few times a second in a match: writes down each hunt, and whether the ghost got anywhere in it.</summary>
        public static void Watch()
        {
            GhostAI ghost = GameAccess.Ghost;
            if (ghost == null) return;
            Vector3 at = ghost.transform.position;
            int on = MapMaker.Data.Floors.At(at.y);
            if (on > 0 && Il2CppPhoton.Pun.PhotonNetwork.IsMasterClient && Core.Playing is { } house && Layout.RoomAt(house, at.x, at.z, on) == null && ghost.GetComponent<NavMeshAgent>() is { } feet && NavMesh.SamplePosition(new Vector3(at.x, Layout.BaseOf(on - 1), at.z), out NavMeshHit floor, 2f, Floors) && floor.position.y < Layout.BaseOf(on) - 1f)
            {
                feet.Warp(floor.position);
                Core.Warn($"CHECK BAD the ghost was on top of the ceiling at ({at.x:0.0}, {at.z:0.0}); it was put on the floor");
                at = floor.position;
            }
            bool hunts = GameAccess.IsHunting(ghost);
            CountActivity(ghost);
            if (hunts && _huntSince == 0f)
            {
                (_huntSince, _huntAt, _huntWalked) = (Time.realtimeSinceStartup, at, 0f);
                Core.Log("CHECK      a hunt or ghost event begins");
            }
            else if (_huntSince > 0f)
            {
                _huntWalked += Vector3.Distance(_huntAt, at);
                _huntAt = at;
                if (hunts) return;
                float took = Time.realtimeSinceStartup - _huntSince;
                _huntSince = 0f;
                Say(took > 12f ? "hunt" : "ghost event or short hunt", took <= 12f || _huntWalked > 3f, $"{took:0} s, the ghost walked {_huntWalked:0.0} m; {ErrorWatch.Count} game error(s) so far");
            }
        }

        public static void Run(int roomsExpected)
        {
            LevelController level = GameAccess.Level;
            if (level == null) { Core.Warn("CHECK: the level controller isn't there"); return; }
            LevelRoom[] rooms = level.field_Public_Il2CppReferenceArray_1_LevelRoom_1.Where(r => r != null).ToArray();
            Say("rooms", rooms.Length == roomsExpected, $"{rooms.Length} of {roomsExpected}: " + string.Join(", ", rooms.Select(NameOf)));
            Door[] doors = level.field_Public_Il2CppReferenceArray_1_Door_0;
            Say("doors", doors.All(d => d != null), doors.Length + " found");

            var wrong = rooms.Where(r => GameAccess.FloorAt(r.transform.position + Vector3.up * 0.1f) != MapMaker.Data.Floors.At(r.transform.position.y) + 1).Select(NameOf).ToList();
            Say("the game has each room on its floor", wrong.Count == 0, wrong.Count == 0 ? "" : "not " + string.Join(", ", wrong));

            const int ghostLayer = 9, playerLayer = 10;
            var deaf = rooms.Append(level.field_Public_LevelRoom_2).Where(r => r != null && (Physics.GetIgnoreLayerCollision(r.gameObject.layer, playerLayer) || Physics.GetIgnoreLayerCollision(r.gameObject.layer, ghostLayer))).Select(NameOf).ToList();
            Say("rooms notice players and the ghost", deaf.Count == 0, deaf.Count == 0 ? "" : "not " + string.Join(", ", deaf));

            // From the ghost, or from the first room, there must be a way to every room.
            GhostAI ghost = GameAccess.Ghost;
            var spots = rooms.Select(r =>
            {
                // The middle of a room can be a table; look on its free floor.
                Vector3 at = r.transform.position;
                if (Core.Playing is { } map && Layout.RoomAt(map, at.x, at.z, MapMaker.Data.Floors.At(at.y)) is { } data) { var (x, z) = Layout.FreeSpot(map, data); at = new Vector3(x, Layout.BaseOf(data.Floor), z); }
                bool on = NavMesh.SamplePosition(at, out NavMeshHit hit, 0.5f, Floors);
                return (room: r, on, at: hit.position);
            }).ToList();
            var bad = spots.Where(s => !s.on).Select(s => NameOf(s.room)).ToList();
            Say("floor walkable in every room", bad.Count == 0, string.Join(", ", bad));
            var good = spots.Where(s => s.on).ToList();
            if (good.Count > 0)
            {
                Vector3 from = ghost != null && NavMesh.SamplePosition(ghost.transform.position, out NavMeshHit start, 1f, Floors) ? start.position : good[0].at;
                var cut = new List<string>();
                foreach (var spot in good)
                {
                    var path = new NavMeshPath();
                    NavMesh.CalculatePath(from, spot.at, Floors, path);
                    if (path.status != NavMeshPathStatus.PathComplete) cut.Add(NameOf(spot.room));
                }
                Say("ghost can reach every room", cut.Count == 0, cut.Count == 0 ? "" : "not " + string.Join(", ", cut));
            }

            Say("ghost", ghost != null, ghost == null ? "not there yet" : ghost.transform.position.ToString());
            if (ghost != null)
            {
                if (_ghostWas is { } was) Core.Log($"CHECK      ghost is {Vector3.Distance(was, ghost.transform.position):0.0} m from where it was at the last check");
                _ghostWas = ghost.transform.position;
                NavMeshAgent agent = ghost.GetComponent<NavMeshAgent>();
                Say("ghost can walk", agent != null && agent.isOnNavMesh, agent == null ? "no agent" : "");
                LevelRoom room = GameAccess.GhostRoom;
                Say("ghost room", room != null && rooms.Any(r => r == room), room == null ? "none" : ""); // the name would spoil the game
                Say("ghost evidence", GameAccess.GhostHasEvidenceList, "");
            }
            var (opened, setup) = GameAccess.FrontDoor;
            string door = $"CHECK      front door {(opened ? "was opened with the key" : "not opened yet")}; {(setup ? "setup time" : "hunting time")}";
            if (door != _doorSaid) Core.Log(_doorSaid = door); // only what is new
            if (Core.Playing != null) CheckHouse(Core.Playing);
            foreach (Player player in Object.FindObjectsOfType<Player>())
            {
                // The game must know of every player whether they are in the house.
                Vector3 at = player.transform.position;
                LevelRoom isIn = GameAccess.RoomOfPlayer(player);
                RoomData should = Core.Playing == null ? null : Layout.RoomAt(Core.Playing, at.x, at.z, MapMaker.Data.Floors.At(at.y));
                bool thinksInside = isIn != null && rooms.Any(r => r == isIn);
                // In a doorway, against a wall or in a closet either answer is right.
                bool Inside(float dx, float dz) => Layout.RoomAt(Core.Playing, at.x + dx, at.z + dz, MapMaker.Data.Floors.At(at.y)) != null;
                if (Core.Playing == null || Inside(0.6f, 0f) != (should != null) || Inside(-0.6f, 0f) != (should != null) || Inside(0f, 0.6f) != (should != null) || Inside(0f, -0.6f) != (should != null)) continue;
                Say("player's place", isIn != null && thinksInside == (should != null), $"stands {(should == null ? "outside" : "in " + should.Name)} at ({at.x:0.0}, {at.y:0.0}, {at.z:0.0}), the game says {(isIn == null ? "nowhere" : NameOf(isIn))}");
            }
            FuseBox breaker = level.field_Public_FuseBox_0;
            float off = breaker == null ? 0f : GameAccess.BreakerPlaces.Select(p => Vector3.Distance(breaker.transform.position, p)).DefaultIfEmpty().Min();
            Build.BreakerLooks.Moved(breaker); // normally done long ago
            Say("breaker", breaker != null && off < 0.6f, breaker == null ? "gone" : $"{off:0.00} m from one of its {GameAccess.BreakerPlaces.Count} place(s)");
            if (Core.Playing != null) Say("equipment can be placed on small things", GameAccess.PlacedFreely > 0 && !GameAccess.PlacingFailed, $"{GameAccess.PlacedFreely} items");
            Core.Log($"CHECK: {ErrorWatch.Count} game error(s) since the map loaded");
        }

        private static string NameOf(LevelRoom room) => room.field_Public_String_0;

        private static void Say(string what, bool good, string detail)
        {
            string line = $"CHECK {(good ? "OK  " : "BAD ")} {what}{(detail == "" ? "" : ": " + detail)}";
            if (good) Core.Log(line); else Core.Warn(line);
        }
    }
}
