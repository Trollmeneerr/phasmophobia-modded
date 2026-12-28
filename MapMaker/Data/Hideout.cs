using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>When a part of an own hiding place is there: always, only while players can hide in it, or only when the game blocked it.</summary>
    public enum HideState { Always, Open, Blocked }

    /// <summary>
    /// A hiding place that somebody made. It is an area where players hide (a "box", as it has a height), as an item of the map; its
    /// parts are the items that name it, and in the editor those are the ones that were put down in it. In a match the difficulty decides whether it is open or blocked, as for the game's own: Tools/HOW-HIDING.md
    /// </summary>
    public static class Hideout
    {
        public const float Widest = 6f, LeastWide = 0.5f, LeastDeep = 0.4f, LeastHigh = 0.5f;
        private const float Deep = 0.8f, High = 2f, MostGap = 1.5f, LeastGap = 0.35f;

        internal static readonly Asset Asset = new(Catalog.Hideout, "Empty hiding spot", "Hiding places", "", 1.2f, High, Deep, 0f, 0f, 0f, 0f, 0) { Stands = Stands.Floor };

        public static bool Is(ItemData item) => item.Asset == Catalog.Hideout;
        public static float[] Sized(float width, float height, float depth)
        {
            static float Part(float value, float least, float most) => float.IsFinite(value) ? Math.Clamp(MathF.Round(value * 100f) / 100f, least, most) : 1f;
            return new[] { Part(width, LeastWide, Widest), Part(height, LeastHigh, Layout.Height), Part(depth, LeastDeep, Widest) };
        }

        /// <summary>A new one, before it is scaled.</summary>
        public static float[] First => Sized(2f, High, 1.2f);

        // ── Its area ────────────────────────────────────────────────────────────

        /// <summary>A side (one of both is 0) or corner goes to this place, and the opposite one stays.</summary>
        /// <param name="walls">It stops at a wall of the room when it comes close to that.</param>
        public static void Stretch(MapData map, ItemData box, int right, int forward, float x, float z, float step, bool walls)
        {
            var (w, h, d) = Layout.SizeOf(box);
            var (r, f) = Layout.Own(box, x, z);
            RoomData room = walls ? Layout.RoomAt(map, box) : null;
            float Side(int way, float to, float was, bool across)
            {
                if (way == 0) return was;
                float size = MathF.Round((way * to + was / 2f) / step) * step;
                float looks = box.Angle + (across ? way * 90f : way > 0 ? 0f : 180f), off = MathF.IEEERemainder(looks, 90f);
                if (room != null && MathF.Abs(off) < 1f)
                {
                    var (ex, ez) = Placing.InWorld(box, across ? way * (size - was / 2f) : 0f, across ? 0f : way * (size - was / 2f));
                    int side = ((int)MathF.Round(looks / 90f) % 4 + 4) % 4;
                    float away = new WallSide(room, side).Away(ex, ez);
                    var (sin, cos) = MathF.SinCos(looks * MathF.PI / 180f);
                    if (MathF.Abs(away) < NearWall && !Shape.Together(Layout.RoomAt(map, ex + sin * 0.4f, ez + cos * 0.4f, box.Floor), room)) size += away;
                }
                return size;
            }
            box.Box = Sized(Side(right, r, w, true), h, Side(forward, f, d, false));
            (box.X, box.Z) = Placing.InWorld(box, right * (box.Box[0] - w) / 2f, forward * (box.Box[2] - d) / 2f);
        }
        private const float NearWall = 0.15f;

        /// <summary>Lamps on the ceiling hang over it, and never in it.</summary>
        private static bool MayEnter(ItemData item) => CantJoin(item) == null && Catalog.Get(item.Asset)?.Stands != Stands.Ceiling;

        /// <summary>The spot that something stands in with its middle: its own when it is still in that, or else the smallest.</summary>
        private static ItemData Under(IReadOnlyList<ItemData> items, ItemData item)
        {
            ItemData best = null;
            foreach (ItemData box in items)
            {
                if (!Is(box) || box.Floor != item.Floor || !Layout.Covers(box, item.X, item.Z)) continue;
                if (box.Id == item.Hide) return box;
                if (best == null || Layout.SizeOf(box) is var (w, _, d) && Layout.SizeOf(best) is var (bw, _, bd) && w * d < bw * bd) best = box;
            }
            return best;
        }

        /// <summary>After something was moved: in a spot it belongs to that, with what stands on it, and outside it doesn't any more.</summary>
        /// <param name="before">How everything was; null for something new.</param>
        /// <param name="blocked">Of which spots the blocked version is shown: then it is only there in that.</param>
        public static void Cross(List<ItemData> items, ItemData item, List<ItemData> before, Func<int, bool> blocked)
        {
            if (!MayEnter(item)) return;
            ItemData to = Under(items, item);
            if ((to?.Id ?? 0) == item.Hide) return;
            // Older maps have parts that always stood outside it.
            if (to == null && before != null && before.Find(o => o.Id == item.Id) is { } was && before.Find(o => o.Id == item.Hide) is { } box && !Layout.Covers(box, was.X, was.Z)) return;
            Join(items, item, to, to != null && blocked(to.Id));
        }

        /// <summary>A new spot, or one that was scaled, takes in what stands in it now and didn't before. Not what hangs on a wall, and no rugs.</summary>
        public static void TakeIn(List<ItemData> items, ItemData box, ItemData before)
        {
            foreach (ItemData o in items)
                if (o.Hide == 0 && !o.Locked && o.Floor == box.Floor && MayEnter(o) && !Placing.IsFlat(o) && Catalog.Get(o.Asset)?.Stands != Stands.Wall && Layout.Covers(box, o.X, o.Z) && (before == null || !Layout.Covers(before, o.X, o.Z))) Join(items, o, box, false);
        }

        private static void Join(List<ItemData> items, ItemData item, ItemData box, bool blocked)
        {
            foreach (ItemData o in Placing.Riders(items, item).Append(item))
                if (MayEnter(o)) (o.Hide, o.Only, o.Turned) = (box?.Id ?? 0, blocked && MayDiffer(o) ? HideState.Blocked : HideState.Always, 0f);
        }

        // ── Its parts ───────────────────────────────────────────────────────────

        public static List<ItemData> PartsOf(IReadOnlyList<ItemData> items, int box)
        {
            var parts = new List<ItemData>();
            foreach (ItemData o in items) if (o.Hide == box) parts.Add(o);
            return parts;
        }

        /// <summary>The box of the place that something is a part of, or null.</summary>
        public static ItemData BoxOf(MapData map, ItemData part)
        {
            if (part.Hide != 0) foreach (ItemData o in map.Items) if (o.Id == part.Hide) return o;
            return null;
        }

        /// <summary>All that goes along with the box: its parts, and what stands on those.</summary>
        public static List<ItemData> Along(IReadOnlyList<ItemData> items, ItemData box)
        {
            List<ItemData> along = PartsOf(items, box.Id);
            for (int n = 0, own = along.Count; n < own; n++) foreach (ItemData o in Placing.Riders(items, along[n])) if (o != box && !along.Contains(o)) along.Add(o);
            return along;
        }

        /// <summary>Why something can't be a part, or null. The game's own hiding places have their own two versions, and stairs join two floors.</summary>
        public static string CantJoin(ItemData item) => Is(item) || Catalog.Get(item.Asset)?.Hides == true ? "A hiding place can't be in another one" : Stairs.Is(item) ? "Stairs can't be a part of a hiding spot" : null;

        /// <summary>
        /// Whether it can be there in only one of both states. What the game keeps track of for all players can't come and go: what
        /// is picked up, lamps with their switches, and the cupboards of Test_Level itself. What else works is only decoration then.
        /// </summary>
        public static bool MayDiffer(ItemData item) => Catalog.Get(item.Asset) is { Loose: false } asset && !Wiring.IsLamp(item.Asset) && (asset.Views == 0 || asset.Pack != "" && Works.Get(item.Asset) != null) && CantJoin(item) == null;

        /// <summary>Something can be seen of it when the game blocks it.</summary>
        public static bool CanBlock(MapData map, ItemData box) => map.Items.Exists(o => o.Hide == box.Id && (o.Only != HideState.Always || Turns(o)));

        /// <summary>Nothing is put in it when it is blocked, so an invisible wall has to keep players out, as in front of the game's own locked wardrobes. Ask it of the map itself, not after <see cref="Spread"/>.</summary>
        public static bool NeedsWall(MapData map, ItemData box) => !map.Items.Exists(o => o.Hide == box.Id && o.Only == HideState.Blocked);

        // ── Turning when it is blocked ──────────────────────────────────────────

        public const float UsualTurn = 90f;

        /// <summary>It is there in both states, but stands turned when the game blocked the place.</summary>
        public static bool Turns(ItemData item) => item.Turned != 0f && item.Hide != 0 && item.Only == HideState.Always;
        public static bool MayTurn(ItemData item) => item.Hide != 0 && item.Only == HideState.Always && MayDiffer(item);

        /// <summary>How far something is turned, from more than -180 up to 180; 0 is not.</summary>
        public static float Turn(float by) => float.IsFinite(by) ? MathF.Round(MathF.IEEERemainder(by, 360f) * 100f) / 100f is var turn && turn <= -180f ? 180f : turn : 0f;

        /// <summary>The part that is turned, or else the biggest that can be; null when there is none.</summary>
        public static ItemData Turner(IReadOnlyList<ItemData> items, int box)
        {
            ItemData best = null;
            float most = -1f;
            foreach (ItemData o in items)
            {
                if (o.Hide != box || !MayTurn(o)) continue;
                if (Turns(o)) return o;
                var (w, h, d) = Layout.SizeOf(o);
                float big = w * h * d * (o.Y < 0.005f ? 1f : 0.01f); // rather what stands on the floor
                if (big > most) (best, most) = (o, big);
            }
            return best;
        }

        /// <summary>The same list with copies, with the same numbers, for what is turned in these places and for the parts that stand on that.</summary>
        internal static List<ItemData> Turned(List<ItemData> items, Func<int, bool> blocked)
        {
            List<ItemData> now = null;
            for (int n = 0; n < items.Count; n++)
            {
                if (!Turns(items[n]) || !blocked(items[n].Hide)) continue;
                now ??= new List<ItemData>(items);
                ItemData was = now[n], turned = was.Clone();
                turned.Angle = Layout.Degrees(was.Angle + was.Turned);
                var riders = Placing.Riders(now, was).Where(o => o.Hide == was.Hide && o.Only != HideState.Open && MayDiffer(o)).ToList();
                var copies = riders.ConvertAll(o => o.Clone());
                Placing.Carry(copies, was, turned);
                now[n] = turned;
                for (int r = 0; r < riders.Count; r++) now[now.IndexOf(riders[r])] = copies[r];
            }
            return now ?? items;
        }

        /// <summary>For a match: what is turned when it is blocked becomes two things, one for each state. The map itself when nothing is.</summary>
        public static MapData Spread(MapData map)
        {
            List<ItemData> turned = Turned(map.Items, _ => true);
            if (ReferenceEquals(turned, map.Items)) return map;
            int next = map.NextId;
            foreach (ItemData o in map.Items) next = Math.Max(next, o.Id + 1);
            var all = new List<ItemData>();
            for (int n = 0; n < turned.Count; n++)
            {
                ItemData open = map.Items[n], shut = turned[n];
                if (ReferenceEquals(open, shut)) { all.Add(open); continue; }
                shut.Turned = 0f;
                if (open.Only == HideState.Always)
                {
                    ItemData own = open.Clone();
                    (own.Only, own.Turned) = (HideState.Open, 0f);
                    all.Add(own);
                    shut.Id = next++;
                }
                shut.Only = HideState.Blocked;
                all.Add(shut);
            }
            return map.Showing(all);
        }

        /// <summary>They are parts of the same place, but never there at the same time.</summary>
        public static bool NeverTogether(ItemData a, ItemData b) => a.Hide != 0 && a.Hide == b.Hide && a.Only != b.Only && a.Only != HideState.Always && b.Only != HideState.Always;

        /// <summary>What is there, and how it stands, when these places are blocked and the others open. The list itself when nothing has to change.</summary>
        public static List<ItemData> InSight(List<ItemData> items, HashSet<int> blocked = null)
        {
            bool There(ItemData o) => o.Only == HideState.Always || (o.Only == HideState.Blocked) == (blocked?.Contains(o.Hide) == true);
            List<ItemData> there = items.TrueForAll(There) ? items : items.FindAll(There);
            return blocked is { Count: > 0 } ? Turned(there, blocked.Contains) : there;
        }

        /// <summary>For after a change, and for files of others: parts belong to a box on their floor, and only what can come and go does.</summary>
        public static void Tidy(MapData map)
        {
            Dictionary<int, ItemData> boxes = null;
            foreach (ItemData o in map.Items) if (Is(o)) (boxes ??= new Dictionary<int, ItemData>())[o.Id] = o;
            foreach (ItemData o in map.Items)
            {
                if (o.Hide != 0 && (CantJoin(o) != null || boxes == null || !boxes.TryGetValue(o.Hide, out ItemData box) || box.Floor != o.Floor)) o.Hide = 0;
                if (o.Only != HideState.Always && (o.Hide == 0 || !MayDiffer(o))) o.Only = HideState.Always;
                if (o.Turned != 0f && !MayTurn(o)) o.Turned = 0f;
            }
        }

        /// <summary>After items got new numbers. A part whose box didn't come along is on its own.</summary>
        public static void Renumber(IEnumerable<ItemData> items, Dictionary<int, int> numbers)
        {
            foreach (ItemData o in items)
            {
                if (o.Hide == 0) continue;
                o.Hide = numbers.GetValueOrDefault(o.Hide);
                if (o.Hide == 0) (o.Only, o.Turned) = (HideState.Always, 0f);
            }
        }

        // ── Making one ──────────────────────────────────────────────────────────

        /// <summary>An outline around these things and the place behind them, up to the wall. Around the things alone when there is no place behind them.</summary>
        /// <param name="first">The one whose back is the back of the place.</param>
        public static ItemData Behind(MapData map, IReadOnlyList<ItemData> things, ItemData first)
        {
            var box = new ItemData { Asset = Catalog.Hideout, Floor = first.Floor, X = first.X, Z = first.Z };
            box.Angle = Placing.Facing(box, Placing.LooksTo(first));
            float left = float.MaxValue, right = float.MinValue, front = float.MaxValue, back = float.MinValue;
            foreach (ItemData o in things)
            {
                var (r, f) = Layout.Own(box, o.X, o.Z);
                var (w, d) = Layout.Footprint(new ItemData { Asset = o.Asset, Box = o.Box, Size = o.Size, Angle = o.Angle - box.Angle });
                (left, right, front, back) = (MathF.Min(left, r - w / 2f), MathF.Max(right, r + w / 2f), MathF.Min(front, f - d / 2f), MathF.Max(back, f + d / 2f));
            }
            // How far it is to the wall, seen from the middle of their back.
            RoomData room = Layout.RoomAt(map, first);
            float middle = (left + right) / 2f, gap = 0f;
            for (; gap < MostGap; gap += 0.05f)
            {
                var (x, z) = Placing.InWorld(box, middle, back + gap + Layout.Half);
                if (room != null && !Shape.Together(Layout.RoomAt(map, x, z, first.Floor), room)) break;
            }
            bool behind = gap >= LeastGap;
            if (behind) back += MathF.Min(gap, 1.2f);
            box.Box = Sized(right - left, High, MathF.Max(back - front, Deep));
            (box.X, box.Z) = Placing.InWorld(box, middle, (front + back) / 2f);
            return box;
        }

        // ── As an asset ─────────────────────────────────────────────────────────

        /// <summary>The place with all its parts as a small map of its own, with the box at 0,0. Lamps lose their switches, which stay behind.</summary>
        public static MapData Take(MapData map, ItemData box, string name)
        {
            var made = new MapData { Name = name };
            List<ItemData> along = Along(map.Items, box).ConvertAll(o => o.Clone());
            ItemData own = box.Clone();
            (own.X, own.Z, own.Angle, own.Mirror) = (0f, 0f, 0f, false);
            Placing.Carry(along, box, own);
            made.Items.Add(own);
            made.Items.AddRange(along);
            foreach (ItemData o in made.Items)
            {
                (o.Floor, o.Locked) = (0, false);
                if (o.Switches != null) (o.Switches, o.Control) = (null, Wiring.Usual(o.Asset));
            }
            own.Name = name;
            return MapFile.Copy(made);
        }

        /// <summary>The box of a place that was saved; null when the file is something else.</summary>
        public static ItemData BoxIn(MapData saved)
        {
            ItemData box = null;
            foreach (ItemData o in saved.Items) if (Is(o)) { if (box != null) return null; box = o; }
            return box;
        }
    }
}
