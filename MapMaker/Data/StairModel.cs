using System;
using System.Collections.Generic;
using System.Numerics;

namespace MapMaker.Data
{
    /// <summary>A box that bears people: it may slope along the way it goes.</summary>
    /// <param name="From">The middle of its upper side at one end, and "To" at the other one.</param>
    public readonly record struct Ramp(Vector3 From, Vector3 To, float Wide, float Thick);

    /// <summary>
    /// How stairs look and what players bump into, seen from the middle of the staircase and the floor it stands on, but
    /// along the axes of the world: it is already turned. The game's own staircase brings its steps itself.
    /// </summary>
    public sealed class StairModel
    {
        private const float Tread = 0.04f, Nose = 0.02f, Post = 0.03f, Bar = 0.014f, Every = 0.14f;
        public const float RailHigh = 0.95f;

        /// <summary>Wood: the treads.</summary>
        public Model Steps { get; } = new();
        /// <summary>In the look of the walls: what is under them.</summary>
        public Model Sides { get; } = new();
        public Model Railings { get; } = new();
        /// <summary>What is walked on: smooth, as players can't step up.</summary>
        public List<Ramp> Ramps { get; } = new();
        /// <summary>Under the ramps, so that nobody walks into the stairs from beside or behind.</summary>
        public List<SolidBox> Under { get; } = new();
        public List<Ramp> RailWalls { get; } = new();

        /// <param name="rails">See <see cref="Stairs.Rails"/>.</param>
        public StairModel(ItemData item, IEnumerable<Rail> rails)
        {
            var here = new ItemData { Asset = item.Asset, Angle = item.Angle, Mirror = item.Mirror };
            foreach (Flight f in Stairs.Flights(here)) Add(f);
            foreach (Rail r in rails) Add(r);
        }

        private void Add(Flight f)
        {
            Area a = f.Area;
            int steps = Math.Max(1, f.Steps);
            float rise = (f.To - f.From) / steps;
            bool alongZ = f.Way % 2 == 0, back = f.Way >= 2;
            float start = alongZ ? a.Z0 : a.X0, end = alongZ ? a.Z1 : a.X1, run = (end - start) / steps;
            for (int n = 0; n < steps; n++)
            {
                // Half a step lower than a joiner would make them: then the feet on the slope are never far from a tread.
                float top = f.Steps == 0 ? f.To : f.From + (n + 0.5f) * rise;
                float p = back ? end - (n + 1) * run : start + n * run, q = p + run;
                Area s = alongZ ? new Area(a.X0, p, a.X1, q) : new Area(p, a.Z0, q, a.Z1);
                Sides.Box(new Vector3(s.X0, 0f, s.Z0), new Vector3(s.X1, top - Tread, s.Z1));
                float front = f.Steps == 0 ? 0f : Nose;
                if (alongZ) s = back ? s with { Z1 = s.Z1 + front } : s with { Z0 = s.Z0 - front }; else s = back ? s with { X1 = s.X1 + front } : s with { X0 = s.X0 - front };
                Steps.Box(new Vector3(s.X0, top - Tread, s.Z0), new Vector3(s.X1, top, s.Z1));
                float low = f.Steps == 0 ? f.To - 0.05f : f.From + n * rise - 0.05f; // under the lowest point of its piece of slope
                if (low > 0.1f) Under.Add(alongZ ? new SolidBox(a.X0, 0f, p, a.X1, low, q) : new SolidBox(p, 0f, a.Z0, q, low, a.Z1));
            }
            float x = (a.X0 + a.X1) / 2f, z = (a.Z0 + a.Z1) / 2f;
            Vector3 from = alongZ ? new Vector3(x, f.From, back ? a.Z1 : a.Z0) : new Vector3(back ? a.X1 : a.X0, f.From, z), to = alongZ ? new Vector3(x, f.To, back ? a.Z0 : a.Z1) : new Vector3(back ? a.X0 : a.X1, f.To, z);
            Ramps.Add(new Ramp(from, to, alongZ ? a.X1 - a.X0 : a.Z1 - a.Z0, 0.3f));
        }

        private void Add(Rail r)
        {
            // A little to the inside of the edge it is on would need to know the side; it stands on the edge itself.
            Vector3 At(float along, float y) => r.AlongZ ? new Vector3(r.Line, y, along) : new Vector3(along, y, r.Line);
            float FloorAt(float along) => r.Low + (r.High - r.Low) * (along - r.From) / (r.To - r.From);
            Vector3 side = r.AlongZ ? Vector3.UnitX : Vector3.UnitZ, way = r.AlongZ ? Vector3.UnitZ : Vector3.UnitX;
            void Stick(float along, float half, float high) => Railings.Box(At(along, FloorAt(along)) - (side + way) * half, At(along, FloorAt(along)) + (side + way) * half + Vector3.UnitY * high);
            float length = r.To - r.From;
            Stick(r.From + Post, Post, RailHigh + 0.07f);
            Stick(r.To - Post, Post, RailHigh + 0.07f);
            int bars = (int)((length - 0.1f) / Every);
            for (int n = 1; n <= bars; n++) Stick(r.From + length * n / (bars + 1), Bar, RailHigh - 0.02f);
            Railings.Beam(At(r.From, FloorAt(r.From) + RailHigh - 0.04f), At(r.To, FloorAt(r.To) + RailHigh - 0.04f), side * 0.03f, 0.04f);
            RailWalls.Add(new Ramp(At(r.From, FloorAt(r.From) + RailHigh), At(r.To, FloorAt(r.To) + RailHigh), 0.06f, RailHigh));
        }
    }
}
