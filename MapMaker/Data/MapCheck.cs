using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>Something to tell the maker. A map with a fault can't be played; the rest is advice. "Id" is what it's about, or 0.</summary>
    public sealed record Finding(bool Fault, string Text, int Id = 0, Need Need = Need.Other);

    /// <summary>What a finding asks for, where the editor can do or start it.</summary>
    public enum Need { Other, Rooms, FrontDoor, Breaker, Stairs, WayIn, Hiding, MoreHiding }

    public static class MapCheck
    {
        public const int MaxViews = 900;

        public static List<Finding> Run(MapData map)
        {
            var found = new List<Finding>();
            void Fault(string text, int id = 0, Need need = Need.Other) => found.Add(new Finding(true, text, id, need));
            void Advice(string text, int id = 0) => found.Add(new Finding(false, text, id));
            void Hide(string text, Need need) => found.Add(new Finding(false, text, 0, need));

            if (map.Rooms.Count == 0) { Fault("There are no rooms yet", 0, Need.Rooms); return found; }
            for (int i = 0; i < map.Rooms.Count; i++)
            {
                RoomData room = map.Rooms[i];
                if (!Layout.OnPlot(room)) Fault($"{room.Name} is outside the plot", room.Id);
                for (int j = 0; j < i; j++)
                    if (Layout.Overlap(room, map.Rooms[j])) Fault($"{room.Name} and {map.Rooms[j].Name} overlap", room.Id);
            }
            foreach (WallPart part in map.WallParts)
                if (Layout.Problem(map, part) is { } problem) Fault($"{NameOf(part.Kind)} {problem}", part.Id);

            if (map.Truck != null && TruckPlace.Of(map).Problem(map) is { } truck) Fault("The truck can't stand here: " + char.ToLowerInvariant(truck[0]) + truck[1..]);
            if (Surroundings.CantShift(map) is { } road) Advice(road + ": move the environment");
            HashSet<int> reached = Reached(map);
            if (map.Truck != null && reached.Count > 0 && !Surroundings.WayOf(map).Reaches) Advice("There is no way from the truck to every front door, so the whole garden stays open");
            if (reached.Count == 0) Fault("There is no front door", 0, Need.FrontDoor);
            else 
            {
                // One remark for a floor that nobody can come to.
                var good = Stairs.Good(map).Select(s => Stairs.Rooms(map, s)).ToList();
                bool Lost(int floor) => floor != 0 && !good.Exists(s => s.low.Floor == floor || s.high.Floor == floor);
                foreach (int floor in Floors.Used(map).Where(Lost)) Fault($"There are no stairs to the {Floors.NameOf(floor).ToLowerInvariant()}", map.Rooms.Find(r => r.Floor == floor).Id, Need.Stairs);
                foreach (RoomData room in Shape.Mains(map).Where(r => !reached.Contains(r.Id) && !Lost(r.Floor))) Fault($"Nobody can get into {room.Name}{(Layout.TooSmallForDoor(map, room) ? ": it is too small for a door, so use a passage or \"No wall\"" : "")}", room.Id, Need.WayIn);
            }

            if (!map.WallParts.Exists(p => p.Kind == WallKind.Breaker)) Fault("There is no breaker", 0, Need.Breaker);
            int hiding = Hiding.Count(map);
            if (hiding == 0) Hide("There is no place to hide: add a closet, or something from \"Hiding places\"", Need.Hiding);
            else if (hiding < Hiding.Wanted(map)) Hide($"Only {hiding} hiding place(s) for {Shape.Mains(map).Count()} rooms; the game's own houses have about one for every two rooms, and most difficulties block some", Need.MoreHiding);
            var walks = new Dictionary<int, Walkable>();
            MapData open = map.Showing(Hideout.InSight(map.Items));
            Walkable WalkOn(int floor) => walks.TryGetValue(floor, out Walkable walk) ? walk : walks[floor] = new Walkable(open, floor, false);
            // Not while a house is just begun, and once for the whole map.
            if (reached.Count >= 4 && !Floors.Used(map).Any(f => WalkOn(f).HasLoop)) Advice("There is nowhere to run in a circle in a hunt: put a table in the middle of a room, or make a second door");
            foreach (var (item, near) in WithNear(map.Items))
            {
                if (Hideout.Is(item))
                {
                    if (Hiding.Problem(map, item, WalkOn(item.Floor)) is { } lacks) Advice($"{item.Name ?? Hideout.Asset.Name} {lacks}", item.Id);
                    continue;
                }
                if (item.Hide == 0 && near.Exists(o => o.Only != HideState.Always && Placing.StandsOn(item, o))) Advice($"{item.Name ?? Catalog.Get(item.Asset)?.Name} stands on something that isn't always there", item.Id);
                Asset asset = Catalog.Get(item.Asset);
                foreach (ItemData on in near) if (Handling.Advice(item, on) is { } handling && Placing.StandsOn(item, on)) Advice($"{item.Name ?? asset.Name} {handling}", item.Id);
                if (Kitchen.IsUnit(item)) foreach (ItemData o in near) if (o.Id < item.Id && Kitchen.Crack(item, o) is > 0f and var crack) Advice($"There is a gap of {crack * 1000f:0} mm between {item.Name ?? asset.Name} and the one beside it: choose both and \"Push together\"", item.Id);
                if (asset == null) Fault($"Unknown item \"{item.Asset}\"", item.Id);
                else if (Stairs.Is(item))
                {
                    if (Stairs.Problem(map, item) is { } wrong) Fault($"{item.Name ?? asset.Name} {wrong}", item.Id);
                    else if (Placing.Problem(map, near.FindAll(o => !Stairs.Is(o)), item) is { } blocked) Advice($"{item.Name ?? asset.Name} {blocked}", item.Id);
                }
                else if (item.Floor != 0 && Layout.RoomAt(map, item) == null && !Placing.OnOutside(map, item)) Advice($"{item.Name ?? asset.Name} isn't in a room", item.Id);
                else if (Layout.RoomAt(map, item) == null) {
                    if (Wiring.IsLamp(item.Asset) && Wiring.ControlOf(map, item) != LampControl.Switches) Advice($"{item.Name ?? asset.Name} outside only gives light with \"Switches...\"", item.Id);
                    if ((Surroundings.CantStand(map, item)?.ToLowerInvariant() ?? Placing.Doubt(map, near.FindAll(o => o.Id < item.Id && !InOpening.MayBeAnywhere(o)), item)) is { } outside) Advice($"{item.Name ?? asset.Name}: {outside}", item.Id);
                }
                else if (!Barrier.Is(item) && Handling.Collides(item) && asset.Height * item.Size > 0.5f && item.Y < 0.5f && map.WallParts.Any(p => p.Kind is WallKind.Door or WallKind.Passage or WallKind.Closet && (InOpening.MayBeAnywhere(item) ? InOpening.Blocks(p, item) : InTheWay(p, item)))) Advice($"{asset.Name} blocks a door", item.Id);
                else if (InOpening.MayBeAnywhere(item)) { }
                else if ((Placing.Floats(map, near, item) ?? Placing.Problem(map, near.FindAll(o => o.Id < item.Id && !InOpening.MayBeAnywhere(o)), item)) is { } problem) // two in each other are told once
                    Advice($"{item.Name ?? asset.Name} {problem}", item.Id);
                else if (Covered(map, item, asset) is { } what) Advice($"{item.Name ?? asset.Name} stands in front of {what}", item.Id);
                else if (asset.Niche && !Hiding.HasWall(map, item)) Advice($"{asset.Name}: turn its back to a wall, or the ghost sees who hides behind it", item.Id);
            }
            foreach (RoomData room in map.Rooms)
                if (room.Floor > 0 && Floors.Minus(Floors.AreaOf(room), map.Rooms.Where(r => r.Floor == room.Floor - 1).Select(Floors.AreaOf)).Sum(a => (a.X1 - a.X0) * (a.Z1 - a.Z0)) > room.Width * room.Depth * 0.5f)
                    Advice($"{room.Name} has no room under it, so it hangs in the air", room.Id);
            Lights(map, Advice);
            List<WallPart> parts = Layout.GoodParts(map);
            foreach (RoomData room in Shape.Mains(map)) if (reached.Contains(room.Id) && WaysIn(map, room, parts).Problem is { } problem) Advice($"{room.Name}: {problem}", room.Id);
            int views = Views(map), still = Works.Still(map).Count;
            if (views > MaxViews) Fault($"Too many things that move: {views} of {MaxViews}");
            else if (still > 0) Advice($"{still} thing(s) only look real in a match: the game can't keep track of more than {MaxViews}");
            return found.OrderByDescending(f => f.Fault).ToList();
        }

        private static void Lights(MapData map, Action<string, int> advice)
        {
            List<Circuit> circuits = Wiring.Of(map);
            foreach (Circuit c in circuits)
            {
                if (!c.HasLamps) foreach (WallPart part in c.Switches) advice("Light switch without lamps", part.Id);
                if (!c.HasSwitch) foreach (ItemData lamp in c.Lamps) advice($"{lamp.Name ?? Catalog.Get(lamp.Asset)?.Name} has no switch", lamp.Id);
            }
            var lit = circuits.Where(c => c.HasSwitch).SelectMany(c => Wiring.RoomsOf(map, c).Where(r => r != c.Room || Shape.Tiles(map, r).Any(t => t.Lamps != 0) || c.Lamps.Any(l => Shape.Main(map, Layout.RoomAt(map, l)) == r))).ToHashSet();
            foreach (RoomData room in Shape.Mains(map))
                if (Shape.Tiles(map, room) is var tiles && (room.OwnLight ? 0 : tiles.Sum(t => Layout.LampSpots(t).Count)) + map.Items.Count(i => Wiring.IsCeilingLamp(i.Asset) && tiles.Exists(t => t.Contains(i))) is var many && many > MapFile.MaxLamps) advice($"{room.Name}: {many} ceiling lamps; only the first {MapFile.MaxLamps} light up the whole room", room.Id);
            foreach (RoomData room in Shape.Mains(map)) if (!lit.Contains(room)) advice($"{room.Name} has no light", room.Id);
        }

        public static string NameOf(WallKind kind) => kind switch { WallKind.Door => "Door", WallKind.Passage => "Open passage", WallKind.Closet => "Closet", WallKind.Window => "Window", WallKind.Open => "Open wall", WallKind.Switch => "Light switch", _ => "Breaker" };

        /// <summary>About how many network IDs the map takes; things that would be too many don't work, so those aren't counted.</summary>
        public static int Views(MapData map) => Works.Cost(map);

        /// <summary>Without what <see cref="Works"/> chooses from. A door or window has 2, a double door 4, a closet 8 (the blocked one is a second closet), a light switch 2, and so has a lamp of another map that can be clicked.</summary>
        public static int FixedViews(MapData map) => map.Items.Sum(i => (Works.Get(i.Asset) != null || Handling.IsMadeFixed(i) ? 0 : Catalog.Get(i.Asset)?.Views ?? 0) + (i.Control == LampControl.Own && i.Asset != Wiring.Always && Wiring.IsLamp(i.Asset) ? 2 : 0)) + Shape.Mains(map).Count() * 2
            + map.WallParts.Sum(p => Doors.IsDouble(p) ? 4 : p.Kind switch { WallKind.Door or WallKind.Window or WallKind.Switch => 2, WallKind.Closet => 8, _ => 0 });

        /// <summary>The numbers of the rooms that can be walked to from outside.</summary>
        public static HashSet<int> Reached(MapData map)
        {
            var ways = map.WallParts.Where(p => p.Kind is WallKind.Door or WallKind.Passage or WallKind.Open && Layout.Problem(map, p) == null).Select(p => Layout.Sides(map, p)).Concat(Stairs.Good(map).Select(s => Stairs.Rooms(map, s))).ToList();
            var reached = new HashSet<int>();
            foreach (var (low, high) in ways)
                if (low == null || high == null) reached.Add((low ?? high).Id);
            for (bool more = true; more;)
            {
                more = false;
                foreach (var (low, high) in ways)
                    if (low != null && high != null && reached.Contains(low.Id) != reached.Contains(high.Id)) more = reached.Add(low.Id) | reached.Add(high.Id);
                foreach (RoomData part in map.Rooms)
                    if (part.PartOf != 0 && reached.Contains(part.Id) != reached.Contains(part.PartOf)) more = reached.Add(part.Id) | reached.Add(part.PartOf);
            }
            return reached;
        }

        /// <summary>Every item with the others that are near enough to touch it: in a full map comparing all with all takes too long.</summary>
        private static IEnumerable<(ItemData item, List<ItemData> near)> WithNear(List<ItemData> items)
        {
            float Reach(ItemData i) { var (w, _, d) = Layout.SizeOf(i); return (w + d) / 2f; }
            var row = items.Select(i => (item: i, reach: Reach(i))).OrderBy(p => p.item.X).ToArray();
            float most = row.Length == 0 ? 0f : row.Max(p => p.reach);
            for (int n = 0; n < row.Length; n++)
            {
                var (item, reach) = row[n];
                var near = new List<ItemData>();
                void Look(int way)
                {
                    for (int k = n + way; k >= 0 && k < row.Length && MathF.Abs(row[k].item.X - item.X) < reach + most + 0.1f; k += way)
                        if (MathF.Abs(row[k].item.Z - item.Z) < reach + row[k].reach + 0.1f) near.Add(row[k].item);
                }
                Look(-1);
                Look(1);
                yield return (item, near);
            }
        }

        /// <summary>How well somebody can walk through a room. Free is the part of its floor that can be reached, from 0 to 1.</summary>
        public sealed record Ways(float Free, string Problem);

        private const float Body = 0.3f, Step = 0.1f, LeastFree = 0.4f;

        /// <summary>Walks over the floor in steps of 10 cm, 60 cm wide: from its first door to the others. In a room without doors from its most open place.</summary>
        public static Ways WaysIn(MapData map, RoomData room, List<WallPart> parts = null)
        {
            List<RoomData> tiles = Shape.Tiles(map, room);
            Area all = Shape.Around(tiles);
            float x0 = all.X0 + Layout.Half, z0 = all.Z0 + Layout.Half;
            int nx = (int)MathF.Round((all.X1 - all.X0 - 2f * Layout.Half) / Step), nz = (int)MathF.Round((all.Z1 - all.Z0 - 2f * Layout.Half) / Step), side = (int)MathF.Round(Body / Step);
            (float x, float z) Place(int i, int j) => (x0 + (i + 0.5f) * Step, z0 + (j + 0.5f) * Step);
            // Where the middle of a person can be.
            var open = new bool[nx, nz];
            bool[,] floor = tiles.Count == 1 ? null : FloorOf(map, room, tiles, nx, nz, Place);
            for (int i = side - 1; i < nx - side + 1; i++)
                for (int j = side - 1; j < nz - side + 1; j++)
                {
                    open[i, j] = true;
                    if (floor != null) for (int a = i - side + 1; a < i + side; a++) for (int b = j - side + 1; b < j + side; b++) open[i, j] &= floor[a, b];
                }
            foreach (ItemData item in map.Items)
            {
                if (!Floors.IsOn(item, room.Floor) || item.Y > 1.6f || item.Y + Layout.SizeOf(item).height < 0.3f || !Blocks(item)) continue;
                var (w, d) = Layout.Footprint(item);
                bool through = InOpening.MayBeAnywhere(item); // through an archway somebody can walk
                int i0 = Math.Max(0, (int)((item.X - w / 2f - Body - x0) / Step)), i1 = Math.Min(nx - 1, (int)((item.X + w / 2f + Body - x0) / Step));
                int j0 = Math.Max(0, (int)((item.Z - d / 2f - Body - z0) / Step)), j1 = Math.Min(nz - 1, (int)((item.Z + d / 2f + Body - z0) / Step));
                for (int i = i0; i <= i1; i++)
                    for (int j = j0; j <= j1; j++)
                        if (open[i, j]) { var (x, z) = Place(i, j); open[i, j] = (through ? Solid.Away(item, x, z) : Layout.Away(item, x, z)) >= Body - Step / 2f; }
            }

            var part = new int[nx, nz];
            var sizes = new List<int> { 0 };
            var line = new Queue<(int i, int j)>();
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                {
                    if (!open[i, j] || part[i, j] != 0) continue;
                    int own = sizes.Count, size = 0;
                    void Go(int a, int b) { if (a < 0 || b < 0 || a >= nx || b >= nz || !open[a, b] || part[a, b] != 0) return; part[a, b] = own; size++; line.Enqueue((a, b)); }
                    Go(i, j);
                    while (line.Count > 0) { var (a, b) = line.Dequeue(); Go(a + 1, b); Go(a - 1, b); Go(a, b + 1); Go(a, b - 1); }
                    sizes.Add(size);
                }

            int from = 0;
            string problem = null;
            var ways = new List<(float x, float z, string what)>();
            foreach (WallPart door in (parts ?? Layout.GoodParts(map)).Where(p => p.Floor == room.Floor && p.Kind is WallKind.Door or WallKind.Passage or WallKind.Closet))
            {
                var (low, high) = Layout.Sides(map, door);
                if (!tiles.Contains(low) && !tiles.Contains(high)) continue;
                float away = (tiles.Contains(low) ? -1f : 1f) * (Layout.Half + Body + 0.1f);
                ways.Add((door.X + (door.AlongZ ? away : 0f), door.Z + (door.AlongZ ? 0f : away), "a door"));
            }
            foreach (ItemData stairs in map.Items.Where(i => Stairs.Is(i) && Floors.IsOn(i, room.Floor)))
            {
                Area step = Stairs.Place(stairs, stairs.Floor == room.Floor ? Stairs.Get(stairs).Start : Stairs.Get(stairs).End);
                if (tiles.Exists(t => t.Contains((step.X0 + step.X1) / 2f, (step.Z0 + step.Z1) / 2f))) ways.Add(((step.X0 + step.X1) / 2f, (step.Z0 + step.Z1) / 2f, "the stairs"));
            }
            foreach (var (x, z, what) in ways)
            {
                int here = 0;
                float near = 0.4f;
                for (int i = 0; i < nx; i++)
                    for (int j = 0; j < nz; j++)
                        if (part[i, j] != 0 && Place(i, j) is var (px, pz) && MathF.Max(MathF.Abs(px - x), MathF.Abs(pz - z)) is var by && by < near) (here, near) = (part[i, j], by);
                if (here == 0) problem ??= $"something stands right in front of {what}";
                else if (from == 0) from = here;
                else if (here != from) problem ??= "nobody can walk from door to door";
            }
            if (from == 0) from = sizes.IndexOf(sizes.Max());

            // The floor that is walked over: a body around every place its middle can be.
            int walked = 0, whole = 0;
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                {
                    if (floor != null && !floor[i, j]) continue;
                    whole++;
                    bool over = false;
                    for (int a = Math.Max(0, i - side); a <= Math.Min(nx - 1, i + side) && !over && from != 0; a++)
                        for (int b = Math.Max(0, j - side); b <= Math.Min(nz - 1, j + side) && !over; b++) over = part[a, b] == from;
                    if (over) walked++;
                }
            float free = walked / (float)whole;
            if (free < LeastFree) problem ??= $"too full, only {free * 100f:0}% of the floor can be reached";
            return new Ways(free, problem);
        }

        /// <summary>For a room of more rectangles: the places on its floor, without its walls.</summary>
        private static bool[,] FloorOf(MapData map, RoomData room, List<RoomData> tiles, int nx, int nz, Func<int, int, (float x, float z)> place)
        {
            var floor = new bool[nx, nz];
            List<Shape.Run> walls = Shape.Runs(map, room);
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                {
                    var (x, z) = place(i, j);
                    floor[i, j] = tiles.Exists(t => x >= t.X && x <= t.East && z >= t.Z && z <= t.North)
                        && !walls.Exists(w => MathF.Abs((w.AlongZ ? x : z) - w.Line) < Layout.Half && (w.AlongZ ? z : x) is var at && at > w.From - Layout.Half && at < w.To + Layout.Half);
                }
            return floor;
        }

        /// <summary>Small loose things are kicked aside.</summary>
        private static bool Blocks(ItemData item) => Barrier.Is(item) ? Barrier.StopsPlayers(item) : !Hideout.Is(item) && !Handling.Goes(item) && !Handling.IsMadeLoose(item) && !Solid.IsSmall(item) && (Catalog.Get(item.Asset) is not { Stands: Stands.Top } asset || !Handling.CanPickUp(item) && MathF.Max(asset.Width, asset.Depth) * item.Size > 0.35f);

        /// <summary>What on the wall behind it can't be seen or used any more because of this piece of furniture, or null.</summary>
        internal static string Covered(MapData map, ItemData item, Asset asset)
        {
            const float before = 0.25f;
            float top = item.Y + asset.Height * item.Size;
            if (asset.Stands != Stands.Floor || item.Y > 0.5f || top < 0.9f || Barrier.IsBox(item) || Placing.IsFlat(item)) return null;
            var (w, d) = Layout.Footprint(item);
            foreach (WallPart part in map.WallParts)
            {
                if (part.Floor != item.Floor || part.Kind is not (WallKind.Window or WallKind.Breaker or WallKind.Switch)) continue;
                float away = part.AlongZ ? item.X - part.X : item.Z - part.Z;
                if (MathF.Abs(away) > (part.AlongZ ? w : d) / 2f + before || MathF.Abs(part.AlongZ ? item.Z - part.Z : item.X - part.X) > (part.AlongZ ? d : w) / 2f + 1.5f) continue;
                float side = away > 0f ? before : -before;
                bool At(float along) => part.AlongZ ? Layout.Covers(item, part.X + side, part.Z + along) : Layout.Covers(item, part.X + along, part.Z + side);
                if (part.Kind == WallKind.Window)
                {
                    // It may stand under or partly before it; not when most of the glass is gone.
                    WindowSize size = Windows.SizeOf(part);
                    if (top < size.Sill + size.Height * 0.7f) continue;
                    int over = 0;
                    for (int n = -2; n <= 2; n++) if (At(n * size.Width / 5f)) over++;
                    if (over >= 4) return "a window";
                    continue;
                }
                if (away > 0f != part.Flip || !At(0f)) continue;
                if (part.Kind == WallKind.Switch) { if (top > Layout.HeightOfSwitch(part) && item.Y < Layout.HeightOfSwitch(part)) return "a light switch"; }
                else if (top > 1.4f) return "the fuse box";
            }
            return null;
        }

        public static bool InTheWay(WallPart part, ItemData item)
        {
            if (part.Floor != item.Floor) return false;
            var (w, d) = Layout.Footprint(item);
            float along = part.AlongZ ? MathF.Abs(item.Z - part.Z) - d / 2f : MathF.Abs(item.X - part.X) - w / 2f;
            float away = part.AlongZ ? MathF.Abs(item.X - part.X) - w / 2f : MathF.Abs(item.Z - part.Z) - d / 2f;
            return along < Layout.WidthOf(part) / 2f - 0.05f && away < 0.45f;
        }
    }

    /// <summary>"Finish for me": adds the doors, breaker and closet that a playable house still lacks.</summary>
    public static class Helper
    {
        /// <param name="only">Add only this; null: everything.</param>
        /// <param name="into">For a way in: the room that needs it.</param>
        /// <returns>What was added, for the message.</returns>
        public static List<string> Finish(MapData map, Need? only = null, int into = 0)
        {
            bool Wants(Need need) => only == null || only == need;
            var added = new List<string>();
            if (map.Rooms.Count == 0) return added;
            var (tx, tz) = TruckPlace.Of(map).At(2f, 11.5f);
            int broken = only != null ? 0 : map.WallParts.RemoveAll(p => Layout.Problem(map, p) != null);
            if (broken > 0) added.Add($"removed {broken} wall part(s) that didn't fit");

            if (Wants(Need.FrontDoor) && MapCheck.Reached(map).Count == 0
                && Add(map, WallKind.Door, (p, low, high) => low == null || high == null, p => MathF.Abs(p.X - tx) + MathF.Abs(p.Z - tz)) != null) added.Add("front door");
            if (only == null) Layout.Mend(map); // a missing wall that lost its place comes back at another one, or goes
            foreach (int floor in Floors.Used(map).Where(f => Wants(Need.Stairs) && f != 0).OrderBy(Math.Abs))
                if (!Stairs.Good(map).Exists(s => s.Floor == floor || s.Floor == floor - 1) && Stairs.Fit(map, floor < 0 ? floor : floor - 1) is { } stairs)
                {
                    stairs.Id = map.TakeId();
                    map.Items.Add(stairs);
                    added.Add("stairs");
                }
            for (int i = 0; i < map.Rooms.Count && Wants(Need.WayIn); i++)
            {
                HashSet<int> reached = MapCheck.Reached(map);
                if (reached.Count == map.Rooms.Count) break;
                // Asked for one room: straight into it when it is beside a room that can be reached.
                bool Into(WallPart p, RoomData low, RoomData high) => low != null && high != null && (low.Id == into && reached.Contains(high.Id) || high.Id == into && reached.Contains(low.Id));
                if (only != null && Way(map, Into) is { } straight) { added.Add(straight); break; }
                // Between a room that can be reached and one that can't; otherwise a second way in from outside.
                string way = Way(map, (p, low, high) => low != null && high != null && reached.Contains(low.Id) != reached.Contains(high.Id));
                if (way == null && Add(map, WallKind.Door, (p, low, high) => (low == null || high == null) && !reached.Contains((low ?? high).Id), p => FromMiddle(map, p)) != null) way = "door";
                if (way == null) break;
                added.Add(way);
                if (only != null) break; // one at a time: the card asks again when that isn't enough
            }
            if (Wants(Need.Breaker) && map.WallParts.All(p => p.Kind != WallKind.Breaker)
                && Add(map, WallKind.Breaker, (_, _, _) => true, p => -(MathF.Abs(p.X - tx) + MathF.Abs(p.Z - tz))) != null) added.Add("breaker");
            if (Wants(Need.Hiding) && Hiding.Count(map) == 0
                && Add(map, WallKind.Closet, (_, _, _) => true, p => -(MathF.Abs(p.X - tx) + MathF.Abs(p.Z - tz))) != null) added.Add("closet");
            return added;
        }

        /// <summary>A door between two rooms, or a passage where the wall is too short for one.</summary>
        private static string Way(MapData map, Func<WallPart, RoomData, RoomData, bool> wanted) =>
            Add(map, WallKind.Door, wanted, p => FromMiddle(map, p)) != null ? "door" : Add(map, WallKind.Passage, wanted, p => FromMiddle(map, p)) != null ? "passage" : null;

        private static float FromMiddle(MapData map, WallPart part)
        {
            var (low, high) = Layout.Sides(map, part);
            RoomData room = low == null ? high : high == null || low.Width * low.Depth < high.Width * high.Depth ? low : high;
            return MathF.Abs(part.At - (part.AlongZ ? room.MiddleZ : room.MiddleX));
        }

        /// <summary>Adds the best part that fits and doesn't stand behind furniture; furniture is ignored when nothing else is left.</summary>
        private static WallPart Add(MapData map, WallKind kind, Func<WallPart, RoomData, RoomData, bool> wanted, Func<WallPart, float> cost)
        {
            var options = new List<(WallPart part, float cost)>();
            foreach (var (room, alongZ, line, _, from, to) in Shape.Runs(map))
                    foreach (bool flip in kind == WallKind.Breaker ? new[] { false, true } : new[] { false })
                        for (float at = from + 0.25f; at < to; at += 0.25f)
                        {
                            var part = new WallPart { Floor = room.Floor, Kind = kind, AlongZ = alongZ, Line = line, At = at, Flip = flip };
                            if (Layout.CanWiden(kind) && !Layout.Fit(map, part, Layout.WidthOf(kind), at)) continue;
                            if (Layout.Problem(map, part) != null || Layout.IsGap(kind) && Layout.TakesHung(map, part)) continue;
                            var (low, high) = Layout.Sides(map, part);
                            if (!wanted(part, low, high)) continue;
                            bool behind = map.Items.Any(i => !Barrier.IsBox(i) && MapCheck.InTheWay(part, i) && (Catalog.Get(i.Asset)?.Height ?? 0f) > 0.4f);
                            options.Add((part, cost(part) + (behind ? 1000f : 0f)));
                        }
            if (options.Count == 0) return null;
            WallPart best = options.OrderBy(o => o.cost).First().part;
            best.Id = map.TakeId();
            map.WallParts.Add(best);
            return best;
        }
    }
}
