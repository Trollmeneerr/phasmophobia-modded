using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

namespace MapMaker.Data
{
    public enum LeafKind { Door, Drawer, Lid, Works }

    /// <summary>
    /// A loose door, drawer or lid of a thing whose model has it, but no script anywhere in the game. Measures are as in
    /// <see cref="Asset"/>: seen from the middle of its underside at angle 0, with the front in the south. "Pivot" is the part's own
    /// zero point, by which it is found. "East": the hinge of a door is on its east side.
    /// </summary>
    public sealed record Leaf(string Asset, LeafKind Kind, bool East, string Part, Vector3 Pivot, Vector3 Low, Vector3 High)
    {
        public Vector3 Size => High - Low;
        public Leaf Mirrored() => this with { East = Kind == LeafKind.Door && !East, Pivot = Flip(Pivot), Low = new(-High.X, Low.Y, Low.Z), High = new(-Low.X, High.Y, High.Z) };
        private static Vector3 Flip(Vector3 v) => new(-v.X, v.Y, v.Z);
    }

    /// <summary>
    /// Makes furniture open that is only a model in the game: the working door of a kitchen cabinet, or the drawer of a dresser,
    /// is put unseen in the place of each loose one and carries it. The list comes from Tools/catalog/leaves.py
    /// </summary>
    public static class Leaves
    {
        private static readonly (Leaf door, Leaf drawer, Dictionary<string, Leaf[]> of, Dictionary<string, Leaf[]> working) Data = Load();
        private static readonly Leaf[] None = Array.Empty<Leaf>();
        /// <summary>What a door has: one for itself and one for fingerprints. A drawer only the first.</summary>
        private const int DoorViews = 2, DrawerViews = 1;
        /// <summary>The unseen one is this much in front, so that it is what a click hits.</summary>
        public const float Before = 0.015f;

        public static IEnumerable<string> Things => Data.of.Keys;
        public static Leaf[] Of(string asset) => asset != null && Data.of.TryGetValue(asset, out Leaf[] all) ? all : None;
        /// <summary>All doors, drawers and lids, also those that open in the game already: what hides the inside.</summary>
        public static IEnumerable<Leaf> Shut(string asset) => asset == null ? None : Data.working.TryGetValue(asset, out Leaf[] all) ? all.Concat(Of(asset)) : Of(asset);
        public static Leaf LenderFor(LeafKind kind) => kind == LeafKind.Drawer ? Data.drawer : Data.door;
        public static int Views(string asset)
        {
            int views = 0;
            foreach (Leaf leaf in Of(asset)) views += leaf.Kind == LeafKind.Drawer ? DrawerViews : DoorViews;
            return views;
        }

        /// <summary>The things of other maps that lend their scripts to this one.</summary>
        public static IEnumerable<string> LendersOf(string asset) => Of(asset).Select(l => LenderFor(l.Kind).Asset).Distinct();

        /// <summary>
        /// How the lender has to lie to carry a leaf: turned by "Turn", its own points moved by "Move" after that, and its door made
        /// bigger by "Grow" around the door's own zero point. All seen from the middle of the thing's underside.
        /// </summary>
        public readonly record struct Fit(Quaternion Turn, Vector3 Move, Vector3 Grow)
        {
            /// <summary>Where a point of the lender's door comes, given its place in the lender.</summary>
            public Vector3 Place(Leaf lender, Vector3 point) => Vector3.Transform(lender.Pivot + (point - lender.Pivot) * Grow, Turn) + Move;
        }

        public static Fit FitOf(Leaf leaf, Leaf lender, float size)
        {
            Vector3 low = leaf.Low * size, high = leaf.High * size, middle = (low + high) / 2f, big = high - low, own = lender.Size;
            // The place that both have in common: the middle of the hinge on the front of the leaf, or the middle of a drawer's front.
            Vector3 from = new(leaf.Kind == LeafKind.Drawer ? (lender.Low.X + lender.High.X) / 2f : lender.Low.X, (lender.Low.Y + lender.High.Y) / 2f, lender.Low.Z), to, grow;
            Quaternion turn = Quaternion.Identity;
            switch (leaf.Kind)
            {
                case LeafKind.Drawer:
                    (to, grow) = (new(middle.X, middle.Y, low.Z - Before), new(big.X / own.X, big.Y / own.Y, size));
                    break;
                case LeafKind.Lid:
                    // Its hinge is at the back, it reaches to the front, and its outside is above.
                    turn = Quaternion.CreateFromRotationMatrix(new Matrix4x4(0f, 0f, -1f, 0f, 1f, 0f, 0f, 0f, 0f, -1f, 0f, 0f, 0f, 0f, 0f, 1f));
                    (to, grow) = (new(middle.X, high.Y + Before, high.Z), new(big.Z / own.X, big.X / own.Y, 1f));
                    break;
                default:
                    // Upside down for the other side, so that it still opens to the front.
                    if (leaf.East) turn = new Quaternion(0f, 0f, 1f, 0f);
                    (to, grow) = (new(leaf.East ? high.X : low.X, middle.Y, low.Z - Before), new(big.X / own.X, big.Y / own.Y, 1f));
                    break;
            }
            return new Fit(turn, to - Vector3.Transform(lender.Pivot + (from - lender.Pivot) * grow, turn), grow);
        }

        private static (Leaf, Leaf, Dictionary<string, Leaf[]>, Dictionary<string, Leaf[]>) Load()
        {
            using Stream stream = typeof(Leaves).Assembly.GetManifestResourceStream("MapMaker.leaves.tsv") ?? throw new InvalidOperationException("leaves.tsv isn't in the mod");
            using var reader = new StreamReader(stream);
            Leaf door = null, drawer = null;
            var all = new List<Leaf>();
            foreach (string line in reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1))
            {
                string[] c = line.TrimEnd('\r').Split('\t');
                Vector3 At(int n) => new(float.Parse(c[n], CultureInfo.InvariantCulture), float.Parse(c[n + 1], CultureInfo.InvariantCulture), float.Parse(c[n + 2], CultureInfo.InvariantCulture));
                bool lends = c[1].StartsWith("lend-", StringComparison.Ordinal);
                var leaf = new Leaf(c[0], Enum.Parse<LeafKind>(lends ? c[1].Substring(5) : c[1], true), c[2] == "e", c[3], At(4), At(7), At(10));
                if (!lends) all.Add(leaf);
                else if (leaf.Kind == LeafKind.Door) door = leaf;
                else drawer = leaf;
            }
            Dictionary<string, Leaf[]> By(bool working) => all.Where(l => l.Kind == LeafKind.Works == working).GroupBy(l => l.Asset).ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
            return (door, drawer, By(false), By(true));
        }
    }
}
