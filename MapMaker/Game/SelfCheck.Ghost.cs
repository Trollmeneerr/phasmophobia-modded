using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MapMaker.Build;
using MapMaker.Data;
using UnityEngine;
using UnityEngine.AI;

namespace MapMaker.Game
{
    /// <summary>
    /// Whether the ghost gets on with the house: it walks where a player can walk and nowhere else, doesn't see through
    /// walls, and finds something to do in each room. The numbers are those of its own sensors, see Tools/HOW-GHOST.md.
    /// </summary>
    internal static partial class SelfCheck
    {
        // What stops a player who walks, without doors (14); and what the ghost can't see through.
        private const int Stops = 1 << 0 | 1 << 13 | 1 << 17 | 1 << 20 | 1 << 25 | 1 << 26 | 1 << 28;
        private const int BlocksSight = 1 << 0 | 1 << 12 | 1 << 13 | 1 << 14 | 1 << 20 | 1 << 25 | 1 << 26 | 1 << 28 | 1 << 30;
        private const float Eyes = 1.5f;

        private static readonly SortedDictionary<string, int> Done = new();
        private static string _doing;
        private static bool _houseChecked;

        private static void ForgetGhost()
        {
            Done.Clear();
            (_doing, _houseChecked) = (null, false);
        }

        private static void CountActivity(GhostAI ghost)
        {
            string doing = GameAccess.Doing(ghost);
            if (doing == _doing) return;
            _doing = doing;
            Done[doing] = Done.TryGetValue(doing, out int times) ? times + 1 : 1;
        }

        private static void CheckHouse(MapData map)
        {
            Core.Log("CHECK      the ghost so far: " + string.Join(", ", Done.Select(d => $"{d.Key} {d.Value}x")));
            if (_houseChecked) return; // the house doesn't change
            _houseChecked = true;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            CheckWays(map);
            CheckBoxes(map);
            CheckSight(map);
            CheckStairs(map);
            CheckThingsToDo(map);
            Core.Log($"CHECK      the house was checked for the ghost in {watch.ElapsedMilliseconds} ms");
        }

        private static List<WallPart> Openings(MapData map) => map.WallParts.Where(p => p.Kind is WallKind.Door or WallKind.Passage or WallKind.Open).ToList();

        private static void CheckWays(MapData map)
        {
            var spots = new List<(string name, Vector3 at)>();
            foreach (RoomData room in Shape.Mains(map))
            {
                var (x, z) = Layout.FreeSpot(map, room);
                if (NavMesh.SamplePosition(new Vector3(x, Layout.BaseOf(room.Floor), z), out NavMeshHit hit, 0.5f, Floors)) spots.Add((room.Name, hit.position));
            }
            var narrow = new List<string>();
            foreach (WallPart part in Openings(map))
            {
                var (low, high) = Layout.Sides(map, part);
                bool leadsOut = low == null || high == null;
                string name = leadsOut ? $"the front door of {(low ?? high)?.Name}" : $"{low.Name} - {high.Name}";
                // In a front door just inside: the ghost doesn't go out.
                float aside = !leadsOut ? 0f : low == null ? 0.5f : -0.5f;
                var at = new Vector3(part.X + (part.AlongZ ? aside : 0f), Layout.BaseOf(part.Floor), part.Z + (part.AlongZ ? 0f : aside));
                if (!NavMesh.SamplePosition(at, out NavMeshHit hit, 0.3f, Floors)) narrow.Add(name);
                else if (leadsOut) spots.Add((name, hit.position));
            }
            Say("ghost fits through every door", narrow.Count == 0, narrow.Count == 0 ? $"{Openings(map).Count}" : "not " + string.Join(", ", narrow));

            var cut = new List<string>();
            int ways = 0;
            var path = new NavMeshPath();
            for (int a = 0; a < spots.Count; a++)
                for (int b = a + 1; b < spots.Count; b++)
                {
                    ways++;
                    NavMesh.CalculatePath(spots[a].at, spots[b].at, Floors, path);
                    if (path.status != NavMeshPathStatus.PathComplete) cut.Add($"{spots[a].name} - {spots[b].name}");
                }
            Say("ghost ways from room to room", cut.Count == 0, $"{ways - cut.Count} of {ways}{(cut.Count == 0 ? "" : ", not " + Some(cut))}");
        }

        /// <summary>Looks on the floor every half metre: where the ghost can walk, nothing may stand that stops a player.</summary>
        private static void CheckBoxes(MapData map)
        {
            CheckHigh(map);
            const float every = 0.5f, body = 0.04f; // the ghost's own 0.15, less what the edge of its walking area is off: its steps of 0.05 and its straightened edges
            var near = new Il2CppReferenceArray<Collider>(8); // the game only has the kind of search that fills a list
            var wrong = new List<string>();
            int places = 0;
            foreach (RoomData room in map.Rooms)
                for (float x = room.X + 0.25f; x < room.East; x += every)
                    for (float z = room.Z + 0.25f; z < room.North; z += every)
                    {
                        if (!NavMesh.SamplePosition(new Vector3(x, Layout.BaseOf(room.Floor), z), out NavMeshHit hit, 0.2f, Floors)) continue;
                        places++;
                        Vector3 at = hit.position;
                        if (map.Items.Exists(i => Stairs.Is(i) && Layout.IsIn(map, room, i) && Stairs.Away(i, x, z) < 0.3f)) continue; // on or beside the steps
                        if (at.y - Layout.BaseOf(room.Floor) > 0.2f) { wrong.Add($"on top of something in {room.Name}"); continue; }
                        int hits = Physics.OverlapCapsuleNonAlloc(at + Vector3.up * 0.25f, at + Vector3.up * 1.4f, body, near, Stops, QueryTriggerInteraction.Ignore);
                        for (int n = 0; n < hits; n++)
                            if (near[n].GetComponentInParent<BlockedZone>() == null) wrong.Add($"{near[n].name} in {room.Name}"); // hiding places have their own rules
                    }
            Say("ghost walks around what stops a player", wrong.Count == 0, $"{places} places{(wrong.Count == 0 ? "" : $", {wrong.Count} wrong: " + Some(wrong.Distinct().ToList()))}");
        }

        /// <summary>The game puts the ghost on the nearest place it could walk, so there may be none on a couch, or in an invisible wall that stops it.</summary>
        private static void CheckHigh(MapData map)
        {
            const float every = 0.5f, near = 0.25f, highest = 2.2f; // so the spheres touch, and don't reach the floor
            var wrong = new HashSet<string>();
            var walls = map.Items.Where(i => Barrier.Is(i) && i.Y < 0.1f && Solid.InGhostsWay(i).Any()).ToList();
            foreach (RoomData room in map.Rooms)
            {
                float floor = Layout.BaseOf(room.Floor);
                if (!Stairs.IsBeside(map, room))
                {
                    for (float x = room.X + 0.25f; x < room.East; x += every)
                        for (float z = room.Z + 0.25f; z < room.North; z += every)
                            for (float y = NavBuilder.OffTheFloor + near; y < highest; y += 2f * near)
                                if (NavMesh.SamplePosition(new Vector3(x, floor + y, z), out NavMeshHit high, near, Floors) && high.position.y - floor > NavBuilder.OffTheFloor)
                                { wrong.Add($"{high.position.y - floor:0.0} m high at ({x:0.0}, {z:0.0}) in {room.Name}"); break; }
                }
            }
            foreach (ItemData wall in walls)
            {
                var (w, _, d) = Layout.SizeOf(wall);
                if (NavMesh.SamplePosition(new Vector3(wall.X, Layout.BaseOf(wall.Floor), wall.Z), out _, Mathf.Min(w, d) / 2f * 0.9f, Floors)) wrong.Add($"in the invisible wall at ({wall.X:0.0}, {wall.Z:0.0})");
            }
            Say("the ghost can't be put on furniture or in an invisible wall", wrong.Count == 0, wrong.Count == 0 ? $"{walls.Count} walls" : Some(wrong.ToList()));
        }

        /// <summary>From an open place in each room to all four sides: only a door or passage may let the ghost look through.</summary>
        private static void CheckSight(MapData map)
        {
            var through = new List<string>();
            var stuck = new List<string>();
            var openings = Openings(map);
            foreach (RoomData room in Shape.Mains(map))
            {
                var (x, z) = Layout.FreeSpot(map, room);
                List<Shape.Run> walls = Shape.Runs(map, room);
                var eyes = new Vector3(x, Eyes + Layout.BaseOf(room.Floor), z);
                if (Physics.CheckSphere(eyes, 0.05f, BlocksSight, QueryTriggerInteraction.Ignore)) stuck.Add(room.Name);
                foreach (var (dx, dz) in new[] { (1f, 0f), (-1f, 0f), (0f, 1f), (0f, -1f) })
                {
                    // The nearest wall that way; another part of the same room has none.
                    bool alongZ = dx != 0f;
                    float at = alongZ ? z : x, from = alongZ ? x : z, sign = dx + dz;
                    var ahead = walls.Where(w => w.AlongZ == alongZ && at > w.From && at < w.To && (w.Line - from) * sign > 0f).ToList();
                    if (ahead.Count == 0) continue;
                    float far = ahead.Min(w => (w.Line - from) * sign), line = from + far * sign;
                    if (openings.Any(p => p.Floor == room.Floor && p.AlongZ == alongZ && Mathf.Abs(p.Line - line) < 0.05f && Mathf.Abs(p.At - at) < Layout.WidthOf(p) / 2f + 0.1f)) continue;
                    if (!Physics.Raycast(eyes, new Vector3(dx, 0f, dz), far + 0.2f, BlocksSight, QueryTriggerInteraction.Ignore)) through.Add(room.Name);
                }
            }
            Say("walls stop the ghost's sight", through.Count == 0, through.Count == 0 ? "" : "not in " + Some(through.Distinct().ToList()));
            Say("the ghost can look around in every room", stuck.Count == 0, stuck.Count == 0 ? "" : "not in " + Some(stuck));
        }

        /// <summary>Every 25 cm up the stairs there is something to stand on where it has to be, room for a head, and a way for the ghost; and beside the hole nobody falls.</summary>
        private static void CheckStairs(MapData map)
        {
            const int grounds = 1 << 0 | 1 << 12 | 1 << 13;
            foreach (ItemData stairs in Stairs.Good(map))
            {
                var wrong = new HashSet<string>();
                float low = Layout.BaseOf(stairs.Floor);
                foreach (Flight f in Stairs.Flights(stairs))
                    for (float t = 0.05f; t < 1f; t += 0.08f)
                    {
                        float x = (f.Area.X0 + f.Area.X1) / 2f, z = (f.Area.Z0 + f.Area.Z1) / 2f;
                        if (f.Way % 2 == 0) z = Mathf.Lerp(f.Area.Z0, f.Area.Z1, t); else x = Mathf.Lerp(f.Area.X0, f.Area.X1, t);
                        float y = low + Stairs.Slope(f, x, z);
                        if (!Physics.Raycast(new Vector3(x, y + 0.6f, z), Vector3.down, out RaycastHit hit, 1.2f, grounds, QueryTriggerInteraction.Ignore)) wrong.Add("a gap");
                        else if (Mathf.Abs(hit.point.y - y) > 0.08f) wrong.Add($"{hit.collider.name} is {hit.point.y - y:0.00} m off");
                        if (Physics.CheckCapsule(new Vector3(x, y + 0.35f, z), new Vector3(x, y + 1.6f, z), 0.13f, Stops, QueryTriggerInteraction.Ignore)) wrong.Add("no room for a player");
                        if (!NavMesh.SamplePosition(new Vector3(x, y, z), out _, 0.3f, Floors)) wrong.Add("the ghost can't walk there");
                    }
                var (from, to) = Stairs.Rooms(map, stairs);
                Say($"stairs from {from.Name} to {to.Name}", wrong.Count == 0, string.Join(", ", wrong));
            }
            // The floor of each room carries: every half metre a ray down from above it.
            var holes = new List<string>();
            foreach (RoomData room in map.Rooms)
            {
                if (room.Floor == 0 && !map.Rooms.Exists(r => r.Floor < 0)) continue;
                float floor = Layout.BaseOf(room.Floor);
                List<Area> open = Stairs.HolesIn(map, room.Floor);
                for (float x = room.X + 0.25f; x < room.East; x += 0.5f)
                    for (float z = room.Z + 0.25f; z < room.North; z += 0.5f)
                        if (!open.Exists(h => x > h.X0 && x < h.X1 && z > h.Z0 && z < h.Z1) && !Physics.Raycast(new Vector3(x, floor + 0.3f, z), Vector3.down, 0.5f, 1 << 12, QueryTriggerInteraction.Ignore)) { holes.Add(room.Name); x = room.East; break; }
            }
            if (map.Rooms.Exists(r => r.Floor != 0)) Say("nobody falls through a floor", holes.Count == 0, Some(holes));
        }

        private static void CheckThingsToDo(MapData map)
        {
            const int layers = 1 << 8 | 1 << 13 | 1 << 14 | 1 << 20 | 1 << 21 | 1 << 25 | 1 << 28 | 1 << 31; // of its own sensor
            var found = new List<string>();
            var empty = new List<string>();
            var near = new Il2CppReferenceArray<Collider>(1000);
            foreach (RoomData room in Shape.Mains(map))
            {
                var things = new HashSet<System.IntPtr>();
                foreach (RoomData tile in Shape.Tiles(map, room))
                {
                    var half = new Vector3(tile.Width / 2f, 1.25f, tile.Depth / 2f);
                    int hits = Physics.OverlapBoxNonAlloc(new Vector3(tile.MiddleX, 1.3f + Layout.BaseOf(tile.Floor), tile.MiddleZ), half, near, Quaternion.identity, layers, QueryTriggerInteraction.Collide);
                    for (int n = 0; n < hits; n++)
                    {
                        PhotonObjectInteract thing = near[n].GetComponentInParent<PhotonObjectInteract>();
                        if (thing != null) things.Add(thing.Pointer);
                    }
                }
                found.Add($"{room.Name} {things.Count}");
                if (things.Count == 0) empty.Add(room.Name);
            }
            Say("things the ghost can use", empty.Count == 0, string.Join(", ", found));
        }

        private static string Some(List<string> all) => string.Join(", ", all.Take(6)) + (all.Count > 6 ? $" and {all.Count - 6} more" : "");
    }
}
