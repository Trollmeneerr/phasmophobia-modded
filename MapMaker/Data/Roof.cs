using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MapMaker.Data
{
    /// <summary>A model as plain numbers. The texture's place is in metres. Corners go clockwise as Unity wants, seen from the side that shows.</summary>
    public sealed class Model
    {
        public readonly List<Vector3> Points = new(), Normals = new();
        public readonly List<Vector2> Texture = new();
        public readonly List<int> Triangles = new();

        /// <summary>Everything of another one too.</summary>
        public void Add(Model other)
        {
            int first = Points.Count;
            Points.AddRange(other.Points);
            Normals.AddRange(other.Normals);
            Texture.AddRange(other.Texture);
            foreach (int corner in other.Triangles) Triangles.Add(first + corner);
        }

        /// <summary>All six sides.</summary>
        public void Box(Vector3 low, Vector3 high)
        {
            if (high.X - low.X < 0.001f || high.Y - low.Y < 0.001f || high.Z - low.Z < 0.001f) return;
            Vector3 P(int x, int y, int z) => new(x == 0 ? low.X : high.X, y == 0 ? low.Y : high.Y, z == 0 ? low.Z : high.Z);
            for (int n = 0; n < 2; n++)
            {
                float to = n * 2f - 1f;
                Face(Vector3.UnitX * to, P(n, 0, 0), P(n, 0, 1), P(n, 1, 1), P(n, 1, 0));
                Face(Vector3.UnitY * to, P(0, n, 0), P(0, n, 1), P(1, n, 1), P(1, n, 0));
                Face(Vector3.UnitZ * to, P(0, 0, n), P(1, 0, n), P(1, 1, n), P(0, 1, n));
            }
        }

        /// <summary>From one place to another, also up a slope. Its ends stand upright.</summary>
        /// <param name="side">From its middle to its side.</param>
        public void Beam(Vector3 from, Vector3 to, Vector3 side, float high)
        {
            Vector3 up = Vector3.UnitY * high;
            Face(Vector3.UnitY, from - side + up, from + side + up, to + side + up, to - side + up);
            Face(-Vector3.UnitY, from - side, from + side, to + side, to - side);
            Face(side, from + side, from + side + up, to + side + up, to + side);
            Face(-side, from - side, from - side + up, to - side + up, to - side);
            Face(from - to, from - side, from + side, from + side + up, from - side + up);
            Face(to - from, to - side, to + side, to + side + up, to - side + up);
        }

        /// <summary>A flat piece that shows on the side "to" looks at. Slopes have their texture straight up the slope.</summary>
        public void Face(Vector3 to, params Vector3[] corners)
        {
            Vector3 normal = Vector3.Normalize(Vector3.Cross(corners[1] - corners[0], corners[2] - corners[0]));
            if (Vector3.Dot(normal, to) < 0f) { Array.Reverse(corners); normal = -normal; }
            Vector3 across = MathF.Abs(normal.X) > MathF.Abs(normal.Z) ? Vector3.UnitZ : Vector3.UnitX, up = Vector3.Cross(across, normal);
            if (up.Y < 0f || MathF.Abs(up.Y) < 0.001f && up.Z < 0f) up = -up;
            int first = Points.Count;
            foreach (Vector3 p in corners)
            {
                Points.Add(p);
                Normals.Add(normal);
                Texture.Add(new Vector2(Vector3.Dot(p, across), Vector3.Dot(p, up)));
            }
            for (int n = 2; n < corners.Length; n++) Triangles.AddRange(new[] { first, first + n - 1, first + n });
        }
    }

    /// <summary>
    /// A roof over any combination of rectangular rooms. The outline with its eaves is put on a grid of a quarter metre,
    /// on which all rooms fit. Hip: each place is as high as it is far from the edge, which gives ridges and valleys by
    /// itself. Gable: each strip across the house has two slopes, with a wall under them where the next strip is different.
    /// </summary>
    public sealed class Roof
    {
        public const string Flat = "flat", Hip = "hip", Gable = "gable";
        public const float Eaves = 0.5f, Bottom = Layout.Height + 0.1f, Thick = 0.12f;
        private const float Step = 0.25f, Slope = 0.55f, Highest = 3f, Edge = 0.02f;

        /// <summary>What has the tiles, and what has the look of the outer walls: the ends under a gable, and the underside.</summary>
        public readonly Model Tiles = new(), Trim = new();
        /// <summary>The gutters, and the boards along the slopes at the ends of a gable.</summary>
        public readonly Model White = new();
        private readonly float _x0, _z0, _raised;
        private readonly int _w, _d;
        private readonly bool[,] _in; // the squares of the grid under the roof
        private readonly bool[,] _wall; // the squares where the next floor stands
        private readonly bool _gable, _turned;

        /// <summary>The kind and the tiles, as in MapData.Roof: "hip slates".</summary>
        public static (string kind, string look) Parts(string roof)
        {
            string[] words = (roof ?? "").Split(' ', 2);
            return (words[0] is Flat or Hip or Gable ? words[0] : "", words.Length > 1 ? Looks.Roof(words[1]).Id : Looks.RoofTiles[0].Id);
        }

        public static Roof Of(MapData map)
        {
            string kind = Parts(map.Roof).kind;
            if (kind is not (Hip or Gable)) return null;
            // Each floor has a roof on what sticks out from under the next one.
            Roof whole = null;
            for (int floor = 0; floor <= Floors.Highest; floor++)
            {
                var open = map.Rooms.Where(r => r.Floor == floor).SelectMany(r => Floors.Uncovered(map, r)).ToList();
                if (open.Count == 0) continue;
                var part = new Roof(open, map.Rooms.Where(r => r.Floor == floor + 1).Select(Floors.AreaOf).ToList(), Layout.BaseOf(floor), kind == Gable);
                if (whole == null) whole = part;
                else { whole.Tiles.Add(part.Tiles); whole.Trim.Add(part.Trim); whole.White.Add(part.White); }
            }
            return whole;
        }

        /// <param name="without">The walls of the next floor stand there.</param>
        private Roof(List<Area> open, List<Area> without, float raised, bool gable)
        {
            _raised = raised;
            float Down(float v) => MathF.Floor(v / Step + Edge) * Step;
            float Up(float v) => MathF.Ceiling(v / Step - Edge) * Step;
            var over = open.ConvertAll(r => new Area(Down(r.X0 - Eaves), Down(r.Z0 - Eaves), Up(r.X1 + Eaves), Up(r.Z1 + Eaves)));
            (_x0, _z0) = (over.Min(a => a.X0) - Step, over.Min(a => a.Z0) - Step);
            (_w, _d) = (Cells(over.Max(a => a.X1) + Step - _x0), Cells(over.Max(a => a.Z1) + Step - _z0)); // with an empty edge all around
            _in = new bool[_w, _d];
            void Set(Area a, bool roof)
            {
                for (int i = Math.Max(0, Cells(a.X0 - _x0)); i < Math.Min(_w, Cells(a.X1 - _x0)); i++)
                    for (int j = Math.Max(0, Cells(a.Z0 - _z0)); j < Math.Min(_d, Cells(a.Z1 - _z0)); j++) { _in[i, j] = roof; if (!roof) _wall[i, j] = true; }
            }
            foreach (Area a in over) Set(a, true);
            _wall = new bool[_w, _d];
            foreach (Area a in without) Set(a, false);
            (_gable, _turned) = (gable, _d > _w);
            if (gable) Gables(); else Hips();
            Rim();
        }

        private static int Cells(float metres) => (int)MathF.Round(metres / Step);
        private Vector3 At(int i, int j, float up) => new(_x0 + i * Step, Bottom + _raised + Thick + up, _z0 + j * Step);

        private void Hips()
        {
            var far = new int[_w + 1, _d + 1]; // steps to the edge, for each corner of the grid
            for (int i = 1; i < _w; i++)
                for (int j = 1; j < _d; j++) far[i, j] = _in[i, j] && _in[i - 1, j] && _in[i, j - 1] && _in[i - 1, j - 1] ? 9999 : 0;
            for (int i = 1; i < _w; i++)
                for (int j = 1; j < _d; j++) far[i, j] = Math.Min(far[i, j], 1 + Math.Min(Math.Min(far[i - 1, j], far[i, j - 1]), Math.Min(far[i - 1, j - 1], far[i - 1, j + 1])));
            for (int i = _w - 1; i > 0; i--)
                for (int j = _d - 1; j > 0; j--) far[i, j] = Math.Min(far[i, j], 1 + Math.Min(Math.Min(far[i + 1, j], far[i, j + 1]), Math.Min(far[i + 1, j + 1], far[i + 1, j - 1])));
            // A very wide house gets a flat top instead of a tower.
            int most = Cells(Highest / Slope);
            Vector3 P(int i, int j) => At(i, j, Math.Min(far[i, j], most) * Step * Slope);
            (int, int, int, int) Kind(int i, int j) => (Math.Min(far[i, j], most), Math.Min(far[i + 1, j], most), Math.Min(far[i, j + 1], most), Math.Min(far[i + 1, j + 1], most));
            var done = new bool[_w, _d];
            for (int i = 0; i < _w; i++)
                for (int j = 0; j < _d; j++)
                {
                    if (!_in[i, j] || done[i, j]) continue;
                    var kind = Kind(i, j);
                    var (a, b, c, d) = kind;
                    if (a == b && c == d || a == c && b == d)
                    {
                        // Squares beside each other in the same slope become one piece.
                        int i1 = i + 1, j1 = j + 1;
                        if (a == b) while (i1 < _w && _in[i1, j] && !done[i1, j] && Kind(i1, j) == kind) done[i1++, j] = true;
                        else while (j1 < _d && _in[i, j1] && !done[i, j1] && Kind(i, j1) == kind) done[i, j1++] = true;
                        Tiles.Face(Vector3.UnitY, P(i, j), P(i, j1), P(i1, j1), P(i1, j));
                        continue;
                    }
                    // The fold goes between the two corners that differ.
                    if (a != d) { Tiles.Face(Vector3.UnitY, P(i, j), P(i, j + 1), P(i + 1, j + 1)); Tiles.Face(Vector3.UnitY, P(i, j), P(i + 1, j + 1), P(i + 1, j)); }
                    else { Tiles.Face(Vector3.UnitY, P(i, j), P(i, j + 1), P(i + 1, j)); Tiles.Face(Vector3.UnitY, P(i, j + 1), P(i + 1, j + 1), P(i + 1, j)); }
                }
        }

        /// <summary>The ridge runs along the longest side of the house.</summary>
        private void Gables()
        {
            bool turned = _turned; // then x and z change places
            int along = turned ? _d : _w, across = turned ? _w : _d;
            bool In(int i, int j) => i >= 0 && j >= 0 && i < along && j < across && (turned ? _in[j, i] : _in[i, j]);
            Vector3 P(float i, float j, float up) => turned ? new(_x0 + j * Step, Bottom + _raised + Thick + up, _z0 + i * Step) : new(_x0 + i * Step, Bottom + _raised + Thick + up, _z0 + j * Step);
            List<(int from, int to)> Strips(int i)
            {
                var strips = new List<(int, int)>();
                for (int j = 0, start = -1; j <= across; j++)
                {
                    bool here = In(i, j);
                    if (here && start < 0) start = j;
                    if (here || start < 0) continue;
                    strips.Add((start, j));
                    start = -1;
                }
                return strips;
            }
            int widest = Enumerable.Range(0, along).SelectMany(Strips).Select(s => s.to - s.from).DefaultIfEmpty(1).Max();
            float slope = MathF.Min(Slope, Highest / (widest * Step / 2f));
            var open = new Dictionary<(int from, int to), int>();
            for (int i = 0; i <= along; i++)
            {
                var now = i < along ? Strips(i) : new List<(int from, int to)>();
                foreach (var old in open.Keys.Where(s => !now.Contains(s)).ToList()) { Piece(open[old], i, old.from, old.to); open.Remove(old); }
                foreach (var strip in now) open.TryAdd(strip, i);
            }

            void Piece(int i0, int i1, int j0, int j1)
            {
                float middle = (j0 + j1) / 2f, up = (j1 - j0) / 2f * Step * slope;
                Vector3 side = turned ? Vector3.UnitX : Vector3.UnitZ;
                foreach (var (edge, to) in new[] { (j0, -side), (j1, side) })
                {
                    Tiles.Face(to + Vector3.UnitY, P(i0, edge, 0f), P(i0, middle, up), P(i1, middle, up), P(i1, edge, 0f));
                    Trim.Face(-to - Vector3.UnitY, P(i0, edge, -0.01f), P(i0, middle, up - 0.01f), P(i1, middle, up - 0.01f), P(i1, edge, -0.01f));
                }
                Vector3 length = turned ? Vector3.UnitZ : Vector3.UnitX;
                foreach (var (end, inward, to) in new[] { (i0, 1f, -length), (i1, -1f, length) })
                {
                    int next = inward > 0f ? end - 1 : end;
                    // At the end of the house the wall stands under the roof, straight above the outer wall.
                    float wall = Enumerable.Range(j0, j1 - j0).Any(j => In(next, j)) ? 0f : (Eaves - Layout.Half) / Step;
                    float at = end + inward * wall;
                    Trim.Face(to, P(at, j0, 0f), P(at, middle, up), P(at, j1, 0f));
                    if (wall == 0f || Enumerable.Range(j0, j1 - j0).Any(j => turned ? _wall[j, next] : _wall[next, j])) continue;
                    foreach (int edge in new[] { j0, j1 }) White.Beam(P(end, edge, -0.13f) + to * 0.02f, P(end, middle, up - 0.13f) + to * 0.02f, length * 0.02f, 0.15f);
                }
            }
        }

        /// <summary>The edge all around, and the underside of the eaves.</summary>
        private void Rim()
        {
            var down = new Vector3(0f, Thick, 0f);
            for (int way = 0; way < 4; way++)
            {
                bool alongZ = way < 2;
                int step = way % 2 == 0 ? -1 : 1;
                Vector3 to = alongZ ? new(step, 0f, 0f) : new(0f, 0f, step);
                int lines = alongZ ? _w : _d, length = alongZ ? _d : _w;
                bool Edge(int line, int n) => n < length && (alongZ ? _in[line, n] && !_in[line + step, n] : _in[n, line] && !_in[n, line + step]);
                for (int line = 1; line < lines - 1; line++)
                    for (int n = 0; n < length; n++)
                    {
                        if (!Edge(line, n)) continue;
                        int start = n, at = step > 0 ? line + 1 : line;
                        while (Edge(line, n)) n++;
                        Vector3 a = alongZ ? At(at, start, 0f) : At(start, at, 0f), b = alongZ ? At(at, n, 0f) : At(n, at, 0f);
                        Trim.Face(to, a, b, b - down, a - down);
                        if (_gable && alongZ != _turned) continue;
                        // A gutter, but not where the edge lies against a wall of the next floor.
                        bool Against(int m) => alongZ ? _wall[line + step, m] : _wall[m, line + step];
                        for (int m = start; m < n; m++)
                        {
                            if (Against(m)) continue;
                            int g0 = m;
                            while (m < n && !Against(m)) m++;
                            Vector3 p = (alongZ ? At(at, g0, -0.11f) : At(g0, at, -0.11f)) + to * 0.005f, q = (alongZ ? At(at, m, -0.01f) : At(m, at, -0.01f)) + to * 0.105f;
                            White.Box(Vector3.Min(p, q), Vector3.Max(p, q));
                        }
                    }
            }
            for (int i = 0; i < _w; i++)
                for (int j = 0; j < _d; j++)
                {
                    if (!_in[i, j]) continue;
                    int start = j;
                    while (j < _d && _in[i, j]) j++;
                    Trim.Face(-Vector3.UnitY, At(i, start, 0f) - down, At(i, j, 0f) - down, At(i + 1, j, 0f) - down, At(i + 1, start, 0f) - down);
                }
        }

        /// <summary>Near the highest place, at a quarter of the ridge. Null for a roof that is too low for it.</summary>
        public (Model brick, Model cap)? Chimney()
        {
            const float half = 0.3f, look = 0.5f;
            float x1 = Tiles.Points.Max(p => p.X), z1 = Tiles.Points.Max(p => p.Z);
            var places = new List<Vector3>();
            for (float x = Tiles.Points.Min(p => p.X) + 1.25f; x < x1 - 1f; x += look)
                for (float z = Tiles.Points.Min(p => p.Z) + 1.25f; z < z1 - 1f; z += look) places.Add(new Vector3(x, HeightAt(x, z), z));
            if (places.Count == 0) return null;
            float top = places.Max(p => p.Y);
            if (top < Bottom + Thick + 1f) return null;
            places = places.Where(p => p.Y > top - 0.2f).OrderBy(p => p.X + p.Z).ToList();
            Vector3 at = places[places.Count / 4];
            Model brick = new(), cap = new();
            brick.Box(new Vector3(at.X - half, at.Y - 0.6f, at.Z - half), new Vector3(at.X + half, top + 0.7f, at.Z + half));
            cap.Box(new Vector3(at.X - half - 0.05f, top + 0.7f, at.Z - half - 0.05f), new Vector3(at.X + half + 0.05f, top + 0.79f, at.Z + half + 0.05f));
            return (brick, cap);
        }

        /// <summary>How high it is above a place; 0 beside it.</summary>
        public float HeightAt(float x, float z)
        {
            float best = 0f;
            for (int n = 0; n < Tiles.Triangles.Count; n += 3)
            {
                Vector3 a = Tiles.Points[Tiles.Triangles[n]], b = Tiles.Points[Tiles.Triangles[n + 1]], c = Tiles.Points[Tiles.Triangles[n + 2]];
                float whole = (b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z);
                if (MathF.Abs(whole) < 1e-6f) continue;
                float v = ((x - a.X) * (c.Z - a.Z) - (c.X - a.X) * (z - a.Z)) / whole, w = ((b.X - a.X) * (z - a.Z) - (x - a.X) * (b.Z - a.Z)) / whole;
                if (v >= -0.001f && w >= -0.001f && v + w <= 1.001f) best = MathF.Max(best, a.Y + (b.Y - a.Y) * v + (c.Y - a.Y) * w);
            }
            return best;
        }
    }
}
