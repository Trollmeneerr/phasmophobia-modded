using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    public enum HitKind { None, Ground, Floor, Wall, Item, Part, /* a switch or lamp the room gets by itself */ Own }

    /// <summary>What is under the mouse. "Id" is the item or wall part; for walls and floors it is their room, or 0.</summary>
    public readonly record struct Hit(HitKind Kind, int Id, Vector3 At, Vector3 Normal, float Away);

    /// <summary>Finds what the mouse points at in the 3D world, from the sizes that the map and the catalogue know.</summary>
    public static class Picker
    {
        /// <summary>A box around something: the middle of its underside, its size and its angle.</summary>
        public readonly record struct Box(Vector3 At, Vector3 Size, float Angle);

        /// <param name="map">Only what is on this floor, and all heights measured from it.</param>
        /// <param name="unseen">Items that aren't shown.</param>
        public static Hit Pick(MapData map, List<Block> blocks, Vector3 from, Vector3 way, int except = 0, int floor = 0, HashSet<int> unseen = null) => Pick(map, floor, map.Items, map.WallParts, blocks, from, way, except, unseen);

        private static Hit Pick(MapData map, int floor, List<ItemData> items, List<WallPart> parts, List<Block> blocks, Vector3 from, Vector3 way, int except = 0, HashSet<int> unseen = null)
        {
            var best = new Hit(HitKind.None, 0, default, default, float.MaxValue);
            void Try(HitKind kind, int id, Box box)
            {
                if (Through(box, from, way, out float away, out Vector3 normal) && away < best.Away) best = new Hit(kind, id, from + way * away, normal, away);
            }
            foreach (Block b in blocks)
                if (b.Kind != BlockKind.Ceiling) Try(b.Kind == BlockKind.Wall ? HitKind.Wall : HitKind.Floor, 0, BoxOf(b));
            if (best.Kind != HitKind.None)
            {
                // The side that was hit belongs to the room in front of it; from outside there is only the room behind.
                Vector3 front = best.At + best.Normal * 0.15f, back = best.At - best.Normal * 0.25f;
                best = best with { Id = (Layout.RoomAt(map, front.X, front.Z, floor) ?? Layout.RoomAt(map, back.X, back.Z, floor))?.Id ?? 0 };
            }
            if (ItemAt(OnGround(map, items), from, way, best.Away, except, unseen) is { } found)
            {
                Try(HitKind.Item, found.Id, BoxOf(found));
                if (best.Id != found.Id || best.Kind != HitKind.Item) // just beside a small thing, or it stands in the box of a big one
                {
                    float away = Vector3.Dot(new Vector3(found.X, found.Y, found.Z) - from, way);
                    best = new Hit(HitKind.Item, found.Id, from + way * away, Vector3.UnitY, away);
                }
            }
            foreach (WallPart part in parts) if (part.Id != except) Try(HitKind.Part, part.Id, part.Kind == WallKind.Window && CutAway(blocks, part) ? SillOf(map, part) : BoxOf(map, part));
            if (best.Kind == HitKind.None && way.Y < -0.001f)
            {
                float away = -from.Y / way.Y;
                Vector3 at = from + way * away;
                Area g = Layout.Ground;
                if (away > 0f && at.X > g.X0 && at.X < g.X1 && at.Z > g.Z0 && at.Z < g.Z1) return new Hit(HitKind.Ground, 0, at, Vector3.UnitY, away);
            }
            return best;
        }

        /// <summary>
        /// The item under the mouse. A box is bigger than the thing in it, so a small thing within the box of a big one wins,
        /// like a book in a bookcase or a chair at a table, unless a shelf of the big one hides it. Next to very small things is close enough.
        /// </summary>
        private static ItemData ItemAt(List<ItemData> items, Vector3 from, Vector3 way, float limit, int except, HashSet<int> unseen)
        {
            var hits = new List<(ItemData item, float near, float past, float size)>();
            foreach (ItemData item in items)
            {
                if (item.Id == except || item.Locked || unseen != null && unseen.Contains(item.Id) || Hideout.Is(item) || Catalog.Get(item.Asset) is { } kind && kind.Aside != default) continue; // mountains: only while the garden is changed
                Vector3 size = BoxOf(item).Size;
                float most = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
                bool hit = Placing.Through(item, size, from, way, out float near, out float past) && near > 0f;
                if (!hit && most < 0.35f)
                {
                    float extra = Math.Clamp(Vector3.Distance(from, new Vector3(item.X, item.Y, item.Z)) * 0.004f, 0f, 0.05f);
                    hit = Placing.Through(item, size + new Vector3(extra * 2f), from, way, out near, out past) && near > 0f;
                }
                if (hit && near < limit) hits.Add((item, near, past, size.X * size.Y * size.Z));
            }
            if (hits.Count == 0) return null;
            var best = hits.MinBy(h => h.near);
            while (true)
            {
                float hidden = best.past;
                if (way.Y < -0.001f && Catalog.Get(best.item.Asset) is { Table: true } asset)
                    foreach (Shelf s in asset.Shelves)
                        if ((best.item.Y + s.Y * best.item.Size - from.Y) / way.Y is var t && t >= best.near - 0.01f && t < hidden && Layout.Own(best.item, from.X + way.X * t, from.Z + way.Z * t) is var (r, f)
                            && r >= s.X0 * best.item.Size && r <= s.X1 * best.item.Size && f >= s.Z0 * best.item.Size && f <= s.Z1 * best.item.Size) hidden = t;
                var within = hits.Where(h => h.size < best.size * 0.6f && h.near <= hidden + 0.02f).ToList();
                if (within.Count == 0) return best.item;
                best = within.MinBy(h => h.near);
            }
        }

        /// <summary>
        /// Where the item on the mouse goes: the wall, shelf or floor that is pointed at, through all other furniture. What hangs
        /// away from a wall or from the ceiling goes at its own height, so that it stays under the mouse. Null: into the sky.
        /// </summary>
        /// <param name="exactly">Nothing pulls: what hangs on a wall can be taken off it, and openings don't matter.</param>
        public static Aim? AimFor(MapData map, List<ItemData> others, List<Block> blocks, Vector3 from, Vector3 way, ItemData item, bool exactly = false)
        {
            Stands stands = Catalog.Get(item.Asset)?.Stands ?? Stands.Floor;
            Hit hit = Pick(map, item.Floor, new List<ItemData>(), new List<WallPart>(), blocks, from, way);
            float far = hit.Kind == HitKind.None ? 200f : hit.Away;
            bool anywhere = !exactly && InOpening.MayBeAnywhere(item);
            if (anywhere && WindowAt(map, item.Floor, blocks, hit, from, way) is { } window) return window;
            Aim? onto = Placing.ShelfAt(others, item, from, way, far);
            if (Placing.BesideAt(others, item, from, way, far, onto) is { } beside) return beside;
            if (onto is { } shelf) return shelf;
            WallSide? wall = hit.Kind == HitKind.Wall && stands != Stands.Ceiling ? WallAt(map, item.Floor, hit, way) : null;
            if ((wall == null || exactly && stands == Stands.Wall) && stands is Stands.Wall or Stands.Ceiling && AtHeight(from, way, item.Y, out Vector3 at)
                && (wall is not { } near || IsOff(near, item, at))) return InPassage(new Aim(at.X, at.Z));
            return hit.Kind == HitKind.None ? null : InPassage(new Aim(hit.At.X, hit.At.Z, wall, High: hit.Kind == HitKind.Wall && hit.Normal.Y != 0f ? null : hit.At.Y));

            Aim InPassage(Aim aim) => anywhere && InOpening.At(map, item.Floor, aim.X, aim.Z, false) is { } hole ? aim with { Wall = null, Opening = hole } : aim;
        }

        /// <summary>It is before the wall and not just against it, nor behind it.</summary>
        private static bool IsOff(WallSide wall, ItemData item, Vector3 at)
        {
            float away = wall.Away(at.X, at.Z) - wall.Of(Layout.Footprint(item)).deep / 2f;
            return away > 0.05f;
        }

        /// <summary>The window that is pointed at, for what may stand in it. Of a wall that is cut away it is the top, for its low part means the wall.</summary>
        private static Aim? WindowAt(MapData map, int floor, List<Block> blocks, Hit hit, Vector3 from, Vector3 way)
        {
            Aim? best = null;
            float far = hit.Kind == HitKind.None ? 200f : hit.Away + 0.06f;
            foreach (WallPart part in map.WallParts)
            {
                if (part.Kind != WallKind.Window || part.Floor != floor) continue;
                if (CutAway(blocks, part))
                {
                    if (hit.Kind != HitKind.Wall || hit.Normal.Y <= 0f || InOpening.At(map, floor, hit.At.X, hit.At.Z, true) != part) continue;
                    return new Aim(hit.At.X, hit.At.Z, Opening: part);
                }
                if (!Through(BoxOf(map, part), from, way, out float away, out _) || away >= far) continue;
                // Where the line goes through the middle of the wall: there the thing will stand.
                float ahead = part.AlongZ ? way.X : way.Z, to = MathF.Abs(ahead) > 0.05f ? (part.Line - (part.AlongZ ? from.X : from.Z)) / ahead : away, half = Layout.WidthOf(part) / 2f;
                float along = Math.Clamp(part.AlongZ ? from.Z + way.Z * to : from.X + way.X * to, part.At - half, part.At + half);
                (far, best) = (away, part.AlongZ ? new Aim(part.Line, along, Opening: part) : new Aim(along, part.Line, Opening: part));
            }
            return best;
        }

        /// <summary>The way over the wall whose top was hit: across it and away from the camera. A wall that the camera looks along is crossed to the side of its top that was hit.</summary>
        private static Vector3 Over(MapData map, int floor, Vector3 at, Vector3 way)
        {
            float nearX = 0.12f, nearZ = 0.12f, offX = 0f, offZ = 0f;
            foreach (RoomData r in map.Rooms)
            {
                if (r.Floor != floor) continue;
                if (at.Z > r.Z - 0.12f && at.Z < r.North + 0.12f) { Try(at.X - r.X, ref nearX, ref offX); Try(at.X - r.East, ref nearX, ref offX); }
                if (at.X > r.X - 0.12f && at.X < r.East + 0.12f) { Try(at.Z - r.Z, ref nearZ, ref offZ); Try(at.Z - r.North, ref nearZ, ref offZ); }
            }
            bool alongZ = nearX < 0.12f, alongX = nearZ < 0.12f;
            // In a corner, or when it's no wall of a room: as the camera looks.
            if (alongZ == alongX) (alongZ, offX, offZ) = (MathF.Abs(way.X) > MathF.Abs(way.Z), 0f, 0f);
            float ahead = alongZ ? way.X : way.Z, off = alongZ ? offX : offZ, sign = MathF.Abs(ahead) < 0.1f && off != 0f ? MathF.Sign(off) : ahead < 0f ? -1f : 1f;
            return alongZ ? new Vector3(sign, 0f, 0f) : new Vector3(0f, 0f, sign);

            static void Try(float off, ref float near, ref float best) { if (MathF.Abs(off) < near) (near, best) = (MathF.Abs(off), off); }
        }

        /// <summary>The side of the wall that was hit: of a room, or the outside of the house. On top of a low wall that is the room behind it.</summary>
        private static WallSide? WallAt(MapData map, int floor, Hit hit, Vector3 way)
        {
            Vector3 to = hit.Normal.Y == 0f ? -hit.Normal : Over(map, floor, hit.At, way);
            Vector3 front = hit.At - to * 0.25f, back = hit.At + to * 0.25f;
            int Side(Vector3 v) => MathF.Abs(v.X) > MathF.Abs(v.Z) ? v.X > 0f ? 1 : 3 : v.Z > 0f ? 0 : 2;
            if (hit.Normal.Y == 0f && Layout.RoomAt(map, front.X, front.Z, floor) is { } room) return Whole(room, Side(to));
            if (hit.Normal.Y == 0f)
            {
                int side = Side(-to);
                float along = side % 2 == 1 ? hit.At.Z : hit.At.X, line = side % 2 == 1 ? hit.At.X : hit.At.Z;
                foreach (WallSide outer in Placing.OutsideWalls(map, floor))
                    if (outer.Side == side && MathF.Abs(outer.Line - line) < 0.2f && along >= outer.Start - 0.15f && along <= outer.End + 0.15f) return outer;
            }
            if (Layout.RoomAt(map, back.X, back.Z, floor) is { } behind) return Whole(behind, Side(-to));
            return Layout.RoomAt(map, front.X, front.Z, floor) is { } before ? Whole(before, Side(to)) : null;

            WallSide? Whole(RoomData tile, int side) => Shape.IsJoined(map, tile) ? Placing.WallOn(map, tile, side, new ItemData { X = hit.At.X, Z = hit.At.Z, Floor = floor }) : new WallSide(tile, side);
        }

        /// <summary>Where a line of sight goes through a height.</summary>
        /// <param name="far">Further away it is as good as in the sky.</param>
        public static bool AtHeight(Vector3 from, Vector3 way, float height, out Vector3 at, float far = 200f)
        {
            at = default;
            if (MathF.Abs(way.Y) < 0.02f) return false;
            float away = (height - from.Y) / way.Y;
            if (away <= 0f || away > far) return false;
            at = from + way * away;
            return true;
        }

        private static Box BoxOf(Block b) => new(new Vector3((b.X0 + b.X1) / 2f, b.Y0, (b.Z0 + b.Z1) / 2f), new Vector3(b.X1 - b.X0, b.Y1 - b.Y0, b.Z1 - b.Z0), 0f);

        /// <summary>Things that stand far from the garden stand higher, as the land does. The list itself when there are none.</summary>
        private static List<ItemData> OnGround(MapData map, List<ItemData> items)
        {
            List<ItemData> raised = null;
            (Area, Func<float, float, float>)? known = null; // every frame: worked out once for all of them
            for (int n = 0; n < items.Count; n++)
            {
                float y = Surroundings.GroundAt(map, items[n], ref known);
                if (y == 0f) continue;
                raised ??= new List<ItemData>(items);
                raised[n] = items[n].Clone();
                raised[n].Y += y;
            }
            return raised ?? items;
        }

        /// <summary>Where it is seen. A mountain is clicked in its middle: the box around all of it would be over the house too.</summary>
        public static Box BoxOf(MapData map, ItemData item) => Catalog.Get(item.Asset) is { } asset && asset.Aside != default ? Mountain(asset, item.X, item.Z, item.Angle, item.Size, item.Mirror)
            : BoxOf(item) is var box ? box with { At = box.At + new Vector3(0f, Surroundings.GroundAt(map, item), 0f) } : default;

        private static Box Mountain(Asset asset, float x, float z, float angle, float size, bool mirror)
        {
            var (sin, cos) = MathF.SinCos(angle * MathF.PI / 180f);
            float ax = asset.Aside.X * size * (mirror ? -1f : 1f), az = asset.Aside.Y * size;
            return new Box(new Vector3(x + ax * cos + az * sin, 0f, z + az * cos - ax * sin), new Vector3(asset.Whole.X * 0.4f, asset.Whole.Y * 0.5f, asset.Whole.Z * 0.4f) * size, angle);
        }

        /// <summary>Around a piece that came by itself.</summary>
        public static Box BoxOf(Placed p)
        {
            Asset a = Surroundings.Piece(p.Asset);
            if (a.Aside == default) return new Box(new Vector3(p.X, p.Y, p.Z), new Vector3(MathF.Max(a.Width, 0.5f), Catalog.IsBackground(a) ? a.Height : MathF.Min(a.Height, 4f), MathF.Max(a.Depth, 0.5f)) * p.Size, p.Angle);
            var (x, z) = FootOf(p);
            return Mountain(a, x, z, p.Angle, p.Size, false);
        }

        /// <summary>Where it would stand as a thing of the map.</summary>
        public static (float x, float z) FootOf(Placed p)
        {
            Asset a = Surroundings.Piece(p.Asset);
            var (sin, cos) = MathF.SinCos(p.Angle * MathF.PI / 180f);
            return (p.X - (a.Aside.X * cos + a.Aside.Y * sin) * p.Size, p.Z - (a.Aside.Y * cos - a.Aside.X * sin) * p.Size);
        }

        public static Box BoxOf(ItemData item)
        {
            var (w, h, d) = Layout.SizeOf(item);
            return new Box(new Vector3(item.X, item.Y, item.Z), new Vector3(MathF.Max(w, 0.06f), MathF.Max(h, 0.05f), MathF.Max(d, 0.06f)), item.Angle);
        }

        public static Box BoxOf(MapData map, WallPart part)
        {
            float wide = Layout.WidthOf(part), l0 = -0.12f, l1 = 0.12f, y = 0f, high = Layout.DoorHeight;
            if (part.Kind == WallKind.Window) (_, high, y) = Windows.SizeOf(part);
            if (part.Kind is WallKind.Passage or WallKind.Open) high = 0.12f; // only its sill: the room behind it can be clicked through it
            if (part.Kind == WallKind.Breaker) (l0, l1, y, high) = (part.Flip ? 0.08f : -0.28f, part.Flip ? 0.28f : -0.08f, Shown.BreakerHeight - 0.38f, 0.7f);
            if (BreakerStyles.Of(part) is { } box) (y, high) = (box.Bottom, box.Asset.Height);
            // Bigger than it is, or it would be hard to click.
            if (part.Kind == WallKind.Switch) (l0, l1, wide, y, high) = (part.Flip ? 0.09f : -0.15f, part.Flip ? 0.15f : -0.09f, 0.16f, Layout.HeightOfSwitch(part) - 0.11f, 0.22f);
            if (part.Kind == WallKind.Closet)
            {
                wide = Layout.ClosetWidth;
                if (Layout.Sides(map, part).high == null) l1 = Layout.ClosetDepth; else l0 = -Layout.ClosetDepth;
            }
            float line = part.Line + (l0 + l1) / 2f;
            return part.AlongZ ? new Box(new Vector3(line, y, part.At), new Vector3(l1 - l0, high, wide), 0f) : new Box(new Vector3(part.At, y, line), new Vector3(wide, high, l1 - l0), 0f);
        }

        /// <summary>True when the wall above this window is not shown, because it would hide the room behind it.</summary>
        private static bool CutAway(List<Block> blocks, WallPart part)
        {
            float x = part.X, z = part.Z, over = Layout.Height - 0.02f;
            return !blocks.Any(b => b.Kind == BlockKind.Wall && b.Y1 > over && x > b.X0 - 0.15f && x < b.X1 + 0.15f && z > b.Z0 - 0.15f && z < b.Z1 + 0.15f);
        }

        /// <summary>A window in a wall that is cut away is clicked at its sill: the glass lets the mouse through to the room.</summary>
        private static Box SillOf(MapData map, WallPart part)
        {
            Box all = BoxOf(map, part);
            return all with { At = all.At with { Y = MathF.Min(all.At.Y, Shown.LowHeight) - 0.25f }, Size = all.Size with { Y = 0.25f } };
        }

        public static Vector3[] Corners(Box box, float extra = 0f)
        {
            var (sin, cos) = MathF.SinCos(box.Angle * MathF.PI / 180f);
            var corners = new Vector3[8];
            for (int n = 0; n < 8; n++)
            {
                float x = ((n & 1) == 0 ? -1f : 1f) * (box.Size.X / 2f + extra), z = ((n & 2) == 0 ? -1f : 1f) * (box.Size.Z / 2f + extra);
                corners[n] = box.At + new Vector3(x * cos + z * sin, (n & 4) == 0 ? -extra : box.Size.Y + extra, z * cos - x * sin);
            }
            return corners;
        }

        public static bool Through(Box box, Vector3 from, Vector3 way, out float away, out Vector3 normal)
        {
            var (sin, cos) = MathF.SinCos(box.Angle * MathF.PI / 180f);
            Vector3 d = from - box.At;
            Span<float> at = stackalloc float[] { d.X * cos - d.Z * sin, d.Y - box.Size.Y / 2f, d.X * sin + d.Z * cos };
            Span<float> go = stackalloc float[] { way.X * cos - way.Z * sin, way.Y, way.X * sin + way.Z * cos };
            Span<float> half = stackalloc float[] { box.Size.X / 2f, box.Size.Y / 2f, box.Size.Z / 2f };
            float near = float.MinValue, far = float.MaxValue;
            int side = 1;
            (away, normal) = (0f, Vector3.UnitY);
            for (int n = 0; n < 3; n++)
            {
                if (MathF.Abs(go[n]) < 1e-6f) { if (MathF.Abs(at[n]) > half[n]) return false; continue; }
                float t0 = (-half[n] - at[n]) / go[n], t1 = (half[n] - at[n]) / go[n];
                if (t0 > t1) (t0, t1) = (t1, t0);
                if (t0 > near) (near, side) = (t0, n);
                far = MathF.Min(far, t1);
            }
            if (near > far || near <= 0f) return false; // missed, behind, or the camera is inside it
            float sign = -MathF.Sign(go[side]);
            normal = side == 0 ? new Vector3(cos, 0f, -sin) * sign : side == 1 ? new Vector3(0f, sign, 0f) : new Vector3(sin, 0f, cos) * sign;
            away = near;
            return true;
        }
    }
}
