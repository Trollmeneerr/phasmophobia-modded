using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    public enum WallView { Cut, Low, Full }
    public enum ThingKind { Item, Window, Door, Closet, Breaker, Switch, Lamp, Cursed }

    /// <summary>
    /// One object of the game to show. "Id" is the part of the map it belongs to and "N" its number within that: 0 is the part itself, a room's
    /// own switch is -1 and its lamps are 1 and up. Low and
    /// High say whether there is a room on that side of the wall. Extra: what else changes how it looks, like the railings of stairs.
    /// </summary>
    public readonly record struct Thing(int Id, int N, ThingKind Kind, string Asset, bool AlongZ, bool Flip, bool Low, bool High, float X, float Y, float Z, float Turn, float Size, bool Open, Glow Glow = default, bool Mirror = false, System.Numerics.Vector3 Box = default, string Stops = null, int Floor = 0, StairLook Extra = null, int Roll = 0, bool Back = false, string Tint = null, string Curtain = null, float CurtainOut = 0f)
    {
        /// <summary>True when the object that is there already only has to be moved.</summary>
        public bool SameObject(in Thing other) =>
            Kind == other.Kind && Asset == other.Asset && AlongZ == other.AlongZ && Flip == other.Flip && Low == other.Low && High == other.High && Glow == other.Glow && Mirror == other.Mirror && Box == other.Box && Roll == other.Roll && Back == other.Back && Tint == other.Tint && Curtain == other.Curtain && CurtainOut == other.CurtainOut && Stops == other.Stops && Equals(Extra, other.Extra);
    }

    /// <summary>The railings of stairs: they depend on the walls around them, and on how they are turned.</summary>
    public sealed class StairLook : IEquatable<StairLook>
    {
        private readonly string _key;
        public List<Rail> Rails { get; }
        /// <summary>The look of the walls where they stand.</summary>
        public string Wall { get; }
        /// <summary>The colour over that.</summary>
        public string WallTint { get; }
        /// <summary>How big the pattern of that is.</summary>
        public float WallSize { get; }

        public StairLook(MapData map, ItemData stairs)
        {
            RoomData room = Layout.RoomAt(map, stairs);
            (Rails, Wall, WallTint, WallSize) = (Stairs.Rails(map, stairs), room?.Wall ?? "", room?.WallTint, TextureSize.Of(room?.WallSize ?? 0f));
            _key = $"{Wall}|{WallTint}|{WallSize}|{Stairs.Quarters(stairs.Angle)}|{string.Join("|", Rails.Select(r => $"{r.AlongZ}{r.Line:0.00}/{r.From:0.00}/{r.To:0.00}/{r.Low:0.00}/{r.High:0.00}"))}";
        }

        public bool Equals(StairLook other) => other != null && other._key == _key;
        public override bool Equals(object other) => Equals(other as StairLook);
        public override int GetHashCode() => _key.GetHashCode();
    }

    /// <summary>A camera that looks over the ground at something: which walls are in between.</summary>
    public readonly record struct Peek(float FromX, float FromZ, float ToX, float ToZ)
    {
        public bool Hides(in Block b)
        {
            if (b.Kind != BlockKind.Wall) return false;
            bool alongZ = b.X1 - b.X0 < Layout.Half + 0.001f;
            float line = alongZ ? (b.X0 + b.X1) / 2f : (b.Z0 + b.Z1) / 2f, from = alongZ ? FromX : FromZ, to = alongZ ? ToX : ToZ, way = to - from;
            // Not the wall that it looks at, and none beside it.
            if (MathF.Abs(way) < 0.2f) return MathF.Abs(line - from) < 0.2f && Reaches(b, alongZ, 0f, 1f);
            float part = (line - from) / way;
            return part > -0.15f / MathF.Abs(way) && part < 1f - 0.25f / MathF.Abs(way) && Reaches(b, alongZ, part, part);
        }

        /// <summary>The wall is as far along the view as these parts of the way, within what the picture shows there.</summary>
        private bool Reaches(in Block b, bool alongZ, float first, float last)
        {
            float x = alongZ ? FromZ : FromX, y = alongZ ? ToZ : ToX, a = x + (y - x) * first, c = x + (y - x) * last;
            float wide = 0.5f + MathF.Max(0f, last) * MathF.Sqrt((ToX - FromX) * (ToX - FromX) + (ToZ - FromZ) * (ToZ - FromZ)) * (first == last ? 1.1f : 0f);
            return (alongZ ? b.Z1 : b.X1) > MathF.Min(a, c) - wide && (alongZ ? b.Z0 : b.X0) < MathF.Max(a, c) + wide;
        }
    }

    /// <summary>What has to be seen of a map: the list the 3D world keeps itself equal to.</summary>
    public static class Shown
    {
        public const float LowHeight = 0.9f, BreakerHeight = 1.4f, SwitchHeight = Layout.UsualSwitch;

        private static System.Numerics.Vector3 BoxOf(ItemData item) => Layout.SizeOf(item) is var (w, h, d) ? new(w, h, d) : default;

        public static List<Thing> Things(MapData map, HashSet<int> open)
        {
            var things = new List<Thing>(map.Items.Count + map.WallParts.Count + map.Rooms.Count * 4); // they are big: growing would copy them again and again
            void Add(int floor, Thing thing) => things.Add(floor == 0 ? thing : thing with { Floor = floor, Y = thing.Y + Layout.BaseOf(floor) });
            foreach (WallPart p in map.WallParts)
            {
                if (p.Kind is WallKind.Passage or WallKind.Open) continue;
                if (p.Kind == WallKind.Switch)
                {
                    WallSpot at = Layout.SpotOf(p);
                    Add(p.Floor, new Thing(p.Id, 0, ThingKind.Switch, SwitchStyles.Get(p.Style)?.Id ?? "", false, false, false, false, at.X, Layout.HeightOfSwitch(p), at.Z, (at.Facing - 1) * 90f, 1f, false));
                    continue;
                }
                var (low, high) = Layout.Sides(map, p);
                var kind = p.Kind == WallKind.Window ? ThingKind.Window : p.Kind == WallKind.Door ? ThingKind.Door : p.Kind == WallKind.Closet ? ThingKind.Closet : ThingKind.Breaker;
                Add(p.Floor, new Thing(p.Id, 0, kind, p.Kind == WallKind.Window ? Windows.Get(p.Style).Id : p.Kind == WallKind.Door ? Doors.Get(p.Style)?.Id ?? "" : BreakerStyles.Of(p)?.Id ?? "", p.AlongZ, p.Flip, low != null, high != null, p.X, 0f, p.Z, 0f, 1f, open.Contains(p.Id), default, p.Mirror && !Doors.IsEven(p), p.Kind == WallKind.Window ? new(p.Width, p.Height, p.Sill) : default, Roll: p.Roll, Back: p.Back, Tint: p.Tint, Curtain: Curtains.Get(p.Curtain)?.Asset.Id, CurtainOut: p.CurtainOut));
            }
            (Area, Func<float, float, float>)? known = null; // the shape of the land, worked out once for all of them
            foreach (ItemData i in map.Items) Add(i.Floor, new Thing(i.Id, 0, ThingKind.Item, i.Asset, false, false, false, false, i.X, i.Y + Surroundings.GroundAt(map, i, ref known), i.Z, i.Angle, i.Size, open.Contains(i.Id), Wiring.IsLamp(i.Asset) ? RoomLight.Of(map, i.Glow) : i.Glow, i.Mirror, Barrier.IsBox(i) ? BoxOf(i) : default, i.Stops, 0, Stairs.Is(i) ? new StairLook(map, i) : null, Tint: i.Tint));
            List<WallPart> parts = Layout.GoodParts(map);
            HashSet<RoomData> without = map.Rooms.Exists(r => r.NoSwitch) ? Wiring.Of(map).Where(c => c.Room != null && !c.RoomSwitch).Select(c => c.Room).ToHashSet() : null;
            foreach (RoomData room in map.Rooms)
            {
                if (room.OwnLight) continue;
                if (room.PartOf == 0 && (without == null || !without.Contains(room)))
                {
                    WallSpot spot = Layout.Switch(map, room, parts);
                    Add(room.Floor, new Thing(room.Id, -1, ThingKind.Switch, "", false, false, false, false, spot.X, SwitchHeight, spot.Z, (spot.Facing - 1) * 90f, 1f, false));
                }
                int n = 0;
                foreach (var (x, z) in Layout.Lamps(map, room)) Add(room.Floor, new Thing(room.Id, ++n, ThingKind.Lamp, room.LampStyle ?? "", false, false, false, false, x, Layout.Height, z, 0f, 1f, false, RoomLight.Of(map, room.Glow)));
            }
            return things;
        }

        /// <param name="floor">The floor that is shown; of those below it everything, and of those above nothing. Null: all, for walking.</param>
        /// <param name="yaw">The way the camera looks. Walls that stand between it and a room are cut off.</param>
        /// <param name="peek">For a camera close to the ground: the walls between it and what it looks at aren't there at all.</param>
        public static List<Block> Blocks(MapData map, List<Block> blocks, WallView view, float yaw, int? floor, Peek? peek = null)
        {
            if (floor == null) return blocks;
            var shown = new List<Block>(blocks.Count);
            float lookX = MathF.Sin(yaw * MathF.PI / 180f), lookZ = MathF.Cos(yaw * MathF.PI / 180f);
            foreach (Block b in blocks)
            {
                if (b.Floor > floor || b.Floor < 0 && floor >= 0) continue; // a basement is hidden by the ground
                if (b.Floor < floor) { shown.Add(b); continue; }
                if (b.Kind == BlockKind.Ceiling || peek is { } eye && eye.Hides(b)) continue;
                bool low = b.Kind == BlockKind.Wall && view == WallView.Low;
                if (b.Kind == BlockKind.Wall && view == WallView.Cut)
                {
                    bool alongZ = b.X1 - b.X0 < Layout.Half + 0.001f;
                    float look = alongZ ? lookX : lookZ, step = 0.3f * MathF.Sign(look), x = (b.X0 + b.X1) / 2f, z = (b.Z0 + b.Z1) / 2f;
                    low = MathF.Abs(look) > 0.3f && map.Rooms.Any(r => r.Floor == floor && r.Contains(alongZ ? x + step : x, alongZ ? z : z + step));
                }
                if (!low) shown.Add(b);
                else if (b.Y0 - Layout.BaseOf(b.Floor) < LowHeight) shown.Add(b with { Y1 = LowHeight + Layout.BaseOf(b.Floor) });
            }
            return shown;
        }
    }
}
