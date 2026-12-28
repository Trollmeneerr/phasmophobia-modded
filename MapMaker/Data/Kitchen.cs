using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// Kitchen units: what stands side by side under one worktop. They join by their bodies, as a kitchen is built: handles stick out in
    /// front, and some are measured a few millimetres wider than they are, by a hinge or the edge of a door.
    /// </summary>
    public static class Kitchen
    {
        /// <summary>From how far they click together by themselves, and with Shift.</summary>
        public const float Near = 0.06f, Far = 0.12f;
        /// <summary>A crack of this size is a mistake; a smaller one isn't seen, and a bigger one is meant to be there.</summary>
        private const float LeastCrack = 0.004f, MostCrack = 0.04f;

        /// <summary>Seen from above, from the middle of the thing at angle 0.</summary>
        public readonly record struct Body(float X0, float Z0, float X1, float Z1)
        {
            /// <summary>A quarter turn clockwise, a number of times.</summary>
            public Body Turned(int times) => (times & 3) switch { 1 => new Body(Z0, -X1, Z1, -X0), 2 => new Body(-X1, -Z1, -X0, -Z0), 3 => new Body(-Z1, X0, -Z0, X1), _ => this };
            public Body Moved(float x, float z) => new(X0 + x, Z0 + z, X1 + x, Z1 + z);
            /// <summary>Where a side is: 0 north, 1 east, 2 south, 3 west.</summary>
            public float Side(int side) => (side & 3) switch { 0 => Z1, 1 => X1, 2 => Z0, _ => X0 };
        }

        private static readonly Dictionary<string, Body?> Units = All();
        private static readonly HashSet<string> Corners = new(StringComparer.Ordinal) { "kitchen-6", "kitchen-10", "kitchen-15", "kitchen-16" };

        public static bool IsUnit(ItemData item) => item.Asset != null && Units.ContainsKey(item.Asset);
        /// <summary>It fills a corner: at angle 0 the one in the north-east, or mirrored the one in the north-west.</summary>
        public static bool IsCorner(ItemData item) => item.Asset != null && Corners.Contains(item.Asset);

        /// <summary>Measured in the models: the sides of the box, without what sticks out. Null: as big as the thing.</summary>
        private static Dictionary<string, Body?> All()
        {
            var all = new Dictionary<string, Body?>(StringComparer.Ordinal);
            void Add(Body? body, params string[] ids) { foreach (string id in ids) all[id] = body; }
            Add(null, "kitchen-2", "kitchen-3", "kitchen-4", "kitchen-5", "kitchen-6", "kitchen-7", "kitchen-10", "kitchen-11", "kitchen-13", "kitchen-15", "kitchen-16", "kitchen-sink-2", "kitchen-sink-3",
                "kitchen-set", "kitchen-set-2", "kitchen-set-4", "kitchen-cabinet-2", "kitchen-cabinet-7", "cabinet-2-cupboards-0-5m", "cabinet-3-cupboards-sink-1-0m", "wall-cabinet", "wall-cabinet-4", "wall-cabinet-5",
                "wall-cabinet-1-cuboard-open-0-5m", "oven", "oven-2", "oven-dirty", "kitchen-wall-cabinet-closed", "kitchen-wall-cabinet-body",
                "metal-table", "metal-table-2", "metal-table-3", "metal-table-4", "metal-table-5", "metal-table-6", "metal-table-7");
            // Blue, front in the north: 0.2, 0.4, 0.6 and 1.2 m.
            Add(new Body(-0.1f, -0.2384f, 0.1f, 0.2145f), "cab1");
            Add(new Body(-0.2f, -0.2384f, 0.2f, 0.2145f), "cab2", "cab3", "tall10");
            Add(new Body(-0.3f, -0.2384f, 0.3f, 0.2145f), "cab4", "cab5", "tall11", "tall12", "tall13");
            Add(new Body(-0.6f, -0.2384f, 0.6f, 0.2145f), "sink");
            Add(new Body(-0.3f, -0.1479f, 0.3f, 0.124f), "wall6", "wall8");
            Add(new Body(-0.2f, -0.1476f, 0.2f, 0.124f), "wall7");
            Add(new Body(-0.15f, -0.1478f, 0.15f, 0.124f), "wall9");
            Add(new Body(-0.3f, -0.124f, 0.3f, 0.1481f), "kitchen-cabinet-8");
            Add(new Body(-0.3f, -0.216f, 0.3f, 0.2392f), "kitchen-cabinet-9");
            // Green.
            Add(new Body(-0.2987f, -0.2867f, 0.3013f, 0.3169f), "kitchen-cabinet", "kitchen-cabinet-3", "kitchen-cabinet-4", "kitchen-cabinet-5");
            Add(new Body(-0.3f, -0.287f, 0.3f, 0.3166f), "kitchen-cabinet-6");
            Add(new Body(-0.5987f, -0.2867f, 0.6013f, 0.3169f), "kitchen-sink");
            Add(new Body(-0.2987f, -0.1015f, 0.3013f, 0.1289f), "wall-cabinet-2");
            Add(new Body(-0.2812f, -0.144f, 0.2812f, 0.171f), "wall-cabinet-3");
            // Others with handles in front.
            Add(new Body(-0.3f, -0.2665f, 0.3f, 0.2874f), "kitchen-8");
            Add(new Body(-0.3f, -0.1985f, 0.3f, 0.2156f), "kitchen-17");
            Add(new Body(-0.3f, -0.146f, 0.3f, 0.1718f), "kitchen-set-5");
            Add(new Body(-0.3f, -0.15f, 0.3f, 0.15f), "kitchen-set-3");
            Add(new Body(-0.3f, -0.283f, 0.3f, 0.3173f), "cooker-stove");
            Add(new Body(-0.3f, -0.24f, 0.3f, 0.271f), "wall-cabinet-2-cupboards-0-6m");
            Add(new Body(-0.15f, -0.24f, 0.15f, 0.2709f), "wall-cabinet-2-cupboards-0-3m");
            Add(new Body(-0.5f, -0.304f, 0.5f, 0.3303f), "cupboard-kitch-down");
            Add(new Body(-0.5f, -0.2f, 0.5f, 0.2304f), "cupboard-kitch-up");
            Add(new Body(-0.45f, -0.385f, 0.45f, 0.4243f), "kitchen-modular-kit-counter-hob", "kitchen-modular-kit-counter-fryer", "kitchen-modular-kit-counter-griddl", "kitchen-modular-kit-counter-chargr");
            Add(new Body(-0.45f, -0.395f, 0.45f, 0.4146f), "kitchen-modular-kit-counter-flat");
            return all;
        }

        /// <summary>The body of any thing, in its size and mirrored as it is, not turned. What is no kitchen unit is as big as it looks.</summary>
        public static Body BodyOf(ItemData item)
        {
            if (item.Asset != null && Units.TryGetValue(item.Asset, out Body? own) && own is { } b)
            {
                float s = item.Size;
                return item.Mirror ? new Body(-b.X1 * s, b.Z0 * s, -b.X0 * s, b.Z1 * s) : new Body(b.X0 * s, b.Z0 * s, b.X1 * s, b.Z1 * s);
            }
            var (w, _, d) = Layout.SizeOf(item);
            return new Body(-w / 2f, -d / 2f, w / 2f, d / 2f);
        }

        /// <summary>How many quarter turns one is turned from the other; null when they aren't square to each other.</summary>
        private static int? Turns(ItemData item, ItemData from)
        {
            float quarters = Layout.Degrees(item.Angle - from.Angle) / 90f;
            return MathF.Abs(quarters - MathF.Round(quarters)) < 1f / 90f ? (int)MathF.Round(quarters) & 3 : null;
        }

        /// <summary>The body of an item as it is seen from another one that is square to it.</summary>
        private static Body Seen(ItemData item, ItemData from, int turns) { var (r, f) = Layout.Along(from, item.X, item.Z); return BodyOf(item).Turned(turns).Moved(r, f); }

        private static bool SameHeight(ItemData a, ItemData b) =>
            a.Floor == b.Floor && a.Y < b.Y + Layout.SizeOf(b).height - Placing.Tolerance && b.Y < a.Y + Layout.SizeOf(a).height - Placing.Tolerance;

        private static bool Hits(ItemData item, ItemData o)
        {
            if (!SameHeight(item, o) || Turns(item, o) is not { } turns) return false;
            Body a = BodyOf(o), b = Seen(item, o, turns);
            return b.X0 < a.X1 - LeastCrack && b.X1 > a.X0 + LeastCrack && b.Z0 < a.Z1 - LeastCrack && b.Z1 > a.Z0 + LeastCrack;
        }

        /// <summary>The side its front is on: 0 north, 1 east and so on, as it is turned to another thing.</summary>
        private static int Front(ItemData item, int turns) => ((int)MathF.Round((Placing.LooksTo(item) - item.Angle) / 90f) + turns) & 3;

        // ── Clicking together ───────────────────────────────────────────────────

        /// <summary>
        /// Puts a kitchen unit against the nearest other one: side by side with the backs in line, back to back, or around the corner, where
        /// the second row starts at the front of the first one.
        /// </summary>
        /// <param name="wall">The wall it stands or hangs against, and stays against.</param>
        /// <param name="reach">From how far.</param>
        /// <param name="push">When it is in another one it goes out of it, on the nearest side that is free.</param>
        /// <returns>False when there is none; then nothing is changed.</returns>
        public static bool Join(MapData map, RoomData room, IReadOnlyList<ItemData> others, ItemData item, WallSide? wall, float reach, bool push, List<Guide> guides)
        {
            List<ItemData> near = null;
            foreach (ItemData o in others)
                if (o.Id != item.Id && IsUnit(o) && MathF.Abs(o.X - item.X) < 4f && MathF.Abs(o.Z - item.Z) < 4f && SameHeight(item, o)) (near ??= new List<ItemData>()).Add(o);
            if (near == null) return false;
            if (push && near.Exists(o => Hits(item, o))) reach = 1.5f;

            var (x, z) = (item.X, item.Z);
            (float x, float z)? best = null;
            ItemData by = null;
            foreach (ItemData o in near)
            {
                if (Turns(item, o) is not { } turns) continue;
                Body a = BodyOf(o), b = Seen(item, o, turns);
                int look = Front(o, 0), own = Front(item, turns);
                switch ((own - look) & 3)
                {
                    case 0: Try(look + 1, look + 2, false); Try(look + 3, look + 2, false); break; // beside each other
                    case 2: Try(look + 2, MathF.Abs(a.X0 - b.X0) < MathF.Abs(a.X1 - b.X1) ? 3 : 1, false); break; // back to back
                    default: Try(look, own + 2, true); Try(own + 2, look + 2, true); break; // around a corner: its side to the other's front, or its front to the other's side
                }

                // "side" of the other one is touched, and "line" is the side of both that is in one line.
                void Try(int side, int line, bool corner)
                {
                    float go = a.Side(side) - b.Side(side + 2), along = a.Side(line) - b.Side(line);
                    if (MathF.Abs(go) >= reach) return;
                    bool lines = MathF.Abs(along) < Far;
                    if (corner && !lines || !lines && !Beside(a, b, side)) return;
                    if (lines && Take(go, along) || Beside(a, b, side) && Take(go, 0f)) return;

                    bool Take(float go, float along)
                    {
                        bool northSouth = (side & 1) == 0;
                        var (sin, cos) = MathF.SinCos(o.Angle * MathF.PI / 180f);
                        var (r, f) = northSouth ? (along, go) : (go, along);
                        (item.X, item.Z) = (x + r * cos + f * sin, z + f * cos - r * sin);
                        var to = (x: item.X, z: item.Z);
                        if (wall is { } w) Placing.Flush(item, w, w.Along(item.X, item.Z)); else if (room != null) Placing.KeepIn(map, item, room);
                        // Along the wall or in the room it has to stay where the other one wants it.
                        float off = wall is { } on ? MathF.Abs(on.Along(item.X, item.Z) - on.Along(to.x, to.z)) : MathF.Max(MathF.Abs(item.X - to.x), MathF.Abs(item.Z - to.z));
                        to = (item.X, item.Z);
                        float far = MathF.Abs(to.x - x) + MathF.Abs(to.z - z);
                        bool good = off < 0.003f && !near.Exists(n => Hits(item, n)) && (best is not { } was || far < MathF.Abs(was.x - x) + MathF.Abs(was.z - z));
                        if (good) (best, by) = (to, o);
                        (item.X, item.Z) = (x, z);
                        return good;
                    }
                }
            }
            if (best is not { } place) return false;
            (item.X, item.Z) = place;
            guides.Add(new Guide(by.X, by.Z, item.X, item.Z));
            return true;
        }

        /// <summary>Whether they are next to each other at that side, and not far past the end.</summary>
        private static bool Beside(Body a, Body b, int side) => (side & 1) == 0 ? MathF.Min(a.X1, b.X1) - MathF.Max(a.X0, b.X0) > 0.05f : MathF.Min(a.Z1, b.Z1) - MathF.Max(a.Z0, b.Z0) > 0.05f;

        /// <summary>How a corner unit has to be turned to fill the corner between two walls of a room.</summary>
        public static float AngleIn(ItemData item, int northOrSouth, int eastOrWest)
        {
            // From the north-east on, clockwise.
            int corner = (northOrSouth, eastOrWest) switch { (0, 1) => 0, (2, 1) => 1, (2, 3) => 2, _ => 3 };
            return Layout.Degrees((corner + (item.Mirror ? 1 : 0)) * 90f);
        }

        // ── Buttons and advice ──────────────────────────────────────────────────

        /// <summary>Pushes things in a row against each other. The first one stays where it is, and what is above or below doesn't count.</summary>
        public static void PushTogether(IReadOnlyList<ItemData> all)
        {
            ItemData first = all[0];
            bool x = all.Max(i => i.X) - all.Min(i => i.X) >= all.Max(i => i.Z) - all.Min(i => i.Z);
            float At(ItemData i) => x ? i.X : i.Z;
            (float low, float high) Reach(ItemData i)
            {
                float quarters = i.Angle / 90f;
                if (MathF.Abs(quarters - MathF.Round(quarters)) < 1f / 90f) { Body b = BodyOf(i).Turned((int)MathF.Round(quarters)); return x ? (b.X0, b.X1) : (b.Z0, b.Z1); }
                var (w, d) = Layout.Footprint(i);
                return (-(x ? w : d) / 2f, (x ? w : d) / 2f);
            }
            foreach (int way in new[] { 1, -1 })
            {
                var done = new List<ItemData> { first };
                foreach (ItemData i in all.Where(i => i != first && (At(i) >= At(first) ? 1 : -1) == way).OrderBy(i => way * At(i)).ToList())
                {
                    var (low, high) = Reach(i);
                    float to = float.NegativeInfinity;
                    foreach (ItemData o in done) if (SameHeight(i, o)) to = MathF.Max(to, way * At(o) + (way > 0 ? Reach(o).high : -Reach(o).low));
                    done.Add(i);
                    if (float.IsInfinity(to)) continue;
                    float at = way * (to + (way > 0 ? -low : high));
                    if (x) i.X = at; else i.Z = at;
                }
            }
        }

        /// <summary>The crack between two units that were meant to stand against each other, in metres; 0 when there is none.</summary>
        public static float Crack(ItemData item, ItemData o)
        {
            if (!IsUnit(item) || !IsUnit(o) || !SameHeight(item, o) || Turns(item, o) != 0 || Front(item, 0) != Front(o, 0)) return 0f;
            Body a = BodyOf(o), b = Seen(item, o, 0);
            if (MathF.Abs(a.Side(Front(o, 0) + 2) - b.Side(Front(o, 0) + 2)) > MostCrack) return 0f;
            float crack = MathF.Max(b.X0 - a.X1, a.X0 - b.X1);
            return crack is >= LeastCrack and <= MostCrack ? crack : 0f;
        }
    }
}
