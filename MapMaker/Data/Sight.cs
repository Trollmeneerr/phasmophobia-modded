using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MapMaker.Data
{
    /// <summary>
    /// Which rooms can be seen from a place, through open doors, glass doors and passages. The game's own maps have this worked out
    /// beforehand by Unity, with a portal in every door; that can't be done for a map that is made while playing.
    /// Seen from above, and rather too much than too little.
    /// </summary>
    public sealed class Sight
    {
        public const int Outside = int.MinValue;
        // Openings count as wider than they are, and close to one you see all behind it.
        private const float Wider = 0.3f, Near = 0.5f;
        private const int Deepest = 10;

        private sealed record Opening(WallPart Part, Vector2 A, Vector2 B, int Low, int High);

        private readonly MapData _map;
        private readonly Dictionary<int, List<Opening>> _of = new();
        /// <summary>The rooms at the other end of the stairs in a room.</summary>
        private readonly Dictionary<int, List<int>> _stairs = new();
        /// <summary>Doors with glass in them, which show what is behind them also when they are closed.</summary>
        public readonly HashSet<WallPart> Glass = new();

        public Sight(MapData map)
        {
            _map = map;
            foreach (RoomData room in map.Rooms) _of[room.Id] = new List<Opening>();
            _of[Outside] = new List<Opening>();
            // Within one room nothing is in the way: as an opening without a door.
            foreach (RoomData a in map.Rooms.Where(r => r.PartOf != 0))
                foreach (RoomData b in Shape.Tiles(map, a))
                {
                    if (b == a || b.PartOf != 0 && b.Id < a.Id || Shape.Shared(a, b) is var shared && shared <= 0f) continue;
                    bool alongZ = MathF.Abs(a.East - b.X) < 0.01f || MathF.Abs(b.East - a.X) < 0.01f;
                    float line = alongZ ? MathF.Abs(a.East - b.X) < 0.01f ? a.East : a.X : MathF.Abs(a.North - b.Z) < 0.01f ? a.North : a.Z, from = alongZ ? MathF.Max(a.Z, b.Z) : MathF.Max(a.X, b.X);
                    bool low = Layout.Outward(a, alongZ, line) > 0;
                    Vector2 At(float along) => alongZ ? new Vector2(line, along) : new Vector2(along, line);
                    var seam = new Opening(null, At(from - Wider), At(from + shared + Wider), low ? a.Id : b.Id, low ? b.Id : a.Id);
                    _of[a.Id].Add(seam);
                    _of[b.Id].Add(seam);
                }
            foreach (WallPart part in map.WallParts.Where(p => p.Kind is WallKind.Door or WallKind.Passage or WallKind.Window or WallKind.Open))
            {
                var (low, high) = Layout.Sides(map, part);
                if (low == null && high == null) continue;
                float half = Layout.WidthOf(part) / 2f + Wider;
                Vector2 middle = new(part.X, part.Z), along = part.AlongZ ? new Vector2(0f, half) : new Vector2(half, 0f);
                var opening = new Opening(part, middle - along, middle + along, low?.Id ?? Outside, high?.Id ?? Outside);
                _of[opening.Low].Add(opening);
                _of[opening.High].Add(opening);
            }
            foreach (ItemData stairs in Stairs.Good(map)) Join(map, stairs);
        }

        private void Join(MapData map, ItemData stairs)
        {
            var (low, high) = Stairs.Rooms(map, stairs);
            foreach (var (from, to) in new[] { (low, high), (high, low) })
                foreach (RoomData a in Shape.Tiles(map, from))
                {
                    if (!_stairs.TryGetValue(a.Id, out List<int> others)) _stairs[a.Id] = others = new List<int>();
                    others.AddRange(Shape.Tiles(map, to).Select(t => t.Id));
                }
        }

        public int RoomAt(float x, float z, int floor) => Layout.RoomAt(_map, x, z, floor)?.Id ?? Outside;

        /// <summary>Adds the rooms that can be seen from a place.</summary>
        public void Look(float x, float z, int floor, Func<WallPart, bool> isOpen, HashSet<int> seen)
        {
            int start = RoomAt(x, z, floor);
            seen.Add(start);
            Through(start, new Vector2(x, z), null, null, isOpen, seen, new List<Opening>());
            if (_stairs.Count == 0) return;
            // Up and down the stairs of all rooms in sight, and from beside those also on through an open door there.
            _found.Clear();
            foreach (int room in seen)
                if (_stairs.TryGetValue(room, out List<int> others))
                    foreach (int other in others)
                    {
                        _found.Add(other);
                        if (room == start) foreach (Opening o in _of[other]) if (Shows(o, isOpen)) _found.Add(o.Low == other ? o.High : o.Low);
                    }
            foreach (int room in _found) seen.Add(room);
        }

        private bool Shows(Opening o, Func<WallPart, bool> isOpen) => o.Part == null || Glass.Contains(o.Part) || isOpen(o.Part);

        private readonly List<int> _found = new(); // kept, as this is asked many times a second

        /// <summary>Adds the rooms next to those seen, behind open or glass doors: their lamps throw shadows into them.</summary>
        public void AddNeighbours(HashSet<int> seen, Func<WallPart, bool> isOpen)
        {
            foreach (int room in seen.Where(r => r != Outside).ToArray())
                foreach (Opening o in _of[room])
                    if (Shows(o, isOpen)) seen.Add(o.Low == room ? o.High : o.Low);
        }

        private void Through(int room, Vector2 eye, Vector2? right, Vector2? left, Func<WallPart, bool> isOpen, HashSet<int> seen, List<Opening> way)
        {
            if (way.Count >= Deepest) return;
            foreach (Opening o in _of[room])
            {
                if (way.Contains(o) || !Shows(o, isOpen)) continue;
                Vector2 a = o.A - eye, b = o.B - eye;
                Vector2? r = right, l = left;
                if (Distance(a, b) > Near)
                {
                    if (Cross(a, b) < 0f) (a, b) = (b, a);
                    if (right is { } from && left is { } to && !(Clip(ref a, ref b, p => Cross(from, p)) && Clip(ref a, ref b, p => Cross(p, to)))) continue;
                    (r, l) = (a, b);
                }
                int next = o.Low == room ? o.High : o.Low;
                seen.Add(next);
                way.Add(o);
                Through(next, eye, r, l, isOpen, seen, way);
                way.RemoveAt(way.Count - 1);
            }
        }

        private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;

        /// <summary>Keeps the part of a line where "side" is positive.</summary>
        private static bool Clip(ref Vector2 a, ref Vector2 b, Func<Vector2, float> side)
        {
            float sa = side(a), sb = side(b);
            if (sa < 0f && sb < 0f) return false;
            if (sa < 0f) a += (b - a) * (sa / (sa - sb));
            else if (sb < 0f) b += (a - b) * (sb / (sb - sa));
            return true;
        }

        private static float Distance(Vector2 a, Vector2 b)
        {
            Vector2 way = b - a;
            float t = Math.Clamp(-Vector2.Dot(a, way) / way.LengthSquared(), 0f, 1f);
            return (a + way * t).Length();
        }
    }
}
