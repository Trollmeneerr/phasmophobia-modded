using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MapMaker.Data
{
    /// <summary>The inside of one wall of a room, or the outside of an outer wall. Side: 0 north, 1 east, 2 south, 3 west of the room.
    /// "Along" runs from the west or the south, in the world. Start and End say where the wall is when that isn't from corner to corner of the rectangle.</summary>
    /// <param name="Outside">The side that is seen from the garden.</param>
    /// <param name="Foot">How far the foot of the wall sticks out there.</param>
    public readonly record struct WallSide(RoomData Room, int Side, float Start = float.NaN, float End = float.NaN, bool Outside = false, float Foot = 0f)
    {
        public bool AlongZ => Side % 2 == 1;
        /// <summary>The way from the wall to what stands against it, along the axis across the wall: into the room, or into the garden.</summary>
        public int Inward => Side < 2 != Outside ? -1 : 1;
        /// <summary>Where something with its back to it looks (0 north, 90 east).</summary>
        public float Faces => Side * 90f + (Outside ? 0f : 180f);
        public float Line => Side switch { 0 => Room.North, 1 => Room.East, 2 => Room.Z, _ => Room.X } + Inward * Layout.Half;
        public float From => (float.IsNaN(Start) ? AlongZ ? Room.Z : Room.X : Start) + Layout.Half;
        public float To => (float.IsNaN(End) ? AlongZ ? Room.North : Room.East : End) - Layout.Half;
        public float Along(float x, float z) => AlongZ ? z : x;
        public float Away(float x, float z) => ((AlongZ ? x : z) - Line) * Inward;
        public (float x, float z) At(float along, float away) => AlongZ ? (Line + Inward * away, along) : (along, Line + Inward * away);
        /// <summary>How deep an item is from the wall into the room, and how wide along the wall.</summary>
        public (float deep, float wide) Of((float width, float depth) footprint) => AlongZ ? footprint : (footprint.depth, footprint.width);
    }

    /// <summary>A line that shows why something jumps to a place, on the floor or higher.</summary>
    public readonly record struct Guide(float X0, float Z0, float X1, float Z1, float Y = 0f);

    /// <summary>Where somebody wants to have an item: a place, and the wall or the shelf that was pointed at, if any. High: how high they pointed; it doesn't go on something above that.</summary>
    public readonly record struct Aim(float X, float Z, WallSide? Wall = null, int On = 0, int Shelf = -1, float? High = null, WallPart Opening = null);

    public enum HoldKind { None, Wall, Shelf, Table, Opening }

    /// <summary>What an item keeps to: a wall (Id is the room), a thing it stands on, the table it is turned to, or the window or passage it is in.</summary>
    public readonly record struct Hold(HoldKind Kind, int Id = 0, int Side = 0, bool Outside = false)
    {
        public Hold(WallSide wall) : this(HoldKind.Wall, wall.Room?.Id ?? 0, wall.Side, wall.Outside) { }
    }

    /// <summary>How an item hangs on the mouse. Its angle is what the wall or furniture gives (Basis) and what the player adds (Turn).</summary>
    public sealed class Hanging
    {
        public Hold At;
        /// <summary>What it is at in this moment; none while it's free in the room. It lets go of that a bit further away than where it was caught, so that it doesn't flicker between two places.</summary>
        public Hold Now;
        public float Basis, Turn;
        /// <summary>How much higher it's held than where it rests.</summary>
        public float Lift;
        public readonly List<Guide> Guides = new();
    }

    /// <summary>
    /// All rules for where things stand: with the back to a wall, on the right shelf, beside their neighbours, turned to a
    /// table, and never through each other. The editor and the ready-made rooms use the same ones. "Others" are always
    /// the items without the one that is placed and without what stands on it.
    /// </summary>
    public static class Placing
    {
        /// <summary>Between furniture and the wall, so that they never fight for the same place in the picture.</summary>
        public const float Gap = 0.01f;
        /// <summary>From how far edges jump to each other, and furniture to a wall.</summary>
        public const float Click = 0.12f, WallReach = 0.3f;
        /// <summary>This much further away it lets go again of a wall or table, and of a shelf.</summary>
        private const float Longer = 0.1f, ShelfLonger = 0.05f;
        /// <summary>Things may be this deep in each other: sizes in the game aren't exact either.</summary>
        public const float Tolerance = 0.02f;
        /// <summary>Rugs and mats: everything can stand on them.</summary>
        private const float FlatHeight = 0.06f;
        private const float Rad = MathF.PI / 180f;

        // ── Small questions ─────────────────────────────────────────────────────

        /// <summary>The angle at which the front of an item looks in a direction (0 north, 90 east).</summary>
        public static float Facing(Asset asset, float direction) => Layout.Degrees(direction - (asset?.Front ?? 180f));

        /// <summary>The same for an item, that may be mirrored.</summary>
        public static float Facing(ItemData item, float direction) => Layout.Degrees(direction - FrontOf(item));

        private static float FrontOf(ItemData item) => (Catalog.Get(item.Asset)?.Front ?? 180f) * (item.Mirror ? -1f : 1f);

        /// <summary>The direction in which the front of an item looks.</summary>
        public static float LooksTo(ItemData item) => Layout.Degrees(item.Angle + FrontOf(item));

        public static bool IsFlat(ItemData item) => Catalog.Get(item.Asset) is { Stands: Stands.Floor } asset && asset.Height * item.Size < FlatHeight;

        /// <summary>A table or desk: chairs go under it and turn to it.</summary>
        public static bool IsTable(Asset asset) => asset is { Stands: Stands.Floor, Table: true } && asset.Top is >= 0.55f and <= 1.2f
            && (asset.Group == "Tables" || Has(asset, "table") || Has(asset, "desk"));

        private static bool Has(Asset asset, string word) => asset.Name.Contains(word, StringComparison.OrdinalIgnoreCase);

        /// <summary>A chair or stool for one person; sofas stay with their wall.</summary>
        public static bool IsChair(Asset asset) => asset is { Group: "Seats", Stands: Stands.Floor } && asset.Width <= 0.95f && asset.Depth <= 0.95f;

        private static float Apart(float a, float b) => MathF.Abs(MathF.IEEERemainder(a - b, 360f));
        /// <summary>Both stand square to each other.</summary>
        private static bool Square(float a, float b) => MathF.Abs(MathF.IEEERemainder(a - b, 90f)) < 1f;

        /// <summary>Where a place that is seen from the item (see <see cref="Layout.Own"/>) is in the world.</summary>
        public static (float x, float z) InWorld(ItemData item, float right, float forward)
        {
            if (item.Mirror) right = -right;
            var (sin, cos) = MathF.SinCos(item.Angle * Rad);
            return (item.X + right * cos + forward * sin, item.Z + forward * cos - right * sin);
        }

        /// <summary>Half the space an item takes, measured along the axes of another one.</summary>
        private static (float right, float forward) HalfIn(ItemData frame, ItemData item)
        {
            var (w, _, d) = Layout.SizeOf(item);
            var (sin, cos) = MathF.SinCos((item.Angle - frame.Angle) * Rad);
            (sin, cos) = (MathF.Abs(sin), MathF.Abs(cos));
            return ((w * cos + d * sin) / 2f, (w * sin + d * cos) / 2f);
        }

        /// <summary>Quickly: they may touch.</summary>
        private static bool Close(ItemData a, ItemData b, float extra)
        {
            var (aw, _, ad) = Layout.SizeOf(a);
            var (bw, _, bd) = Layout.SizeOf(b);
            float reach = (aw + ad + bw + bd) / 2f + extra; // never less than both half diagonals
            return a.Floor == b.Floor && MathF.Abs(a.X - b.X) < reach && MathF.Abs(a.Z - b.Z) < reach;
        }

        // ── Shelves ─────────────────────────────────────────────────────────────

        private static bool Over(ItemData on, Shelf s, float x, float z, float margin)
        {
            var (r, f) = Layout.Own(on, x, z);
            return r >= s.X0 * on.Size - margin && r <= s.X1 * on.Size + margin && f >= s.Z0 * on.Size - margin && f <= s.Z1 * on.Size + margin;
        }

        /// <summary>The free height above a shelf at a place: up to the next shelf, or the ceiling.</summary>
        private static float Room(ItemData on, Asset asset, Shelf shelf, float x, float z)
        {
            float next = Layout.Height - on.Y;
            foreach (Shelf s in asset.Shelves) if (s.Y > shelf.Y + 0.03f && s.Y * on.Size < next && Over(on, s, x, z, 0f)) next = s.Y * on.Size;
            return next - shelf.Y * on.Size;
        }

        /// <summary>The same for a place that is seen from the furniture itself.</summary>
        public static float FreeAbove(ItemData on, Asset asset, Shelf shelf, float right, float forward) => InWorld(on, right, forward) is var (x, z) ? Room(on, asset, shelf, x, z) : 0f;

        /// <summary>All of it is over the shelf when it's put in the middle.</summary>
        public static bool Fits(ItemData item, ItemData on, Shelf s)
        {
            var (r, f) = HalfIn(on, item);
            return r * 2f <= (s.X1 - s.X0) * on.Size + Tolerance && f * 2f <= (s.Z1 - s.Z0) * on.Size + Tolerance;
        }

        /// <summary>Heights of a thing's shelves, from low to high; shelves beside each other at one height count once.</summary>
        public static List<float> Levels(Asset asset)
        {
            var levels = new List<float>();
            foreach (float y in asset.Shelves.Select(s => s.Y).OrderBy(y => y)) if (levels.Count == 0 || y - levels[^1] > 0.03f) levels.Add(y);
            return levels;
        }

        /// <summary>Quickly, as this is asked of all things in the house for every step of the mouse: it can't be under the item.</summary>
        private static bool IsFar(ItemData on, Asset asset, ItemData item)
        {
            if (on.Box != null || asset.Group == Catalog.OutsideGroup || Stairs.Is(asset.Id)) return false;
            float reach = (asset.Width + asset.Depth) / 2f * on.Size + 0.2f;
            return MathF.Abs(on.X - item.X) > reach || MathF.Abs(on.Z - item.Z) > reach;
        }

        /// <summary>What is under an item: the shelf that was pointed at when it fits there, otherwise the highest one below its middle; or the floor.</summary>
        /// <param name="byHand">Also on what isn't known as a shelf: <see cref="Asset.Tops"/>.</param>
        /// <param name="keeps">What it stands on now: it stays on that until it's a bit past the edge.</param>
        public static (ItemData on, int shelf, float y) Under(IReadOnlyList<ItemData> others, ItemData item, in Aim aim = default, bool byHand = false, int keeps = 0)
        {
            Asset asset = Catalog.Get(item.Asset);
            (ItemData on, int shelf, float y) best = (null, -1, 0f);
            if (asset == null || asset.Stands is Stands.Wall or Stands.Ceiling) return best;
            float high = asset.Height * item.Size;
            foreach (ItemData o in others)
            {
                if (o.Id == item.Id || o.Floor != item.Floor || Catalog.Get(o.Asset) is not { } under || IsFar(o, under, item) || !Layout.Covers(o, item.X, item.Z, 0.15f)) continue;
                Shelf[] shelves = byHand ? under.Tops : under.Shelves;
                bool kept = keeps != 0 && o.Id == keeps;
                for (int n = 0; n < shelves.Length; n++)
                {
                    Shelf s = shelves[n];
                    float y = o.Y + s.Y * o.Size;
                    bool pointed = o.Id == aim.On && n == aim.Shelf;
                    if (!pointed && (y <= best.y || !kept && y > (aim.High ?? 99f) + 0.05f) || !Over(o, s, item.X, item.Z, pointed ? 0.15f : kept ? ShelfLonger : 0f) || !MayStand(asset, item, o, s)) continue;
                    if (Room(o, under, s, item.X, item.Z) < high - Tolerance) continue;
                    if (pointed) return (o, n, y);
                    best = (o, n, y);
                }
            }
            return best;
        }

        /// <summary>Small things go on everything. What belongs on the floor only goes on rugs, or on furniture when it's low, fits as a whole and isn't a table or seat itself.</summary>
        private static bool MayStand(Asset asset, ItemData item, ItemData on, Shelf s)
        {
            if (asset.Stands == Stands.Top || s.Y * on.Size < FlatHeight && on.Y == 0f) return true;
            var (r, f) = HalfIn(on, item);
            return (!asset.Table || IsPortable(asset, item.Size)) && asset.Height * item.Size < 1f && r * 2f <= (s.X1 - s.X0) * on.Size + Tolerance && f * 2f <= (s.Z1 - s.Z0) * on.Size + Tolerance;
        }

        /// <summary>A crate, a suitcase or a pot plant: something could lie on it, but it is no table, and lower than a counter.</summary>
        private static bool IsPortable(Asset asset, float size) => asset.Group is not ("Seats" or "Tables" or "Beds" or "Kitchen" or "Bathroom") && !IsTable(asset)
            && MathF.Max(asset.Width, asset.Depth) * size <= 0.8f && (asset.Height * size <= 0.6f || asset.Group == "Garden");

        /// <summary>The first shelf that a line of sight comes to and on which the item fits. Looking into a bookcase from the side it's the board below that place.</summary>
        /// <param name="far">What is behind this isn't looked at.</param>
        public static Aim? ShelfAt(IReadOnlyList<ItemData> others, ItemData item, Vector3 from, Vector3 way, float far)
        {
            if (Catalog.Get(item.Asset) is not { Stands: Stands.Top or Stands.Floor } asset) return null;
            float high = asset.Height * item.Size;
            Aim? best = null;
            foreach (ItemData o in others)
            {
                if (o.Id == item.Id || o.Floor != item.Floor || Catalog.Get(o.Asset) is not { } on || on.Tops is not { Length: > 0 } shelves || IsFlat(o)) continue;
                var (w, h, d) = Layout.SizeOf(o);
                if (!Through(o, new Vector3(w, h, d), from, way, out float near, out float past) || near >= far) continue;
                bool Fits(int n, Vector3 at) => Over(o, shelves[n], at.X, at.Z, 0f) && MayStand(asset, item, o, shelves[n]) && Room(o, on, shelves[n], at.X, at.Z) >= high - Tolerance;
                Aim? found = null;
                float away = far;
                for (int n = 0; n < shelves.Length && way.Y < -0.001f; n++)
                {
                    float t = (o.Y + shelves[n].Y * o.Size - from.Y) / way.Y;
                    if (t <= 0f || t >= away) continue;
                    Vector3 at = from + way * t;
                    if (Over(o, shelves[n], at.X, at.Z, 0f)) (away, found) = (t, Fits(n, at) ? new Aim(at.X, at.Z, null, o.Id, n) : null);
                }
                if (found == null && away < far)
                {
                    // Too low for it: another board of the same thing, rather than a place far behind it.
                    Vector3 at = from + way * away;
                    int other = -1;
                    for (int n = 0; n < shelves.Length; n++) if (Fits(n, at) && (other < 0 || shelves[n].Y > shelves[other].Y)) other = n;
                    if (other >= 0) found = new Aim(at.X, at.Z, null, o.Id, other);
                }
                if (found == null && away == far && way.Y < -0.001f)
                {
                    // The rim of a top, or the hole of a basin: what is drawn there is wider than the shelf that is known.
                    float off = 0.15f;
                    for (int n = 0; n < shelves.Length; n++)
                    {
                        float t = (o.Y + shelves[n].Y * o.Size - from.Y) / way.Y;
                        Vector3 at = from + way * t;
                        Shelf s = shelves[n];
                        if (t <= 0f || t >= far || s.Y < on.Top - Shelf.Level || !Layout.Covers(o, at.X, at.Z) || !Over(o, s, at.X, at.Z, off) || !MayStand(asset, item, o, s)) continue;
                        var (r, f) = Layout.Own(o, at.X, at.Z);
                        float by = MathF.Max(MathF.Max(s.X0 * o.Size - r, r - s.X1 * o.Size), MathF.Max(s.Z0 * o.Size - f, f - s.Z1 * o.Size));
                        if (Room(o, on, s, at.X, at.Z) < high - Tolerance) continue;
                        (off, away, found) = (MathF.Max(by, 0f), t, new Aim(at.X, at.Z, null, o.Id, n));
                    }
                }
                if (found == null && away == far && !IsTable(on) && Levels(on).Count > 1)
                {
                    // Between two boards: the one below the place where the line ends in it.
                    Vector3 middle = from + way * ((near + past) / 2f), end = from + way * past;
                    int below = -1;
                    for (int n = 0; n < shelves.Length; n++)
                        if (o.Y + shelves[n].Y * o.Size <= MathF.Max(end.Y, middle.Y) + 0.02f && Fits(n, middle) && (below < 0 || shelves[n].Y > shelves[below].Y)) below = n;
                    if (below >= 0) (away, found) = (near, new Aim(middle.X, middle.Z, null, o.Id, below));
                }
                if (away < far) (far, best) = (away, found);
            }
            return best;
        }

        /// <summary>A small thing without a shelf that is pointed at: the place where it stands, for the line goes through it to somewhere far behind.</summary>
        public static Aim? BesideAt(IReadOnlyList<ItemData> others, ItemData item, Vector3 from, Vector3 way, float far, in Aim? now)
        {
            if (Catalog.Get(item.Asset) is not { Stands: Stands.Top } asset) return null;
            ItemData small = null;
            foreach (ItemData o in others)
            {
                if (o.Id == item.Id || o.Floor != item.Floor || Catalog.Get(o.Asset) is not { Stands: Stands.Top } on) continue;
                var (w, h, d) = Layout.SizeOf(o);
                if (Through(o, new Vector3(w, h, d), from, way, out float near, out _) && near > 0f && near < far) (small, far) = (o, near);
            }
            if (small == null || now is { } n && (n.On == small.Id || (n.X - from.X) * way.X + (n.Z - from.Z) * way.Z < far * (way.X * way.X + way.Z * way.Z))) return null;
            foreach (ItemData o in others)
            {
                if (o.Id == small.Id || Catalog.Get(o.Asset) is not { } on || on.Tops is not { Length: > 0 } shelves || !StandsOn(small, o)) continue;
                if (now is { } to && to.On == o.Id) return null;
                for (int s = 0; s < shelves.Length; s++)
                    if (MathF.Abs(o.Y + shelves[s].Y * o.Size - small.Y) < 0.03f && Over(o, shelves[s], small.X, small.Z, 0.05f) && Room(o, on, shelves[s], small.X, small.Z) >= asset.Height * item.Size - Tolerance)
                    {
                        // Where the line comes to the small thing, so that it follows the mouse; not past the edge of the shelf.
                        Vector3 at = from + way * far;
                        return Over(o, shelves[s], at.X, at.Z, 0.1f) ? new Aim(at.X, at.Z, null, o.Id, s) : new Aim(small.X, small.Z, null, o.Id, s);
                    }
            }
            return null;
        }

        /// <summary>Where a line goes into the box of an item and out of it, with heights from its floor.</summary>
        public static bool Through(ItemData item, Vector3 size, Vector3 from, Vector3 way, out float near, out float past)
        {
            var (sin, cos) = MathF.SinCos(item.Angle * Rad);
            float dx = from.X - item.X, dz = from.Z - item.Z;
            (near, past) = (0f, float.MaxValue);
            return Between(dx * cos - dz * sin, way.X * cos - way.Z * sin, size.X / 2f, ref near, ref past)
                && Between(from.Y - item.Y - size.Y / 2f, way.Y, size.Y / 2f, ref near, ref past)
                && Between(dx * sin + dz * cos, way.X * sin + way.Z * cos, size.Z / 2f, ref near, ref past);

            static bool Between(float at, float go, float half, ref float near, ref float past)
            {
                if (MathF.Abs(go) < 1e-6f) return MathF.Abs(at) <= half;
                float a = (-half - at) / go, b = (half - at) / go;
                (near, past) = (MathF.Max(near, MathF.Min(a, b)), MathF.Min(past, MathF.Max(a, b)));
                return near <= past;
            }
        }

        /// <summary>Not over the edge: all of it on the shelf, or in the middle when it's bigger than that.</summary>
        /// <param name="byHand">What is bigger follows the mouse too, as long as it covers the shelf and its middle is on it.</param>
        public static void KeepOn(ItemData item, ItemData on, int shelf, bool byHand = false)
        {
            Shelf s = Catalog.Get(on.Asset).Tops[shelf];
            var (r, f) = Layout.Own(on, item.X, item.Z);
            var (hr, hf) = HalfIn(on, item);
            float Keep(float at, float from, float to, float half) => to - from > half * 2f ? Math.Clamp(at, from + half, to - half) : byHand ? Math.Clamp(at, MathF.Max(from, to - half), MathF.Min(to, from + half)) : (from + to) / 2f;
            (item.X, item.Z) = InWorld(on, Keep(r, s.X0 * on.Size, s.X1 * on.Size, hr), Keep(f, s.Z0 * on.Size, s.Z1 * on.Size, hf));
        }

        /// <summary>Whether an item stands on another one: on a shelf, or on top of something without known shelves.</summary>
        public static bool StandsOn(ItemData item, ItemData on)
        {
            if (Barrier.IsBox(on) || Hideout.Is(item) || Hideout.NeverTogether(item, on) || item.Id == on.Id || item.Floor != on.Floor || item.Y < 0.005f || Catalog.Get(item.Asset) is { Stands: Stands.Wall or Stands.Ceiling } || !Layout.Covers(on, item.X, item.Z, 0.05f)) return false;
            if (Catalog.Get(on.Asset) is { } asset)
                foreach (Shelf s in asset.Tops) if (MathF.Abs(on.Y + s.Y * on.Size - item.Y) < 0.03f && Over(on, s, item.X, item.Z, 0.05f)) return true;
            return MathF.Abs(on.Y + Layout.SizeOf(on).height - item.Y) < 0.03f;
        }

        /// <summary>Everything that stands on an item, and what stands on that. A rug takes nothing along.</summary>
        public static List<ItemData> Riders(IReadOnlyList<ItemData> items, ItemData item)
        {
            var riders = new List<ItemData>();
            if (IsFlat(item)) return riders;
            for (int n = -1; n < riders.Count; n++)
            {
                ItemData on = n < 0 ? item : riders[n];
                foreach (ItemData o in items) if (o.Id != item.Id && StandsOn(o, on) && !riders.Contains(o)) riders.Add(o);
            }
            return riders;
        }

        /// <summary>
        /// Moves, turns, lifts and grows what stands on an item together with it. "Before" is how the item was. When the item was
        /// mirrored its things change sides, but stay as they are themselves: nobody wants a book that can't be read.
        /// </summary>
        /// <param name="mirrored">Those are mirrored with it: the rest of a group.</param>
        public static void Carry(List<ItemData> riders, ItemData before, ItemData after, Func<ItemData, bool> mirrored = null)
        {
            float grown = after.Size / before.Size;
            bool swapped = before.Mirror != after.Mirror;
            foreach (ItemData rider in riders)
            {
                var (r, f) = Layout.Own(before, rider.X, rider.Z);
                (rider.X, rider.Z) = InWorld(after, r * grown, f * grown);
                if (!swapped) rider.Angle = Layout.Degrees(rider.Angle + after.Angle - before.Angle);
                else
                {
                    float looks = after.Angle + before.Angle - LooksTo(rider);
                    if (mirrored?.Invoke(rider) == true) rider.Mirror = !rider.Mirror;
                    rider.Angle = Facing(rider, looks);
                }
                rider.Y = Math.Clamp(after.Y + (rider.Y - before.Y) * grown, 0f, Layout.Height - 0.05f);
            }
        }

        // ── Heights ─────────────────────────────────────────────────────────────

        /// <summary>The height an item has by itself: hanging, against the ceiling, on the furniture under it or on the floor.</summary>
        public static float RestHeight(IReadOnlyList<ItemData> others, ItemData item, in Aim aim = default, bool byHand = false)
        {
            if (Catalog.Get(item.Asset) is not { } asset || Hideout.Is(item)) return 0f; // players hide on the floor
            float high = asset.Height * item.Size, most = MathF.Max(0f, Layout.Height - high);
            return asset.Stands switch
            {
                // Without a known height its middle is where people look.
                Stands.Wall => Math.Clamp(asset.Hangs > 0f ? asset.Hangs + (asset.Height - high) / 2f : 1.5f - high / 2f, 0f, most),
                Stands.Ceiling => most,
                _ => Under(others, item, aim, byHand).y
            };
        }

        // ── Walls ───────────────────────────────────────────────────────────────

        public static IEnumerable<WallSide> WallsOf(RoomData room) { for (int n = 0; n < 4; n++) yield return new WallSide(room, n); }

        /// <summary>The walls that are at this rectangle: where its room goes on there is none, and a wall may go on past its corner.</summary>
        public static IEnumerable<WallSide> WallsOf(MapData map, RoomData room)
        {
            if (!Shape.IsJoined(map, room)) return WallsOf(room);
            var walls = new List<WallSide>();
            foreach (Shape.Run run in Shape.Runs(map, room))
                foreach (WallSide side in WallsOf(room))
                    if (side.AlongZ == run.AlongZ && side.Inward == -run.Outward && MathF.Abs(side.Line + run.Outward * Layout.Half - run.Line) < 0.01f
                        && run.From < side.To && run.To > side.From) walls.Add(side with { Start = run.From, End = run.To });
            return walls;
        }

        /// <summary>The walls beside an item, and not those further along.</summary>
        private static IEnumerable<WallSide> WallsBeside(MapData map, RoomData room, ItemData item)
        {
            if (!Shape.IsJoined(map, room)) return WallsOf(room);
            var foot = Layout.Footprint(item);
            return WallsOf(map, room).Where(w => w.Along(item.X, item.Z) is var at && w.Of(foot).wide / 2f is var half && at + half > w.From && at - half < w.To);
        }

        /// <summary>A wall of the rectangle on this side, as near to the item as there is one.</summary>
        public static WallSide WallOn(MapData map, RoomData room, int side, ItemData item) =>
            WallsOf(map, room).Where(w => w.Side == side).Append(new WallSide(room, side)).MinBy(w => w.Along(item.X, item.Z) is var at ? MathF.Max(0f, MathF.Max(w.From - at, at - w.To)) : 0f);

        /// <summary>The outer walls of a floor as they are seen from the garden, without the parts where another room stands against them.
        /// Rooms in one line have one wall together, that is said to be of one of them.</summary>
        public static IEnumerable<WallSide> OutsideWalls(MapData map, int floor)
        {
            if (floor < 0) yield break; // earth
            float foot = map.Shell != null && floor == 0 ? Shell.Out : 0f;
            WallSide? last = null;
            foreach (var (room, alongZ, _, outward, from, to) in Layout.OuterWallsOf(map, floor).OrderBy(w => w.alongZ).ThenBy(w => w.outward).ThenBy(w => MathF.Round(w.line * 100f)).ThenBy(w => w.from))
            {
                var wall = new WallSide(room, alongZ ? outward > 0 ? 1 : 3 : outward > 0 ? 0 : 2, from, to, true, foot);
                if (last is { } l && l.Side == wall.Side && MathF.Abs(l.Line - wall.Line) < 0.01f && from < l.End + 0.01f) { last = l with { End = MathF.Max(l.End, to) }; continue; }
                if (last is { } done) yield return done;
                last = wall;
            }
            if (last is { } end) yield return end;
        }

        /// <summary>What stands or hangs against the outside of these rooms.</summary>
        public static List<ItemData> OnOutsideOf(MapData map, List<RoomData> rooms)
        {
            var walls = Layout.OuterWallsOf(map, rooms[0].Floor).Where(w => rooms.Contains(w.room)).ToList();
            float foot = map.Shell != null && rooms[0].Floor == 0 ? Shell.Out : 0f;
            return map.Items.Where(o => o.Floor == rooms[0].Floor && !IsFlat(o) && Catalog.Get(o.Asset) is { } asset && asset.Group != Catalog.OutsideGroup && Layout.Footprint(o) is var (w, d) && walls.Exists(s =>
                (s.alongZ ? o.Z : o.X) is var at && at >= s.from && at < s.to && ((s.alongZ ? o.X : o.Z) - s.line) * s.outward - Layout.Half - (s.alongZ ? w : d) / 2f is > -0.04f and var away && away < 0.04f + foot)
                && Layout.RoomAt(map, o) == null).ToList();
        }

        /// <summary>The nearest outer wall to an item in the garden, and how far its back is from it; endlessly far when it isn't in front of one.</summary>
        public static (WallSide wall, float away) NearestOutside(MapData map, ItemData item)
        {
            (WallSide wall, float away) best = (default, float.PositiveInfinity);
            float half = HalfDeep(item);
            foreach (WallSide wall in OutsideWalls(map, item.Floor))
            {
                float at = wall.Along(item.X, item.Z), away = wall.Away(item.X, item.Z);
                if (at >= wall.Start && at <= wall.End && away > -Layout.Half && away - half < best.away) best = (wall, away - half);
            }
            return best;
        }

        /// <summary>The outer wall an item in the garden has its back or side against, or null.</summary>
        private static WallSide? OutsideAt(MapData map, ItemData item)
        {
            var foot = Layout.Footprint(item);
            WallSide? best = null;
            foreach (WallSide wall in OutsideWalls(map, item.Floor))
                if (wall.Along(item.X, item.Z) is var at && at >= wall.Start && at <= wall.End && wall.Away(item.X, item.Z) - wall.Of(foot).deep / 2f is > -0.04f and var away && away < 0.04f + wall.Foot
                    && (best is not { } now || Apart(Facing(item, wall.Faces), item.Angle) < Apart(Facing(item, now.Faces), item.Angle))) best = wall;
            return best;
        }

        /// <summary>The wall that an item keeps to, now that it was changed; null when it keeps to something else or the wall is gone.</summary>
        public static WallSide? WallOf(MapData map, Hold hold, ItemData item)
        {
            if (hold.Kind != HoldKind.Wall) return null;
            if (!hold.Outside) return Layout.RoomAt(map, item) is { } room ? WallOn(map, room, hold.Side, item) : null;
            WallSide? best = null;
            float near = float.PositiveInfinity;
            foreach (WallSide wall in OutsideWalls(map, item.Floor))
                if (wall.Room.Id == hold.Id && wall.Side == hold.Side && wall.Along(item.X, item.Z) is var at && MathF.Max(0f, MathF.Max(wall.Start - at, at - wall.End)) is var by && by < near) (best, near) = (wall, by);
            return best;
        }

        /// <summary>Puts an item flush with a wall, the way it's turned now, and not into the corners.</summary>
        public static void Flush(ItemData item, WallSide wall, float along)
        {
            var (deep, wide) = wall.Of(Layout.Footprint(item));
            float gap = Catalog.Get(item.Asset)?.Stands == Stands.Wall ? 0f : Gap + wall.Foot;
            float from = wall.From + Gap + wide / 2f, to = wall.To - Gap - wide / 2f;
            (item.X, item.Z) = wall.At(from <= to ? Math.Clamp(along, from, to) : (wall.From + wall.To) / 2f, deep / 2f + gap);
        }

        /// <summary>With its back to the wall and flush with it.</summary>
        public static void Against(ItemData item, WallSide wall, float along)
        {
            item.Angle = Facing(item, wall.Faces);
            Flush(item, wall, along);
        }

        /// <summary>The wall an item is nearest to, measured from its own edge when its back would be to it. In the open middle of a big room there may be none: then it is endlessly far.</summary>
        public static (WallSide wall, float away) NearestWall(MapData map, RoomData room, ItemData item)
        {
            Asset asset = Catalog.Get(item.Asset);
            var (w, _, d) = Layout.SizeOf(item);
            bool side = asset != null && MathF.Abs(MathF.Sin(asset.Front * Rad)) > 0.7f; // its front is on a short side
            return WallsBeside(map, room, item).Select(wall => (wall, away: wall.Away(item.X, item.Z) - (side ? w : d) / 2f)).OrderBy(p => p.away).DefaultIfEmpty((new WallSide(room, 0), float.PositiveInfinity)).First();
        }

        /// <summary>Not into the walls of a room, as far as it fits.</summary>
        public static void KeepIn(MapData map, ItemData item, RoomData room)
        {
            var (w, d) = Layout.Footprint(item);
            const float wall = Layout.Half + Gap;
            if (Shape.IsJoined(map, room))
            {
                foreach (WallSide side in WallsBeside(map, room, item))
                    if (side.Of((w, d)).deep / 2f + Gap - side.Away(item.X, item.Z) is var by && by > 0f)
                        if (side.AlongZ) item.X += side.Inward * by; else item.Z += side.Inward * by;
                return;
            }
            if (w + 2f * wall <= room.Width) item.X = Math.Clamp(item.X, room.X + wall + w / 2f, room.East - wall - w / 2f);
            if (d + 2f * wall <= room.Depth) item.Z = Math.Clamp(item.Z, room.Z + wall + d / 2f, room.North - wall - d / 2f);
        }

        // ── Tables and chairs ───────────────────────────────────────────────────

        /// <summary>The side of a table a place is at: the way out of the table there (its own right or forward), and how far from the edge.</summary>
        internal static (float right, float forward, float away) SideOf(ItemData table, float x, float z)
        {
            var (w, _, d) = Layout.SizeOf(table);
            var (r, f) = Layout.Own(table, x, z);
            float outR = MathF.Abs(r) - w / 2f, outF = MathF.Abs(f) - d / 2f;
            return outR > outF ? (r < 0f ? -1f : 1f, 0f, outR) : (0f, f < 0f ? -1f : 1f, outF);
        }

        private static ItemData TableAt(IReadOnlyList<ItemData> others, ItemData chair, Asset asset, float x, float z, int keeps = 0)
        {
            ItemData best = null;
            float near = MathF.Max(asset.Width, asset.Depth) * chair.Size / 2f + 0.35f;
            foreach (ItemData o in others)
                if (o.Id != chair.Id && o.Floor == chair.Floor && IsTable(Catalog.Get(o.Asset)) && Layout.Away(o, x, z) - (keeps != 0 && o.Id == keeps ? Longer : 0f) is var away && away < near) (best, near) = (o, away);
            return best;
        }

        /// <summary>The table that a chair is at, or null.</summary>
        public static ItemData TableOf(IReadOnlyList<ItemData> others, ItemData chair) => Catalog.Get(chair.Asset) is { } asset && IsChair(asset) ? TableAt(others, chair, asset, chair.X, chair.Z) : null;

        /// <summary>How far the middle of a chair is from the edge of a table when somebody can sit: a bit under it, as far as its back allows.</summary>
        private static float SitAway(ItemData chair, ItemData table)
        {
            Asset seat = Catalog.Get(chair.Asset), top = Catalog.Get(table.Asset);
            bool side = MathF.Abs(MathF.Sin(seat.Front * Rad)) > 0.7f;
            float deep = (side ? seat.Width : seat.Depth) * chair.Size;
            bool under = seat.Table && seat.Top * chair.Size < top.Top * table.Size - TopThick - 0.05f;
            return under ? deep * 0.25f : deep / 2f + 0.05f;
        }

        /// <summary>Puts a seat before one side of a table (1 right, -1 left, or the same for forward), turned to it. "Along" is from the middle of that side.</summary>
        public static void Before(ItemData chair, ItemData table, int right, int forward, float along, float? gap = null)
        {
            var (w, _, d) = Layout.SizeOf(table);
            float away = gap is { } g ? HalfDeep(chair) + g : IsTable(Catalog.Get(table.Asset)) && IsChair(Catalog.Get(chair.Asset)) ? SitAway(chair, table) : HalfDeep(chair) + 0.35f;
            (chair.X, chair.Z) = right != 0 ? InWorld(table, right * (w / 2f + away), along) : InWorld(table, along, forward * (d / 2f + away));
            chair.Angle = Facing(chair, table.Angle + MathF.Atan2(-right, -forward) / Rad);
        }

        private static float HalfDeep(ItemData item)
        {
            var (w, _, d) = Layout.SizeOf(item);
            return (MathF.Abs(MathF.Sin((Catalog.Get(item.Asset)?.Front ?? 180f) * Rad)) > 0.7f ? w : d) / 2f;
        }

        // ── Following the mouse ─────────────────────────────────────────────────

        /// <summary>How an item that is in the map already is held: what it keeps to, and how much it is turned from that.</summary>
        public static Hanging HeldAs(MapData map, IReadOnlyList<ItemData> others, ItemData item)
        {
            Asset asset = Catalog.Get(item.Asset);
            var hanging = new Hanging { Basis = item.Angle };
            if (InOpening.HoldOf(map, item) is { } opening)
            {
                (hanging.At, hanging.Basis) = (opening, InOpening.Across(map.WallParts.Find(p => p.Id == opening.Id), item));
                hanging.Turn = Layout.Degrees(item.Angle - hanging.Basis);
                return hanging;
            }
            if (asset == null || asset.Stands == Stands.Ceiling || IsFlat(item)) return hanging;
            if (others.FirstOrDefault(o => StandsOn(item, o)) is { } on) Take(new Hold(HoldKind.Shelf, on.Id), LooksTo(on));
            else if (IsChair(asset) && TableAt(others, item, asset, item.X, item.Z) is { } table) Take(new Hold(HoldKind.Table, table.Id), ToTable(table, item.X, item.Z));
            else if (Layout.RoomAt(map, item) is { } room)
            {
                var at = WallsBeside(map, room, item).Where(w => w.Away(item.X, item.Z) - w.Of(Layout.Footprint(item)).deep / 2f < 0.04f)
                    .OrderBy(w => Apart(Facing(item, w.Side * 90f + 180f), item.Angle)).ToList();
                if (at.Count > 0) Take(new Hold(at[0]), at[0].Faces);
            }
            else if (OutsideAt(map, item) is { } outer) Take(new Hold(outer), outer.Faces);
            return hanging;

            void Take(Hold hold, float looks)
            {
                hanging.At = hold;
                hanging.Basis = Facing(item, looks);
                hanging.Turn = Layout.Degrees(item.Angle - hanging.Basis);
            }
        }

        /// <summary>The way a chair looks at the table it's at, or null.</summary>
        public static float? TableLook(IReadOnlyList<ItemData> others, ItemData chair) =>
            Catalog.Get(chair.Asset) is { } asset && IsChair(asset) && TableAt(others, chair, asset, chair.X, chair.Z) is { } table ? ToTable(table, chair.X, chair.Z) : null;

        private static float ToTable(ItemData table, float x, float z)
        {
            var (right, forward, _) = SideOf(table, x, z);
            return table.Angle + MathF.Atan2(-right, -forward) / Rad;
        }

        /// <summary>
        /// Gives an item its place, height and angle for where the mouse points. A turn by the player stays on top of what
        /// the wall gives, until the item goes to another wall or other furniture.
        /// </summary>
        public static void Follow(MapData map, IReadOnlyList<ItemData> others, ItemData item, in Aim aim, Hanging hanging)
        {
            Asset asset = Catalog.Get(item.Asset);
            hanging.Guides.Clear();
            Hold was = hanging.Now;
            hanging.Now = default;
            (item.X, item.Z) = (aim.X, aim.Z);
            void Turn() => item.Angle = Layout.Degrees(hanging.Basis + hanging.Turn);
            void Keep(Hold hold, float looks)
            {
                if (hanging.At.Kind != HoldKind.None && hanging.At != hold) hanging.Turn = 0f;
                (hanging.At, hanging.Now, hanging.Basis) = (hold, hold, Facing(item, looks));
                Turn();
            }
            Turn();
            if (asset == null) return;
            if (Stairs.Is(item)) { StairsTo(map, item, aim); return; }
            if (aim.Opening is { } hole) { InOpening.Into(map, item, hole, aim.X, aim.Z, hanging, true); return; }
            RoomData room = aim.Wall is { } to ? to.Outside ? null : to.Room : Layout.RoomAt(map, aim.X, aim.Z, item.Floor);

            // Pointing at the wall above a counter means the counter.
            if (asset.Stands == Stands.Top && aim.Wall is { } behind) (item.X, item.Z) = behind.At(behind.Along(aim.X, aim.Z), behind.Of(Layout.Footprint(item)).deep / 2f + Gap);
            if (asset.Stands is Stands.Top or Stands.Floor && !IsFlat(item) && Under(others, item, aim, true, was.Kind == HoldKind.Shelf ? was.Id : 0) is { on: { } on } under && !IsFlat(on))
            {
                Keep(new Hold(HoldKind.Shelf, on.Id), LooksTo(on));
                (item.X, item.Z) = (Steps(item.X, 0.01f), Steps(item.Z, 0.01f));
                KeepOn(item, on, under.shelf, true);
                item.Y = under.y;
                OnBoard(others, item, on, under.shelf, hanging.Guides);
                return;
            }
            bool unit = Kitchen.IsUnit(item);
            float? high = null;
            if (unit && room != null && InCorner(map, room, item, aim, out Hold corner, out float angle))
            {
                if (hanging.At != corner) hanging.Turn = 0f;
                (hanging.At, hanging.Now, hanging.Basis) = (corner, corner, angle);
                item.Y = RestHeight(others, item, new Aim(0f, 0f, High: aim.High));
                return;
            }
            if (IsChair(asset) && TableAt(others, item, asset, aim.X, aim.Z, was.Kind == HoldKind.Table ? was.Id : 0) is { } table)
            {
                Keep(new Hold(HoldKind.Table, table.Id), ToTable(table, aim.X, aim.Z));
                ToSeat(item, table, hanging.Guides);
                if (room != null) KeepIn(map, item, room);
            }
            else if (asset.Stands != Stands.Ceiling && !IsFlat(item) && WallFor(map, room, item, asset, aim, hanging.At, was) is { } wall)
            {
                Keep(new Hold(wall), wall.Faces);
                if (asset.Stands == Stands.Wall) high = HeightOf(others, item, wall, wall.Along(aim.X, aim.Z), hanging);
                item.Y = high ?? RestHeight(others, item, new Aim(0f, 0f, High: aim.High), true);
                Flush(item, wall, wall.Along(aim.X, aim.Z));
                if (!unit || !Kitchen.Join(map, room, others, item, wall, Kitchen.Far, true, hanging.Guides)) Flush(item, wall, AlongWall(others, item, wall, wall.Along(aim.X, aim.Z), hanging.Guides));
            }
            else if (unit && Kitchen.Join(map, room, others, item, null, Kitchen.Far, true, hanging.Guides)) { }
            else
            {
                (item.X, item.Z) = (Steps(item.X, 0.05f), Steps(item.Z, 0.05f));
                if (asset.Stands == Stands.Ceiling && room != null) Middle(item, room, hanging.Guides);
                if (asset.Stands == Stands.Floor && !IsFlat(item)) Beside(others, item, hanging.Guides);
                if (room != null) KeepIn(map, item, room);
            }
            item.Y = high ?? RestHeight(others, item, new Aim(0f, 0f, High: aim.High), true);
        }

        /// <summary>
        /// The same without steps and without jumping to anything: it is where the mouse points, turned as it was, on what is under it,
        /// and not in a wall. Only what hangs on walls turns its back to the wall that is pointed at.
        /// </summary>
        /// <param name="exactly">Also in a wall, if somebody wants that.</param>
        public static void Rest(MapData map, IReadOnlyList<ItemData> others, ItemData item, in Aim aim, Hanging hanging, bool exactly = false)
        {
            Asset asset = Catalog.Get(item.Asset);
            hanging.Guides.Clear();
            Hold was = hanging.Now;
            hanging.Now = default;
            (item.X, item.Z, item.Angle) = (aim.X, aim.Z, Layout.Degrees(hanging.Basis + hanging.Turn));
            if (asset == null) return;
            if (Stairs.Is(item))
            {
                if (exactly) Stairs.Straighten(item); else StairsTo(map, item, aim);
                return;
            }
            if (aim.Opening is { } hole) { InOpening.Into(map, item, hole, aim.X, aim.Z, hanging, false); return; }
            RoomData room = aim.Wall is { } to ? to.Outside ? null : to.Room : Layout.RoomAt(map, aim.X, aim.Z, item.Floor);
            if (asset.Stands == Stands.Wall && aim.Wall is { } wall)
            {
                var hold = new Hold(wall);
                if (hanging.At.Kind != HoldKind.None && hanging.At != hold) hanging.Turn = 0f;
                (hanging.At, hanging.Basis) = (hold, Facing(item, wall.Faces));
                item.Angle = Layout.Degrees(hanging.Basis + hanging.Turn);
                Flush(item, wall, wall.Along(aim.X, aim.Z));
                item.Y = RestHeight(others, item);
                if (!exactly && Kitchen.IsUnit(item)) Kitchen.Join(map, room, others, item, wall, Kitchen.Near, false, hanging.Guides);
                return;
            }
            hanging.At = default;
            // Pointing at the wall above a counter means the counter.
            if (asset.Stands == Stands.Top && aim.Wall is { } behind) (item.X, item.Z) = behind.At(behind.Along(aim.X, aim.Z), behind.Of(Layout.Footprint(item)).deep / 2f + Gap);
            if (asset.Stands is Stands.Top or Stands.Floor && !IsFlat(item) && Under(others, item, aim, true, !exactly && was.Kind == HoldKind.Shelf ? was.Id : 0) is { on: { } on } under && !IsFlat(on))
            {
                if (!exactly) KeepOn(item, on, under.shelf, true);
                hanging.Now = new Hold(HoldKind.Shelf, on.Id);
                item.Y = under.y;
                return;
            }
            if (exactly) { }
            else if (room != null) KeepIn(map, item, room);
            else if (!IsFlat(item)) KeepOut(map, item);
            item.Y = RestHeight(others, item, new Aim(0f, 0f, High: aim.High), true);
            // Kitchen units click together by themselves; everything else only with Shift.
            if (!exactly && Kitchen.IsUnit(item)) Kitchen.Join(map, room, others, item, null, Kitchen.Near, false, hanging.Guides);
        }

        /// <summary>Puts a corner unit in a corner of the room that is near, with its open side to the room.</summary>
        private static bool InCorner(MapData map, RoomData room, ItemData item, in Aim aim, out Hold hold, out float angle)
        {
            const float reach = 0.35f, ends = 0.25f;
            (hold, angle) = (default, 0f);
            if (!Kitchen.IsCorner(item)) return false;
            float was = item.Angle, gap = Catalog.Get(item.Asset).Stands == Stands.Wall ? 0f : Gap;
            List<WallSide> walls = WallsOf(map, room).ToList();
            foreach (WallSide across in walls)
                foreach (WallSide up in walls)
                {
                    // The two walls have to meet: a room of more rectangles has more corners than four.
                    if (across.AlongZ || !up.AlongZ) continue;
                    if (MathF.Abs((up.Side == 1 ? across.To : across.From) - up.Line) > ends || MathF.Abs((across.Side == 0 ? up.To : up.From) - across.Line) > ends) continue;
                    item.Angle = Kitchen.AngleIn(item, across.Side, up.Side);
                    var (w, d) = Layout.Footprint(item);
                    float x = up.Line + up.Inward * (w / 2f + gap), z = across.Line + across.Inward * (d / 2f + gap);
                    // On the wall itself only the way along it counts.
                    bool near = (aim.Wall is { AlongZ: true } || MathF.Abs(aim.X - x) < reach) && (aim.Wall is { AlongZ: false } || MathF.Abs(aim.Z - z) < reach) && (aim.Wall is not { } at || at.Side == across.Side || at.Side == up.Side);
                    if (!near) continue;
                    (item.X, item.Z, hold, angle) = (x, z, new Hold(across), item.Angle);
                    return true;
                }
            item.Angle = was;
            return false;
        }

        /// <summary>What stands outside goes to the nearest place where it isn't in the walls of a room.</summary>
        private static void KeepOut(MapData map, ItemData item)
        {
            var (w, d) = Layout.Footprint(item);
            float wall = Layout.Half + Gap + (map.Shell != null && item.Floor == 0 ? Shell.Out : 0f);
            foreach (RoomData r in map.Rooms)
            {
                if (r.Floor != item.Floor) continue;
                float west = item.X + w / 2f - (r.X - wall), east = r.East + wall - (item.X - w / 2f), south = item.Z + d / 2f - (r.Z - wall), north = r.North + wall - (item.Z - d / 2f);
                if (west <= 0f || east <= 0f || south <= 0f || north <= 0f) continue;
                float least = MathF.Min(MathF.Min(west, east), MathF.Min(south, north));
                if (least == west) item.X -= west; else if (least == east) item.X += east; else if (least == south) item.Z -= south; else item.Z += north;
            }
        }

        /// <summary>Stairs stay as they are turned, for the way up matters more than their back. They only go flush with a wall that is near.</summary>
        private static void StairsTo(MapData map, ItemData item, in Aim aim)
        {
            Stairs.Straighten(item);
            (item.X, item.Z) = (Steps(aim.X, 0.05f), Steps(aim.Z, 0.05f));
            if (Layout.RoomAt(map, aim.X, aim.Z, item.Floor) is not { } room) return;
            KeepIn(map, item, room);
            var (w, d) = Layout.Footprint(item);
            foreach (WallSide wall in WallsOf(map, room))
            {
                float half = (wall.AlongZ ? w : d) / 2f;
                if (wall.Along(item.X, item.Z) < wall.From || wall.Along(item.X, item.Z) > wall.To || wall.Away(item.X, item.Z) - half is not (> 0f and < 0.4f)) continue;
                (item.X, item.Z) = wall.At(wall.Along(item.X, item.Z), half);
            }
        }

        private static float Steps(float value, float step) => MathF.Round(value / step) * step;

        private static WallSide? WallFor(MapData map, RoomData room, ItemData item, Asset asset, in Aim aim, Hold held, Hold now)
        {
            if (aim.Wall != null) return aim.Wall;
            if (room == null)
            {
                // In the garden, beside the house. Trees and hedges stand where they are put.
                if (asset.Group == Catalog.OutsideGroup || Catalog.IsBackground(asset)) return null;
                var (outer, by) = NearestOutside(map, item);
                return by < (asset.Stands == Stands.Wall ? 0.6f : WallReach + outer.Foot) + (now == new Hold(outer) ? Longer : 0f) ? outer : null;
            }
            var (wall, away) = NearestWall(map, room, item);
            if (away >= (asset.Stands == Stands.Wall ? 0.6f : WallReach) + (now == new Hold(wall) ? Longer : 0f)) return null;
            if (held.Kind != HoldKind.Wall || held.Id != room.Id || held.Side == wall.Side) return wall;
            // In a corner it keeps its wall until the other one is clearly nearer: the side of a bed is nearer to its middle than its head.
            var (w, _, d) = Layout.SizeOf(item);
            if (WallsBeside(map, room, item).Where(s => s.Side == held.Side).ToList() is not { Count: > 0 } same) return wall;
            WallSide stays = same[0];
            return stays.Away(item.X, item.Z) - wall.Away(item.X, item.Z) < MathF.Abs(w - d) / 2f + 0.15f ? stays : wall;
        }

        /// <summary>Lamps hang easily over the middle of a room.</summary>
        private static void Middle(ItemData item, RoomData room, List<Guide> guides)
        {
            if (MathF.Abs(item.X - room.MiddleX) < 0.15f) { item.X = room.MiddleX; guides.Add(new Guide(item.X, room.Z, item.X, room.North)); }
            if (MathF.Abs(item.Z - room.MiddleZ) < 0.15f) { item.Z = room.MiddleZ; guides.Add(new Guide(room.X, item.Z, room.East, item.Z)); }
        }

        /// <summary>The place along a wall: in the corner, against or in line with a neighbour, in the middle, or in steps of 5 cm.</summary>
        private static float AlongWall(IReadOnlyList<ItemData> others, ItemData item, WallSide wall, float along, List<Guide> guides)
        {
            var (deep, wide) = wall.Of(Layout.Footprint(item));
            float high = Layout.SizeOf(item).height, half = wide / 2f, best = Steps(along, 0.05f), shift = Click, line = float.NaN;
            void Try(float at, float reach, float guide) { if (MathF.Abs(at - along) is var by && by < reach && by <= shift) (best, shift, line) = (at, by, guide); }
            Try((wall.From + wall.To) / 2f, 0.08f, (wall.From + wall.To) / 2f);
            foreach (ItemData o in others)
            {
                if (!Close(item, o, 1f) || IsFlat(o) || !Square(o.Angle, wall.Side * 90f) || wall.Along(o.X, o.Z) is var there && (there < wall.From || there > wall.To) || wall.Away(o.X, o.Z) < 0f) continue;
                var (od, ow) = wall.Of(Layout.Footprint(o));
                if (wall.Away(o.X, o.Z) - od / 2f > 0.06f) continue;
                float at = wall.Along(o.X, o.Z), oh = Layout.SizeOf(o).height;
                Try(at - ow / 2f - half, Click, at - ow / 2f);
                Try(at + ow / 2f + half, Click, at + ow / 2f);
                if (o.Y < item.Y + high - Tolerance && item.Y < o.Y + oh - Tolerance) continue; // side by side only
                Try(at - ow / 2f + half, Click, at - ow / 2f);
                Try(at + ow / 2f - half, Click, at + ow / 2f);
                Try(at, Click, at);
            }
            // The corner wins over the steps, from a bit further away.
            if (float.IsNaN(line) && along < wall.From + half + 0.2f) return wall.From;
            if (float.IsNaN(line) && along > wall.To - half - 0.2f) return wall.To;
            if (!float.IsNaN(line))
            {
                var (x0, z0) = wall.At(line, 0f);
                var (x1, z1) = wall.At(line, deep + 0.5f);
                guides.Add(new Guide(x0, z0, x1, z1));
            }
            return best;
        }

        /// <summary>
        /// Free in the room: against a parallel neighbour with the fronts, backs or middles in line, and against another one on the
        /// other axis, so that it fits in the corner between two. With none beside it, in line with the same things a bit further away.
        /// </summary>
        private static void Beside(IReadOnlyList<ItemData> others, ItemData item, List<Guide> guides)
        {
            float high = Layout.SizeOf(item).height;
            Asset own = Catalog.Get(item.Asset);
            bool table = IsTable(own);
            var (w, _, d) = Layout.SizeOf(item);
            float hr = w / 2f, hf = d / 2f;
            // Along its own right and forward: how far it moves for the best of each, and for whom.
            ItemData byR = null, byF = null, lineR = null, lineF = null;
            float moveR = 0f, moveF = 0f, nearR = Click, nearF = Click, alignR = 0f, alignF = 0f, farR = Far * Far, farF = Far * Far;
            foreach (ItemData o in others)
            {
                bool same = o.Asset == item.Asset;
                if (o.Id == item.Id || !Close(item, o, same ? Far : 0.2f) || IsFlat(o) || !Square(o.Angle, item.Angle) || o.Y >= item.Y + high || Catalog.Get(o.Asset) is not { Stands: Stands.Floor } asset || table && IsChair(asset)) continue; // chairs may be under it
                var (r, f) = Layout.Along(item, o.X, o.Z);
                var (or, of) = HalfIn(item, o);
                float toR = r - MathF.CopySign(hr + or, r), toF = f - MathF.CopySign(hf + of, f);
                bool beside = MathF.Abs(f) < hf + of, before = MathF.Abs(r) < hr + or;
                if (beside && MathF.Abs(toR) < nearR) (byR, moveR, nearR) = (o, toR, MathF.Abs(toR));
                if (before && MathF.Abs(toF) < nearF) (byF, moveF, nearF) = (o, toF, MathF.Abs(toF));
                if (!same || r * r + f * f is var away && away >= Far * Far) continue;
                if (away < farR && MathF.Abs(r) < InLine) (lineR, alignR, farR) = (o, r, away);
                if (away < farF && MathF.Abs(f) < InLine) (lineF, alignF, farF) = (o, f, away);
            }
            // At the corner of one neighbour it goes along the nearest side only.
            if (byR != null && byR == byF) { if (nearR <= nearF) byF = null; else byR = null; }
            if (byR == null && byF == null)
            {
                if (lineR == null && lineF == null) return;
                Go(lineR != null ? alignR : 0f, lineF != null ? alignF : 0f);
                foreach (ItemData o in new[] { lineR, lineF }) if (o != null) guides.Add(new Guide(o.X, o.Z, item.X, item.Z));
                return;
            }
            if (byF == null) moveF = Line(byR, false); else if (byR == null) moveR = Line(byF, true);
            Go(moveR, moveF);
            if (byR != null) guides.Add(new Guide(byR.X, byR.Z, item.X, item.Z));
            if (byF != null) guides.Add(new Guide(byF.X, byF.Z, item.X, item.Z));

            void Go(float right, float forward)
            {
                var (sin, cos) = MathF.SinCos(item.Angle * Rad);
                (item.X, item.Z) = (item.X + right * cos + forward * sin, item.Z + forward * cos - right * sin);
            }

            float Line(ItemData o, bool right)
            {
                var (r, f) = Layout.Along(item, o.X, o.Z);
                var (or, of) = HalfIn(item, o);
                float at = right ? r : f, half = right ? or - hr : of - hf, best = 0f, near = Click;
                foreach (float t in stackalloc[] { at + half, at - half, at }) if (MathF.Abs(t) < near) (best, near) = (t, MathF.Abs(t));
                return best;
            }
        }

        /// <summary>From how far the same things line up when they aren't beside each other, and how near to that line it has to be.</summary>
        private const float Far = 3f, InLine = 0.08f;

        /// <summary>On a table or shelf: in the middle, or beside, in line with or as far apart as what stands there.</summary>
        private static void OnBoard(IReadOnlyList<ItemData> others, ItemData item, ItemData on, int shelf, List<Guide> guides)
        {
            Shelf s = Catalog.Get(on.Asset).Tops[shelf];
            var (r, f) = Layout.Own(on, item.X, item.Z);
            var (hr, hf) = HalfIn(on, item);
            float reach = Math.Clamp(MathF.Min(hr, hf), 0.02f, 0.05f);
            Board.Clear();
            foreach (ItemData o in others)
                if (o.Id != on.Id && o.Floor == on.Floor && MathF.Abs(o.Y - item.Y) < 0.03f && Close(item, o, 1.5f) && Over(on, s, o.X, o.Z, 0.03f) && Catalog.Get(o.Asset) is { Stands: Stands.Top or Stands.Floor })
                {
                    var (or, of) = Layout.Own(on, o.X, o.Z);
                    var (ohr, ohf) = HalfIn(on, o);
                    Board.Add((o, or, of, ohr, ohf));
                }
            float toR = Best(r, hr, (s.X0 + s.X1) / 2f * on.Size, true, out ItemData byR), toF = Best(f, hf, (s.Z0 + s.Z1) / 2f * on.Size, false, out ItemData byF);
            Board.Clear();
            if (toR == r && toF == f) return;
            var (x, z) = (item.X, item.Z);
            (item.X, item.Z) = InWorld(on, toR, toF);
            KeepOn(item, on, shelf, true);
            // Where the edge of the shelf didn't allow it there is no line.
            var (nowR, nowF) = Layout.Own(on, item.X, item.Z);
            float y = item.Y + 0.01f;
            if (toR != r && MathF.Abs(nowR - toR) < 0.002f) Show(byR, true);
            if (toF != f && MathF.Abs(nowF - toF) < 0.002f) Show(byF, false);

            void Show(ItemData by, bool right)
            {
                if (by != null) { guides.Add(new Guide(by.X, by.Z, item.X, item.Z, y)); return; }
                var (x0, z0) = right ? InWorld(on, nowR, s.Z0 * on.Size) : InWorld(on, s.X0 * on.Size, nowF);
                var (x1, z1) = right ? InWorld(on, nowR, s.Z1 * on.Size) : InWorld(on, s.X1 * on.Size, nowF);
                guides.Add(new Guide(x0, z0, x1, z1, y));
            }

            float Best(float at, float half, float middle, bool right, out ItemData by)
            {
                float best = at, near = reach;
                ItemData who = null;
                void Try(float to, ItemData o) { if (MathF.Abs(to - at) < near) (best, near, who) = (to, MathF.Abs(to - at), o); }
                Try(middle, null);
                foreach (var (o, or, of, ohr, ohf) in Board)
                {
                    float there = right ? or : of, wide = right ? ohr : ohf;
                    // Beside it only when it is beside it: not when they are behind each other.
                    if (right ? MathF.Abs(of - f) < ohf + hf : MathF.Abs(or - r) < ohr + hr) { Try(there + wide + half, o); Try(there - wide - half, o); }
                    else
                    {
                        Try(there, o);
                        Try(there - wide + half, o);
                        Try(there + wide - half, o);
                        continue;
                    }
                    // As far from this one as that is from the next.
                    foreach (var (o2, or2, of2, ohr2, ohf2) in Board)
                        if (o2 != o && (right ? MathF.Abs(of2 - of) < ohf : MathF.Abs(or2 - or) < ohr) && there - (right ? or2 : of2) is var step && MathF.Abs(step) > wide + half) Try(there + step, o);
                }
                by = who;
                return best;
            }
        }

        /// <summary>What stands on the same shelf, while a place on it is looked for: used again, as this happens in every picture.</summary>
        [ThreadStatic] private static List<(ItemData o, float r, float f, float hr, float hf)> _board;
        private static List<(ItemData o, float r, float f, float hr, float hf)> Board => _board ??= new();

        /// <summary>The height of a picture or cupboard on a wall: its usual one, or in line with the top, middle or underside of the nearest one that hangs there.</summary>
        private static float HeightOf(IReadOnlyList<ItemData> others, ItemData item, WallSide wall, float along, Hanging hanging)
        {
            const float reach = 0.1f, far = 2.5f;
            float rest = RestHeight(others, item), at = rest + hanging.Lift, high = Layout.SizeOf(item).height, best = at, nearest = far;
            ItemData by = null;
            foreach (ItemData o in others)
            {
                if (o.Floor != item.Floor || Catalog.Get(o.Asset) is not { Stands: Stands.Wall } || !Close(item, o, far) || !Square(o.Angle, wall.Side * 90f)) continue;
                float there = wall.Along(o.X, o.Z), away = MathF.Abs(there - along);
                if (there < wall.From || there > wall.To || away >= nearest || wall.Away(o.X, o.Z) is var off && (off < 0f || off - wall.Of(Layout.Footprint(o)).deep / 2f > 0.06f)) continue;
                float oh = Layout.SizeOf(o).height, near = reach, to = at;
                foreach (float y in stackalloc[] { o.Y + (oh - high) / 2f, o.Y, o.Y + oh - high }) if (MathF.Abs(y - at) < near) (to, near) = (y, MathF.Abs(y - at));
                if (near < reach) (best, nearest, by) = (to, away, o);
            }
            if (by == null) return rest;
            if (MathF.Abs(best - at) > 0.001f)
            {
                var (x0, z0) = wall.At(along, 0.02f);
                hanging.Guides.Add(new Guide(by.X, by.Z, x0, z0, best + high / 2f));
            }
            return best - hanging.Lift;
        }

        private static void ToSeat(ItemData chair, ItemData table, List<Guide> guides)
        {
            var (w, _, d) = Layout.SizeOf(table);
            var (right, forward, away) = SideOf(table, chair.X, chair.Z);
            var (r, f) = Layout.Own(table, chair.X, chair.Z);
            float along = Steps(right != 0f ? f : r, 0.05f), sit = SitAway(chair, table);
            if (away < sit + Click) away = sit;
            if (MathF.Abs(along) < 0.08f)
            {
                along = 0f;
                guides.Add(new Guide(table.X, table.Z, chair.X, chair.Z));
            }
            (chair.X, chair.Z) = right != 0f ? InWorld(table, right * (w / 2f + away), along) : InWorld(table, along, forward * (d / 2f + away));
        }

        // ── Buttons ─────────────────────────────────────────────────────────────

        /// <summary>With its back to the nearest wall; in the garden that is the outside of the house. False when there is none.</summary>
        public static bool ToWall(MapData map, IReadOnlyList<ItemData> others, ItemData item)
        {
            var (wall, away) = Layout.RoomAt(map, item) is { } room ? NearestWall(map, room, item) : NearestOutside(map, item);
            if (float.IsInfinity(away)) return false;
            Against(item, wall, wall.Along(item.X, item.Z));
            item.Y = RestHeight(others, item);
            return true;
        }

        /// <summary>Turns the front to the room: away from the wall it stands against, otherwise to the middle.</summary>
        public static bool FaceRoom(MapData map, ItemData item)
        {
            if (Layout.RoomAt(map, item) is not { } room) return false;
            var (wall, away) = NearestWall(map, room, item);
            if (away < WallReach) { Against(item, wall, wall.Along(item.X, item.Z)); return true; }
            float dx = room.MiddleX - item.X, dz = room.MiddleZ - item.Z;
            item.Angle = Facing(item, MathF.Round(MathF.Atan2(dx, dz) / Rad / 90f) * 90f);
            KeepIn(map, item, room);
            return true;
        }

        /// <summary>Down on the furniture under it or on the floor; hanging things to their usual height.</summary>
        public static void PutDown(IReadOnlyList<ItemData> others, ItemData item)
        {
            if (Under(others, item, default, true) is { on: { } on } under && !IsFlat(on)) KeepOn(item, on, under.shelf);
            item.Y = RestHeight(others, item, default, true);
        }

        /// <summary>Another size: what was flush with a wall, on furniture or against the ceiling stays so.</summary>
        public static void Resize(MapData map, IReadOnlyList<ItemData> others, ItemData item, float size)
        {
            if (Stairs.Is(item)) return;
            RoomData room = Layout.RoomAt(map, item);
            var walls = room == null ? new List<WallSide>() : WallsBeside(map, room, item).Where(w => w.Away(item.X, item.Z) - w.Of(Layout.Footprint(item)).deep / 2f < 0.04f).ToList();
            WallSide? was = room == null ? OutsideAt(map, item) : null;
            bool rests = MathF.Abs(item.Y - RestHeight(others, item)) < 0.03f;
            item.Size = Math.Clamp(size, MapFile.SmallestItem, MapFile.BiggestItem);
            if (room == null && was is { } outer) walls.Add(outer);
            foreach (WallSide wall in walls) Flush(item, wall, wall.Along(item.X, item.Z));
            if (rests) item.Y = RestHeight(others, item);
            item.Y = Math.Clamp(item.Y, 0f, MathF.Max(0f, Layout.Height - Layout.SizeOf(item).height));
        }

        // ── What is wrong ───────────────────────────────────────────────────────

        /// <summary>How thick the top of a table is about, with its frame.</summary>
        private const float TopThick = 0.1f;

        /// <summary>A part of an item that is really there: seen from its middle, not turned, in metres.</summary>
        private readonly record struct Solid(float X0, float Z0, float X1, float Z1, float Y0, float Y1);

        /// <summary>
        /// The box of an item without the empty parts that are known: under a table, and above a mattress or seat, where
        /// only a back stands. A corner sofa is empty in its corner.
        /// </summary>
        private static List<Solid> Solids(ItemData item, bool bodies)
        {
            List<Solid> solids = Unmirrored(item);
            if (item.Mirror) for (int n = 0; n < solids.Count; n++) solids[n] = solids[n] with { X0 = -solids[n].X1, X1 = -solids[n].X0 };
            if (bodies && Kitchen.BodyOf(item) is var body)
                for (int n = 0; n < solids.Count; n++) solids[n] = solids[n] with { X0 = MathF.Max(solids[n].X0, body.X0), X1 = MathF.Min(solids[n].X1, body.X1), Z0 = MathF.Max(solids[n].Z0, body.Z0), Z1 = MathF.Min(solids[n].Z1, body.Z1) };
            return solids;
        }

        private static List<Solid> Unmirrored(ItemData item)
        {
            var (w, h, d) = Layout.SizeOf(item);
            float x = w / 2f, z = d / 2f, size = item.Size;
            var solids = new List<Solid>(2);
            if (Stairs.Is(item))
            {
                foreach (Flight f in Stairs.Get(item).Flights) solids.Add(new Solid(f.Area.X0, f.Area.Z0, f.Area.X1, f.Area.Z1, 0f, Layout.Height));
                return solids;
            }
            if (Catalog.Get(item.Asset) is not { Table: true } asset) { solids.Add(new Solid(-x, -z, x, z, 0f, h)); return solids; }
            float top = asset.Top * size;
            if (IsTable(asset))
            {
                solids.Add(new Solid(-x, -z, x, z, top - TopThick, top));
                float board = asset.Shelves.Where(s => s.Y * size < top - 0.2f).Select(s => s.Y * size).DefaultIfEmpty(0f).Max();
                if (board > 0f) solids.Add(new Solid(-x, -z, x, z, 0f, board));
            }
            else if (asset.Group == "Seats" && asset.Shelves.Count(s => top - s.Y * size < 0.06f) > 1)
                foreach (Shelf s in asset.Shelves.Where(s => top - s.Y * size < 0.06f))
                {
                    // Every part of the seat with its back and arms, out to the edge of the sofa when that is near.
                    float Out(float edge, float end) => MathF.Abs(end - edge) < 0.4f ? end : edge;
                    solids.Add(new Solid(Out(s.X0 * size, -x), Out(s.Z0 * size, -z), Out(s.X1 * size, x), Out(s.Z1 * size, z), 0f, top));
                }
            else solids.Add(new Solid(-x, -z, x, z, 0f, top));

            if (h - top < 0.1f) return solids;
            // The back: what is behind the shelf.
            Shelf main = asset.Shelves.First(s => top - s.Y * size < 0.001f);
            float front = Layout.Degrees(asset.Front);
            int way = (int)MathF.Round(front / 90f) % 4;
            const float least = 0.08f;
            solids.Add(way switch
            {
                0 => new Solid(-x, -z, x, MathF.Max(main.Z0 * size, -z + least), top, h),
                1 => new Solid(-x, -z, MathF.Max(main.X0 * size, -x + least), z, top, h),
                2 => new Solid(-x, MathF.Min(main.Z1 * size, z - least), x, z, top, h),
                _ => new Solid(MathF.Min(main.X1 * size, x - least), -z, x, z, top, h)
            });
            return solids;
        }

        private static bool IsBackdrop(ItemData item) => Catalog.Get(item.Asset) is { } asset && Catalog.IsBackdrop(asset);

        /// <summary>Whether two items go through each other, more than a little.</summary>
        public static bool Overlap(ItemData a, ItemData b)
        {
            if (Barrier.IsBox(a) || Barrier.IsBox(b) || Hideout.NeverTogether(a, b) || IsBackdrop(a) || IsBackdrop(b)) return false; // only players bump into it, and it is often put around furniture
            if (!Close(a, b, 0f) || IsFlat(a) || IsFlat(b)) return false;
            float ah = Layout.SizeOf(a).height, bh = Layout.SizeOf(b).height;
            if (a.Y >= b.Y + bh - Tolerance || b.Y >= a.Y + ah - Tolerance) return false;
            if (Within(a, ah, b) || Within(b, bh, a)) return false;
            var (sin, cos) = MathF.SinCos((b.Angle - a.Angle) * Rad);
            var (mx, mz) = Layout.Along(a, b.X, b.Z);
            bool units = Kitchen.IsUnit(a) && Kitchen.IsUnit(b); // handles may be in the next row, in a corner
            List<Solid> of = Solids(b, units);
            foreach (Solid p in Solids(a, units))
                foreach (Solid q in of)
                    if (a.Y + p.Y0 < b.Y + q.Y1 - Tolerance && b.Y + q.Y0 < a.Y + p.Y1 - Tolerance && Cross(p, q, mx, mz, sin, cos)) return true;
            return false;
        }

        /// <summary>It stands between two shelves of the other, or on its top one.</summary>
        private static bool Within(ItemData item, float high, ItemData on)
        {
            if (Catalog.Get(on.Asset) is not { } asset) return false;
            foreach (Shelf s in asset.Tops)
                if (item.Y >= on.Y + s.Y * on.Size - Tolerance && Over(on, s, item.X, item.Z, 0.01f) && item.Y + high <= on.Y + s.Y * on.Size + Room(on, asset, s, item.X, item.Z) + Tolerance) return true;
            return false;
        }

        /// <summary>Two rectangles, the second one turned and moved, cross when no side of either keeps them apart.</summary>
        private static bool Cross(in Solid p, in Solid q, float mx, float mz, float sin, float cos)
        {
            float px = (p.X1 - p.X0) / 2f, pz = (p.Z1 - p.Z0) / 2f, qx = (q.X1 - q.X0) / 2f, qz = (q.Z1 - q.Z0) / 2f;
            float cx = (q.X0 + q.X1) / 2f, cz = (q.Z0 + q.Z1) / 2f;
            float dx = mx + cx * cos + cz * sin - (p.X0 + p.X1) / 2f, dz = mz + cz * cos - cx * sin - (p.Z0 + p.Z1) / 2f;
            float s = MathF.Abs(sin), c = MathF.Abs(cos);
            return MathF.Abs(dx) < px + qx * c + qz * s - Tolerance && MathF.Abs(dz) < pz + qx * s + qz * c - Tolerance
                && MathF.Abs(dx * cos - dz * sin) < qx + px * c + pz * s - Tolerance && MathF.Abs(dx * sin + dz * cos) < qz + px * s + pz * c - Tolerance;
        }

        /// <summary>As <see cref="Problem"/>, but nothing for pieces of a house: those may be in walls, openings and other things.</summary>
        public static string Doubt(MapData map, IReadOnlyList<ItemData> others, ItemData item) => InOpening.MayBeAnywhere(item) ? null : Problem(map, others, item);

        /// <summary>Why an item can't really stand here, in a few words, or null. It's only a warning: the maker decides.</summary>
        public static string Problem(MapData map, IReadOnlyList<ItemData> others, ItemData item)
        {
            if (Catalog.Get(item.Asset) is not { } asset || Catalog.IsBackdrop(asset)) return null;
            if (!Stairs.Is(item) && !Barrier.IsBox(item) && item.Y + asset.Height * item.Size > Layout.Height + Tolerance && Layout.RoomAt(map, item) != null) return "goes through the ceiling";
            if (Stairs.Is(item)) return Stairs.Problem(map, item) ?? InTheWay(others, item);
            if (OverHole(map, item)) return "is over the stairs";
            if (!IsFlat(item) && InWall(map, item)) return "goes through a wall";
            return InTheWay(others, item);
        }

        private static string InTheWay(IReadOnlyList<ItemData> others, ItemData item)
        {
            foreach (ItemData o in others)
                if (o.Id != item.Id && !(Stairs.Is(item) && Stairs.Is(o)) && Overlap(item, o)) return $"is partly inside {o.Name ?? Catalog.Get(o.Asset)?.Name ?? "another thing"}";
            return null;
        }

        /// <summary>On the upper floor, where stairs come up; or at the ceiling, where they go through it.</summary>
        internal static bool OverHole(MapData map, ItemData item)
        {
            float w = 0f, d = 0f;
            foreach (ItemData stairs in map.Items)
            {
                if (!Stairs.Is(stairs) || stairs.Floor != item.Floor - 1) continue;
                if (w == 0f) (w, d) = Layout.Footprint(item);
                foreach (Area h in Stairs.Holes(stairs))
                    if (item.X + w / 2f > h.X0 + Tolerance && item.X - w / 2f < h.X1 - Tolerance && item.Z + d / 2f > h.Z0 + Tolerance && item.Z - d / 2f < h.Z1 - Tolerance) return true;
            }
            return false;
        }

        private static bool InWall(MapData map, ItemData item)
        {
            var (w, d) = Layout.Footprint(item);
            const float most = Layout.Half - Tolerance;
            RoomData room = Layout.RoomAt(map, item);
            if (room != null && Shape.IsJoined(map, room))
            {
                float x0 = item.X - w / 2f, x1 = item.X + w / 2f, z0 = item.Z - d / 2f, z1 = item.Z + d / 2f;
                foreach (Shape.Run wall in Shape.Runs(map, room))
                {
                    float l0 = wall.Outward > 0 ? wall.Line - most : wall.Line, l1 = wall.Outward > 0 ? wall.Line : wall.Line + most;
                    if (wall.AlongZ ? x0 < l1 && x1 > l0 && z0 < wall.To && z1 > wall.From : z0 < l1 && z1 > l0 && x0 < wall.To && x1 > wall.From) return true;
                }
                return false;
            }
            if (room != null)
                return item.X - w / 2f < room.X + most || item.X + w / 2f > room.East - most || item.Z - d / 2f < room.Z + most || item.Z + d / 2f > room.North - most;
            return map.Rooms.Any(r => r.Floor == item.Floor && item.X + w / 2f > r.X - most && item.X - w / 2f < r.East + most && item.Z + d / 2f > r.Z - most && item.Z - d / 2f < r.North + most);
        }

        /// <summary>It hangs on the outside of the house. That is also good on an upper floor, where there is no room for it.</summary>
        public static bool OnOutside(MapData map, ItemData item) =>
            Catalog.Get(item.Asset) is { Stands: not Stands.Ceiling } asset && !IsFlat(item) && Layout.RoomAt(map, item) == null && OutsideAt(map, item) is { } wall && (asset.Stands == Stands.Wall || wall.Of(Layout.Footprint(item)).deep < MostHung(asset));

        /// <summary>How deep something can be that hangs with its back against a wall, but isn't made for that.</summary>
        private static float MostHung(Asset asset) => asset.Stands == Stands.Floor ? 0.45f : 0.15f;

        /// <summary>Why it hangs in the air, or null.</summary>
        public static string Floats(MapData map, IReadOnlyList<ItemData> others, ItemData item)
        {
            if (Catalog.Get(item.Asset) is not { } asset) return null;
            if (asset.Stands == Stands.Ceiling) return Layout.Height - item.Y - asset.Height * item.Size > 0.05f ? "doesn't touch the ceiling" : null;
            if (asset.Stands == Stands.Wall && (OnOutside(map, item) || item.Hide != 0 && item.Y < 0.3f)) return null; // a curtain to hide behind
            if (asset.Stands == Stands.Wall)
                return Layout.RoomAt(map, item) is { } room && WallsBeside(map, room, item).Any(w => w.Away(item.X, item.Z) - w.Of(Layout.Footprint(item)).deep / 2f < 0.05f) ? null : "doesn't hang on a wall";
            if (item.Y < 0.03f) return null;
            // Shelves, cupboards, towels and big paintings hang too when their back is against a wall, also when the game had them elsewhere.
            if (item.Y >= 0.3f && Layout.RoomAt(map, item) is { } own
                && WallsBeside(map, own, item).Any(w => w.Of(Layout.Footprint(item)).deep is var deep && deep < MostHung(asset) && w.Away(item.X, item.Z) - deep / 2f < 0.05f)) return null;
            foreach (ItemData o in others) if (StandsOn(item, o)) return null;
            if (item.Y >= 0.3f && OnOutside(map, item)) return null;
            return "hangs in the air";
        }
    }
}
