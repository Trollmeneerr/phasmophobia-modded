using System;
using System.Collections.Generic;

namespace MapMaker.Data
{
    /// <summary>
    /// Something that was moved over the ground: the truck, or everything around the house. The truck: where its middle is.
    /// The surroundings: how far they were moved.
    /// </summary>
    public sealed class MovedData
    {
        public float X { get; set; }
        public float Z { get; set; }
        /// <summary>Quarter turns, clockwise from above.</summary>
        public int Turn { get; set; }
        public MovedData Clone() => (MovedData)MemberwiseClone();
        public override string ToString() => FormattableString.Invariant($"{X} {Z} {Turn}");
    }

    /// <summary>
    /// Where the truck stands, and everything that goes with it. All numbers here are of its usual place, as measured in
    /// Test_Level; <see cref="At(Area)"/> brings them to where it is now. X and Z are the middle of the truck itself.
    /// </summary>
    public readonly record struct TruckPlace(float X, float Z, int Turn)
    {
        /// <summary>Test_Level's own: the truck's back looks east, at the house.</summary>
        public static readonly TruckPlace Usual = new(-4f, 11.49f, 0);

        /// <summary>The truck with some space around it, that nothing may stand in.</summary>
        private static readonly Area UsualSpace = new(-9.5f, 9f, 3f, 14.2f);
        /// <summary>The truck itself.</summary>
        private static readonly Area UsualBody = new(-9.6f, 10.2f, 0.9f, 12.8f);
        /// <summary>What players walk on in the truck; its own sides are just inside this.</summary>
        private static readonly Area UsualInside = new(-9.5f, 9.9f, Behind, 13.1f);
        /// <summary>The light probes that hold the truck's own light.</summary>
        private static readonly Area UsualLit = new(-5.4f, 10.3f, -0.2f, 12.5f);
        /// <summary>Where the opening at its back is, and the middle of that.</summary>
        public const float Behind = 0.3f, Middle = 11.6f;

        public static TruckPlace Of(MapData map) => map?.Truck is { } t ? new TruckPlace(t.X, t.Z, t.Turn & 3) : Usual;

        public bool IsUsual => this == Usual;
        public Area Space => At(UsualSpace);
        public Area Body => At(UsualBody);
        public Area Inside => At(UsualInside);
        public Area Lit => At(UsualLit);

        /// <summary>Degrees, clockwise from above.</summary>
        public float Angle => Turn * 90f;

        /// <summary>From a place as it is beside the truck at its usual place.</summary>
        public (float x, float z) At(float x, float z)
        {
            if (IsUsual) return (x, z);
            var (a, b) = Turned(x - Usual.X, z - Usual.Z, Turn);
            return (X + a, Z + b);
        }

        public Area At(Area a) => IsUsual ? a : Around(At(a.X0, a.Z0), At(a.X1, a.Z1));

        /// <summary>How big something of this size is after the truck's turn.</summary>
        public (float wide, float deep) Sized(float wide, float deep) => (Turn & 1) == 0 ? (wide, deep) : (deep, wide);

        /// <summary>The way its back looks.</summary>
        public (float x, float z) Way => Turned(1f, 0f, Turn);

        public static (float x, float z) Turned(float x, float z, int turn) => (turn & 3) switch { 1 => (z, -x), 2 => (-x, -z), 3 => (-z, x), _ => (x, z) };

        public static Area Around((float x, float z) a, (float x, float z) b) => new(MathF.Min(a.x, b.x), MathF.Min(a.z, b.z), MathF.Max(a.x, b.x), MathF.Max(a.z, b.z));

        /// <summary>For in the map: null when it stands at its usual place.</summary>
        public MovedData Kept() => MathF.Abs(X - Usual.X) < 0.005f && MathF.Abs(Z - Usual.Z) < 0.005f && (Turn & 3) == 0 ? null
            : new MovedData { X = MathF.Round(X * 100f) / 100f, Z = MathF.Round(Z * 100f) / 100f, Turn = Turn & 3 };

        /// <summary>Why the truck can't stand here in this map, or null.</summary>
        public string Problem(MapData map)
        {
            Area space = Space, body = Body, g = Layout.Ground;
            if (body.X0 < g.X0 + 1f || body.X1 > g.X1 - 1f || body.Z0 < g.Z0 + 1f || body.Z1 > g.Z1 - 1f) return "This is outside the plot";
            // At its usual place it may be as close to a house as it always could.
            if (IsUsual) return null;
            var (bx, bz) = At(Behind + 1f, Middle);
            if (bx < g.X0 + 2f || bx > g.X1 - 2f || bz < g.Z0 + 2f || bz > g.Z1 - 2f) return "Players can't get out here: turn it";
            foreach (RoomData r in map.Rooms)
                if (r.Floor >= 0 && Meet(r.Floor == 0 ? space : body, new Area(r.X - Layout.Half, r.Z - Layout.Half, r.East + Layout.Half, r.North + Layout.Half))) return $"{r.Name} is in the way";
            foreach (WallPart part in map.WallParts)
                if (part.Floor == 0 && Layout.ClosetArea(map, part) is { } closet && Meet(space, closet)) return "A closet is in the way";
            foreach (ItemData item in map.Items)
            {
                if (item.Floor != 0 || Catalog.Get(item.Asset) is { } asset && Catalog.IsBackdrop(asset) || !Meet(space, new Area(item.X - 12f, item.Z - 12f, item.X + 12f, item.Z + 12f))) continue;
                if (item.X > body.X0 && item.X < body.X1 && item.Z > body.Z0 && item.Z < body.Z1 || Touches(item, body)) return $"{item.Name ?? Catalog.Get(item.Asset)?.Name ?? "Something"} is in the way";
            }
            return null;
        }

        public bool IsHitBy(ItemData item) => Touches(item, Space);

        /// <summary>Whether any part of a thing is in an area: looked at in steps of a quarter of a metre at most.</summary>
        private static bool Touches(ItemData item, Area area)
        {
            var (w, _, d) = Layout.SizeOf(item);
            int n = Math.Max(1, (int)MathF.Ceiling(w / 0.25f)), m = Math.Max(1, (int)MathF.Ceiling(d / 0.25f));
            var (sin, cos) = MathF.SinCos(item.Angle * MathF.PI / 180f);
            for (int i = 0; i <= n; i++)
                for (int j = 0; j <= m; j++)
                {
                    float a = (i / (float)n - 0.5f) * w, b = (j / (float)m - 0.5f) * d, x = item.X + a * cos + b * sin, z = item.Z + b * cos - a * sin;
                    if (x > area.X0 && x < area.X1 && z > area.Z0 && z < area.Z1) return true;
                }
            return false;
        }

        public static bool Meet(Area a, Area b) => a.X0 < b.X1 && b.X0 < a.X1 && a.Z0 < b.Z1 && b.Z0 < a.Z1;
    }
}
