using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>A simple straight box in a piece of furniture: seen from the middle of its underside, at angle 0 and size 1.</summary>
    public readonly record struct SolidBox(float X0, float Y0, float Z0, float X1, float Y1, float Z1);

    /// <summary>
    /// The boxes players bump into, worked out from the models by Tools/catalog/index_boxes.py. The game's own colliders
    /// follow every bump of a model; a player gets stuck behind those.
    /// </summary>
    public static class Solid
    {
        /// <summary>From here on something is furniture to walk around: players have no step to get over it, and the ghost gets no other way than they do.</summary>
        public const float WalkAround = 0.12f;
        /// <summary>Boxes that start above this height are over everybody's head.</summary>
        public const float OverHead = 1.8f;
        private const float Knee = 0.5f;
        private const float SmallSide = 0.5f, SmallSpace = 0.06f;
        private const float WallThin = 0.15f, WallSmall = 0.12f, MostGround = 4f;
        /// <summary>A poster is as thin as paper; the game's physics wants some thickness.</summary>
        private const float Thinnest = 0.02f;

        /// <summary>The boxes of each piece. An empty row: nothing to bump into, such as a rug.</summary>
        public static Dictionary<string, SolidBox[]> Parse(string text)
        {
            var all = new Dictionary<string, SolidBox[]>(StringComparer.Ordinal);
            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1))
            {
                string[] cells = line.TrimEnd('\r').Split('\t');
                all[cells[0]] = cells[1].Split(';', StringSplitOptions.RemoveEmptyEntries)
                    .Select(b => b.Split(':').Select(v => float.Parse(v, CultureInfo.InvariantCulture)).ToArray())
                    .Select(v => Thick(new SolidBox(v[0], v[1], v[2], v[3], v[4], v[5]))).ToArray();
            }
            return all;
        }

        private static SolidBox Thick(SolidBox b) => b with
        {
            X1 = MathF.Max(b.X1, b.X0 + Thinnest), Y1 = MathF.Max(b.Y1, b.Y0 + Thinnest), Z1 = MathF.Max(b.Z1, b.Z0 + Thinnest)
        };

        internal static Dictionary<string, SolidBox[]> Load()
        {
            using Stream stream = typeof(Solid).Assembly.GetManifestResourceStream("MapMaker.boxes.tsv");
            if (stream == null) return new Dictionary<string, SolidBox[]>(); // the check program for rooms goes without
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd());
        }

        /// <summary>Whether a place in the map is in one of the item's boxes, not counting the outermost centimetre.</summary>
        public static bool Contains(ItemData item, float x, float y, float z)
        {
            if (Barrier.IsBox(item) || Catalog.Get(item.Asset)?.Boxes is not { } boxes) return false;
            return boxes.Any(b => Holds(item, b, (x, y, z)));
        }

        /// <summary>A box of an item as it is in the world before it is turned: mirrored or not.</summary>
        public static SolidBox Mirrored(SolidBox b, ItemData item) => item.Mirror ? b with { X0 = -b.X1, X1 = -b.X0 } : b;
        public static SolidBox Whole(float width, float height, float depth) => new(-width / 2f, 0f, -depth / 2f, width / 2f, height, depth / 2f);
        public static SolidBox Grown(SolidBox b, float s) => new(b.X0 * s, b.Y0 * s, b.Z0 * s, b.X1 * s, b.Y1 * s, b.Z1 * s);

        /// <summary>
        /// The boxes the ghost has to walk around, seen from the item: all that stop a player who walks. In the game's own
        /// houses the ghost also never walks through or on top of furniture that stops players. Not for what can be picked up.
        /// </summary>
        public static IEnumerable<SolidBox> InGhostsWay(ItemData item)
        {
            if (Catalog.Get(item.Asset) is not { } asset || Hideout.Is(item) || Handling.Goes(item)) yield break; // nothing stands there: see Walkable
            var (w, h, d) = Layout.SizeOf(item);
            if (Barrier.Is(item))
            {
                if (Barrier.StopsGhost(item) && item.Y <= OverHead && item.Y + h >= WalkAround) yield return Whole(w, h, d);
                yield break;
            }
            bool stands = asset.Stands == Stands.Floor || asset.Stands == Stands.Top && item.Y < 0.1f || asset.Stands == Stands.Wall && !HugsWall(w, d);
            if (!stands || h < WalkAround || IsSmall(w, h, d)) yield break;
            // Big, and never worked out: it may be something with room inside.
            if (asset.Boxes == null && w * d > MostGround) yield break;
            foreach (SolidBox b in asset.Boxes?.Select(b => Grown(b, item.Size)) ?? new[] { Whole(w, h, d) })
                if (item.Y + b.Y0 <= OverHead && item.Y + b.Y1 >= WalkAround) yield return b;
        }

        /// <summary>How far a place is from what stops somebody who walks, such as the posts of an archway; endlessly far when nothing does.</summary>
        public static float Away(ItemData item, float x, float z)
        {
            if (Catalog.Get(item.Asset)?.Boxes is not { } boxes) return Layout.Away(item, x, z);
            var (right, forward) = Layout.Own(item, x, z);
            float near = float.PositiveInfinity;
            foreach (SolidBox b in boxes)
            {
                if (item.Y + b.Y0 * item.Size > OverHead || item.Y + b.Y1 * item.Size < WalkAround) continue;
                float dx = MathF.Max(0f, MathF.Max(b.X0 * item.Size - right, right - b.X1 * item.Size)), dz = MathF.Max(0f, MathF.Max(b.Z0 * item.Size - forward, forward - b.Z1 * item.Size));
                near = MathF.Min(near, MathF.Sqrt(dx * dx + dz * dz));
            }
            return near;
        }

        /// <summary>A shoe, a toy, a bin: players and the ghost walk past it, or somebody gets stuck behind something they hardly see. It can still be clicked, and things lie on it.</summary>
        public static bool IsSmall(float width, float height, float depth) => MathF.Max(width, MathF.Max(height, depth)) <= SmallSide && width * height * depth <= SmallSpace;
        public static bool IsSmall(ItemData item) { if (Barrier.Is(item)) return false; var (w, h, d) = Layout.SizeOf(item); return IsSmall(w, h, d); }

        /// <summary>
        /// Thin plates where things can stand but the boxes are lower, such as the cushions of a bed: without them a cup
        /// sinks into it. Seen from the item, at size 1.
        /// </summary>
        public static IEnumerable<SolidBox> Plates(Asset asset)
        {
            if (asset.Boxes is not { Length: > 0 } boxes) yield break;
            foreach (Shelf s in asset.Shelves)
            {
                if (s.Area < 0.03f || s.Y < WalkAround || s.Y > 2.2f) continue;
                float x = (s.X0 + s.X1) / 2f, z = (s.Z0 + s.Z1) / 2f, top = 0f;
                foreach (SolidBox b in boxes)
                    if (x >= b.X0 && x <= b.X1 && z >= b.Z0 && z <= b.Z1) top = MathF.Max(top, b.Y0 < s.Y - 0.02f && b.Y1 > s.Y + 0.05f ? float.MaxValue : b.Y1 <= s.Y + 0.05f ? b.Y1 : 0f);
                if (top < s.Y - 0.015f) yield return new SolidBox(s.X0, s.Y - Thinnest, s.Z0, s.X1, s.Y, s.Z1);
            }
        }

        /// <summary>
        /// What a piece gets to bump into, and whether each box is solid. The game lets a player put equipment only on some layers:
        /// a solid one is good for all of it, the other one for a camera or a sensor but not for a crucifix, a book or DOTS.
        /// </summary>
        /// <param name="rests">It stands on furniture.</param>
        public static IEnumerable<(SolidBox box, bool solid)> Parts(ItemData item, Asset asset, bool rests)
        {
            var (w, h, d) = (asset.Width * item.Size, asset.Height * item.Size, asset.Depth * item.Size);
            bool small = IsSmall(w, h, d);
            if (asset.Stands == Stands.Top)
            {
                // On the floor, what is low or small never stops anybody. On furniture nobody walks into it: papers and trays
                // belong to the table, and something big has a top of its own.
                bool low = h <= WalkAround;
                yield return (Whole(w, h, d), rests ? (low || !small) && item.Y <= OverHead : item.Y < 0.1f && !low && !small);
                yield break;
            }
            foreach (SolidBox b in (asset.Boxes ?? Array.Empty<SolidBox>()).Concat(Plates(asset)))
                yield return (Grown(b, item.Size), !small && item.Y + b.Y0 * item.Size <= OverHead && !(asset.Stands == Stands.Wall && HugsWall(w, d)));
        }

        /// <summary>A picture, or a hat on its hook: nobody bumps into it.</summary>
        public static bool HugsWall(float width, float depth) => depth < WallThin || width * depth < WallSmall;

        /// <summary>
        /// Low things in front of a door, such as a bag or a basket. Players can't step over them and the ghost can't
        /// either, so with boxes they would lock up the room.
        /// </summary>
        public static bool InDoorway(MapData map, ItemData item) =>
            item.Y < 0.1f && Layout.SizeOf(item).height < Knee && map.WallParts.Any(p => p.Floor == item.Floor && p.Kind is WallKind.Door or WallKind.Passage && MapCheck.InTheWay(p, item));

        /// <summary>
        /// The furniture with something in it that can be taken out, in a place the boxes would close off. That
        /// furniture keeps the game's own colliders.
        /// </summary>
        public static HashSet<ItemData> Filled(MapData map)
        {
            var filled = new HashSet<ItemData>();
            foreach (ItemData thing in map.Items)
            {
                if (!Handling.CanPickUp(thing)) continue;
                float middle = thing.Y + Layout.SizeOf(thing).height / 2f;
                foreach (ItemData around in map.Items)
                    if (around != thing && around.Floor == thing.Floor && !filled.Contains(around) && Contains(around, thing.X, middle, thing.Z)) filled.Add(around);
            }
            return filled;
        }

        /// <summary>Where the things are that can be taken out of a piece of furniture: their middles on the map, with the height above its floor.</summary>
        public static List<(float x, float y, float z)> PlacesIn(MapData map, ItemData around) =>
            map.Items.Where(i => i != around && i.Floor == around.Floor && Handling.CanPickUp(i)).Select(i => (x: i.X, y: i.Y + Layout.SizeOf(i).height / 2f, z: i.Z)).Where(p => Contains(around, p.x, p.y, p.z)).ToList();

        /// <summary>
        /// Furniture with things in it, as somebody would build it: sides, a back and shelves, and open in front. Many cupboards of the
        /// game that were never meant to open are one solid block, from which nothing could be taken. Seen from the item, at size 1.
        /// </summary>
        public static List<SolidBox> Hollow(ItemData item, IReadOnlyList<(float x, float y, float z)> places)
        {
            var made = new List<SolidBox>();
            if (Catalog.Get(item.Asset) is not { Boxes: { } boxes } asset) return made;
            int front = ((int)MathF.Round(asset.Front / 90f) % 4 + 4) % 4; // 0 north, 1 east, 2 south, 3 west
            foreach (SolidBox b in boxes)
            {
                if (!places.Any(p => Holds(item, b, p))) continue;
                if (front != 0) made.Add(b with { Z0 = b.Z1 - Thinnest });
                if (front != 1) made.Add(b with { X0 = b.X1 - Thinnest });
                if (front != 2) made.Add(b with { Z1 = b.Z0 + Thinnest });
                if (front != 3) made.Add(b with { X1 = b.X0 + Thinnest });
                foreach (Shelf s in asset.Shelves)
                {
                    float x0 = MathF.Max(s.X0, b.X0), x1 = MathF.Min(s.X1, b.X1), z0 = MathF.Max(s.Z0, b.Z0), z1 = MathF.Min(s.Z1, b.Z1);
                    if (x1 - x0 > Thinnest && z1 - z0 > Thinnest && s.Y >= b.Y0 && s.Y <= b.Y1 + 0.05f) made.Add(new SolidBox(x0, s.Y - Thinnest, z0, x1, s.Y, z1));
                }
            }
            return made;
        }

        private static bool Holds(ItemData item, SolidBox b, (float x, float y, float z) place)
        {
            var (right, forward) = Layout.Own(item, place.x, place.z);
            float up = place.y - item.Y, s = item.Size, edge = 0.01f;
            return right > b.X0 * s + edge && right < b.X1 * s - edge && forward > b.Z0 * s + edge && forward < b.Z1 * s - edge && up > b.Y0 * s + edge && up < b.Y1 * s - edge;
        }
    }
}
