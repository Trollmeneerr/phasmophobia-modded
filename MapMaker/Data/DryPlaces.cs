using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace MapMaker.Data
{
    /// <summary>
    /// Where rain and snow can't come. The game's weather asks a small 3D picture of the house: for each place how far it is
    /// to the outer side of the house, as a part of the picture's size, and below zero inside.
    /// </summary>
    public sealed class DryPlaces
    {
        public const int Side = 80;
        private const float Top = Layout.Height + 0.25f, Deep = 3f, Wall = Layout.Half + 0.05f;

        public readonly float X, Y, Z, Size;
        /// <summary>First x, then y, then z.</summary>
        public readonly float[] Far = new float[Side * Side * Side];

        public DryPlaces(MapData map)
        {
            var rooms = map.Rooms.Select(r => (x: r.MiddleX, z: r.MiddleZ, w: r.Width / 2f + Wall, d: r.Depth / 2f + Wall, low: Layout.BaseOf(r.Floor) - Deep, high: Layout.BaseOf(r.Floor) + Top))
                // Closets stick out of the house; it would rain on whoever hides there.
                .Concat(map.WallParts.Select(p => (part: p, area: Layout.ClosetArea(map, p))).Where(c => c.area != null).Select(c => (x: (c.area.Value.X0 + c.area.Value.X1) / 2f, z: (c.area.Value.Z0 + c.area.Value.Z1) / 2f,
                    w: (c.area.Value.X1 - c.area.Value.X0) / 2f + Wall, d: (c.area.Value.Z1 - c.area.Value.Z0) / 2f + Wall, low: Layout.BaseOf(c.part.Floor) - Deep, high: Layout.BaseOf(c.part.Floor) + Top))).ToArray();
            float x0 = map.Rooms.Min(r => r.X), x1 = map.Rooms.Max(r => r.East), z0 = map.Rooms.Min(r => r.Z), z1 = map.Rooms.Max(r => r.North);
            float top = MathF.Max(Top, rooms.Max(r => r.high)), half = (Top + Deep) / 2f;
            (X, Y, Z, Size) = ((x0 + x1) / 2f, top / 2f, (z0 + z1) / 2f, MathF.Max(MathF.Max(x1 - x0, z1 - z0), top) + 6f);
            Parallel.For(0, Side, k =>
            {
                for (int j = 0; j < Side; j++)
                    for (int i = 0; i < Side; i++)
                    {
                        float x = Place(i, X), y = Place(j, Y), z = Place(k, Z), best = float.MaxValue;
                        foreach (var r in rooms)
                        {
                            float dx = MathF.Abs(x - r.x) - r.w, dy = MathF.Abs(y - (r.low + r.high) / 2f) - half, dz = MathF.Abs(z - r.z) - r.d;
                            float ox = MathF.Max(dx, 0f), oy = MathF.Max(dy, 0f), oz = MathF.Max(dz, 0f);
                            best = MathF.Min(best, MathF.Sqrt(ox * ox + oy * oy + oz * oz) + MathF.Min(MathF.Max(dx, MathF.Max(dy, dz)), 0f));
                        }
                        Far[i + Side * (j + Side * k)] = best / Size;
                    }
            });
        }

        /// <summary>
        /// The size to give to the weather. The game's snow turns its picture half around, which can't be set: a size below zero along x and z
        /// turns it back, as in Edgefield. Without that the house lay backwards, and it snowed in the rooms that this left open.
        /// </summary>
        public (float x, float y, float z) SizeFor(bool turnsItself) => turnsItself ? (-Size, Size, -Size) : (Size, Size, Size);

        private float Place(int n, float middle) => middle + ((n + 0.5f) / Side - 0.5f) * Size;

        /// <summary>What the weather finds at a place, in metres. For the tests.</summary>
        public float At(float x, float y, float z)
        {
            int N(float v, float middle) => Math.Clamp((int)MathF.Floor(((v - middle) / Size + 0.5f) * Side), 0, Side - 1);
            return Far[N(x, X) + Side * (N(y, Y) + Side * N(z, Z))] * Size;
        }
    }
}
