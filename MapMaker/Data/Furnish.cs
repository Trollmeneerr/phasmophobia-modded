using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MapMaker.Data
{
    /// <summary>
    /// Fills a room by itself: furniture that fits its use against the walls, chairs at the table, pictures on the walls and small
    /// things on top. What stands there already stays and counts, doors stay free and everybody can still walk through.
    /// The tags say what belongs where; see <see cref="Tags"/>.
    /// </summary>
    public static class Furnish
    {
        /// <summary>How a piece finds its place. Row: one beside the other along one wall. The ones from Facing on need the piece named in "By".</summary>
        internal enum Way { Wall, Corner, Row, Middle, Hang, Facing, Before, Beside, Around, On, Above, Under }

        /// <param name="Types">Tags of <see cref="TagKind.Type"/>; one of them is chosen.</param>
        /// <param name="Many">How many, before the size of the room and how full it has to be.</param>
        /// <param name="Every">One more for every so many square metres; 0: never more.</param>
        /// <param name="Chance">From 0 to 1.</param>
        internal sealed record Piece(string[] Types, Way Way, string By = null, int Many = 1, float Every = 0f, float Chance = 1f, float Widest = 9f);

        /// <param name="Name">For on the button.</param>
        /// <param name="Small">What may stand on its furniture.</param>
        public sealed class Kind
        {
            public string Name { get; init; }
            internal string Tag;
            internal Regex Called;
            internal Piece[] Pieces;
            internal string[] Small;
        }

        public static readonly string[] Amounts = { "A little", "Normal", "Full" }, Styles = { "Neat", "Old" };

        private static string[] Any(string types) => types.Split('|');
        private static Piece P(string types, Way way, string by = null, int many = 1, float every = 0f, float chance = 1f, float widest = 9f) => new(Any(types), way, by, many, every, chance, widest);
        private static Kind K(string name, string tag, string called, string small, params Piece[] pieces) =>
            new() { Name = name, Tag = tag, Called = new Regex(called, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), Pieces = pieces, Small = Any(small) };

        private const string Pictures = "picture|painting|photo";

        /// <summary>What matters most comes first, as the rest only gets the place that is left. The first kind whose words are in the room's name is suggested.</summary>
        public static readonly Kind[] Kinds =
        {
            K("Living room", "living room", "living|lounge|sitting|family", "books|book|vase|photo|candle|plant|clock|sculpture|magazine|remote|radio|board game|ornament",
                P("sofa", Way.Wall), P("tv stand|sideboard", Way.Facing, "sofa"), P("tv", Way.On, "tv stand|sideboard"), P("coffee table", Way.Before, "sofa"), P("rug", Way.Under, "coffee table"),
                P("armchair", Way.Corner, every: 16f), P("side table", Way.Beside, "sofa"), P("lamp", Way.On, "side table"), P("bookcase|display cabinet", Way.Wall, every: 14f, widest: 2f),
                P("floor lamp", Way.Corner), P("plant", Way.Corner, every: 12f, widest: 0.9f), P(Pictures, Way.Above, "sofa"), P(Pictures, Way.Hang, many: 2, every: 6f), P("clock", Way.Hang, chance: 0.6f)),
            K("Kitchen", "kitchen", "kitchen|pantry", "jar|plate|cup|bowl|fruit|bread|kettle|coffee machine|microwave|chopping board|small appliance|utensil|jug|teapot|bread bin|spice|vegetable|pan",
                P("sink", Way.Row), P("kitchen counter", Way.Row, many: 2, every: 7f, widest: 1.3f), P("cooker", Way.Row, widest: 1f), P("fridge", Way.Row, widest: 1.1f), P("table", Way.Middle, widest: 2.2f), P("chair", Way.Around, "table", 4),
                P("bin", Way.Corner), P("wall cabinet", Way.Above, "kitchen counter", 2), P("wall cabinet", Way.Above, "sink"), P("shelf", Way.Hang, chance: 0.5f), P("clock", Way.Hang), P("picture|wall plate", Way.Hang, many: 2, every: 9f)),
            K("Dining room", "dining room", "dining|dinner", "plate|vase|bowl|cup|drinking glass|candle|teapot|photo|fruit|serving dish",
                P("table", Way.Middle), P("chair", Way.Around, "table", 8), P("rug", Way.Under, "table"), P("sideboard|dresser", Way.Wall), P("display cabinet", Way.Wall, every: 18f, widest: 2f), P("plant", Way.Corner, many: 2, widest: 0.9f), P(Pictures, Way.Hang, many: 2, every: 6f)),
            K("Bedroom", "bedroom", "bed ?room|master|guest", "lamp|book|clock|photo|perfume|jewellery box|vase|candle|hat|tissues|glasses|make-up",
                P("bed", Way.Wall), P("bedside table", Way.Beside, "bed", 2), P("lamp", Way.On, "bedside table", 2), P("rug", Way.Under, "bed"), P("wardrobe", Way.Wall, widest: 2f), P("drawers", Way.Wall, widest: 1.6f),
                P("desk|dressing table", Way.Wall, chance: 0.7f, widest: 1.7f), P("chair", Way.Around, "desk|dressing table"), P("mirror", Way.Above, "drawers"), P("armchair|chest", Way.Corner, every: 15f, chance: 0.7f), P("plant", Way.Corner, widest: 0.8f), P(Pictures, Way.Above, "bed"), P(Pictures + "|poster", Way.Hang, many: 2, every: 6f)),
            K("Kids' room", "kids room", "kid|child|nursery|baby|play", "toy|soft toy|toy block|doll|book|toy vehicle|puzzle|lamp|board game",
                P("bed", Way.Wall), P("wardrobe", Way.Wall), P("rug", Way.Middle), P("bookcase|shelf", Way.Wall), P("table|desk", Way.Wall, widest: 1.3f), P("chair", Way.Around, "table|desk"), P("play tent|doll's house", Way.Corner, chance: 0.7f), P("chest|rocking horse|toy vehicle", Way.Corner, every: 10f), P("picture|poster|painting", Way.Hang, many: 3, every: 5f)),
            K("Bathroom", "bathroom", "bath|toilet|wc|restroom|shower", "toiletry bottle|soap|toothbrush|towel|toilet roll|perfume|medicine|tissues|cleaning product|hair care",
                P("toilet", Way.Wall), P("sink", Way.Wall, widest: 1.2f), P("bath|shower", Way.Wall), P("mirror", Way.Above, "sink"), P("mat", Way.Before, "sink"), P("toilet brush", Way.Beside, "toilet"), P("toilet roll", Way.Beside, "toilet"),
                P("wall cabinet", Way.Hang), P("towel|towel rail", Way.Hang, many: 2), P("basket|bin", Way.Corner)),
            K("Laundry", "laundry", "laundry|utility|wash|storage|boiler|basement|cellar", "cleaning product|cleaning tool|bucket|box|cloth|clothes|basket",
                P("washing machine", Way.Row, many: 2), P("shelf", Way.Wall, every: 10f), P("boiler", Way.Corner, chance: 0.6f), P("ironing board|drying rack", Way.Wall), P("vacuum cleaner|cleaning tool", Way.Corner, many: 2), P("basket|bucket|storage box|box", Way.Wall, many: 2, every: 6f), P("clothes", Way.Hang, many: 2)),
            K("Hallway", "hallway", "hall|foyer|entrance|corridor|landing|porch|lobby", "photo|vase|shoes|hat|bag|magazine|books|phone|lamp",
                P("side table|drawers", Way.Wall, widest: 1.4f), P("coat rack", Way.Corner), P("bench|chair", Way.Wall, every: 14f, widest: 1.5f), P("clock", Way.Wall, chance: 0.4f), P("umbrella stand", Way.Corner), P("rug", Way.Middle), P("mirror", Way.Above, "side table|drawers"), P("shoes", Way.Wall, many: 2), P("plant", Way.Corner, widest: 0.7f), P(Pictures, Way.Hang, many: 3, every: 4f)),
            K("Office", "office", "office|study|work|library", "document|folder|pen|book|books|phone|lamp|plant|globe|magazine",
                P("desk", Way.Wall), P("chair", Way.Around, "desk"), P("computer", Way.On, "desk"), P("bookcase|cabinet", Way.Wall, many: 2, every: 10f, widest: 2f), P("bin", Way.Beside, "desk"), P("plant", Way.Corner, every: 12f, widest: 0.9f), P("notice board|map", Way.Hang), P(Pictures, Way.Hang, many: 2, every: 7f)),
            K("Garage", "garage", "garage|shed|workshop|attic", "tool|paint|toolbox|box|power tool|fuel|bucket|cog wheel",
                P("workbench", Way.Wall), P("shelf|cabinet", Way.Wall, every: 9f), P("storage box|crate|box", Way.Corner, many: 2, every: 6f), P("bicycle|ladder", Way.Wall), P("garden tool", Way.Corner, many: 2), P("barrel|bin|wheel", Way.Corner, every: 10f), P("poster|sign", Way.Hang, many: 2, every: 10f))
        };

        private static readonly Regex NotAlone = Words("restaurant|cinema|stage|corner counter|island|for an oven|very narrow|3 m high|\\bcell|blood|\\bused\\b|scraps|heap of|empty picture|with 8 chairs|without worktop|bean bag|prison|mouse|keyboard");
        // Tags are about the kind of thing; the name says when it is made for one place.
        private static readonly Regex OfKitchen = Words("kitchen|soda"), OfGarage = Words("wheelie|dumpster|dustbin|garden|bag of|wheelbarrow"), OfSchool = Words("school|teacher|lectern|ball rack"), Dead = Words("\\bdead\\b|without pot|no hands|\\bold cou"), NoDining = Words("rocking|nursery|gaming|garden|high chair");
        /// <summary>One of a kind is enough in a room.</summary>
        private static readonly string[] Once = Any("microwave|coffee machine|kettle|small appliance|bread bin|clock|phone|radio|teapot|jewellery box|globe|toolbox|tv|computer|hat|remote");
        private static Regex Words(string any) => new(any, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private const int Spare = 60;
        private const float Rad = MathF.PI / 180f;

        /// <summary>What a room with this name is probably used for; null when the name says nothing.</summary>
        public static Kind Guess(string name) => Array.Find(Kinds, k => k.Called.IsMatch(name ?? ""));

        /// <summary>Adds furniture and small things; they are in the map and numbered then.</summary>
        /// <param name="amount">0, 1 or 2: see <see cref="Amounts"/>.</param>
        /// <param name="old">Worn and dirty things rather than neat ones.</param>
        /// <param name="seed">The same number gives the same room.</param>
        /// <param name="share">When more rooms are filled: what this one may use.</param>
        /// <returns>The numbers of what was added.</returns>
        public static List<int> Fill(MapData map, RoomData room, Kind kind, int amount, bool old, int seed, Share share = null) => new Filling(map, room, kind, amount, old, seed, share).Run();

        /// <summary>The part of what is left in the map that one room may use, when the whole house is filled.</summary>
        public sealed record Share(int Items, int Views);

        /// <summary>How many network IDs one of these takes.</summary>
        internal static int CostOf(Asset asset) => Works.Get(asset.Id)?.Views ?? asset.Views + Leaves.Views(asset.Id);

        /// <summary>How many network IDs furniture may still use; some stay free for what the player adds.</summary>
        public static int ViewsLeft(MapData map) => Math.Max(0, MapCheck.MaxViews - Spare - MapCheck.Views(map));

        /// <summary>One time that a room is filled.</summary>
        private sealed class Filling
        {
            private readonly MapData _map;
            private readonly RoomData _room;
            private readonly Kind _kind;
            private readonly int _amount;
            private readonly bool _old;
            private readonly Random _random;
            private readonly List<RoomData> _tiles;
            private readonly List<WallSide> _walls;
            private readonly List<WallPart> _parts;
            private readonly List<ItemData> _here; // everything in the room
            private readonly List<ItemData> _added = new();
            private readonly HashSet<string> _packs;
            private readonly HashSet<string> _colours = new(StringComparer.Ordinal);
            private readonly float _area;
            private string _main;
            private bool _mine; // the map has things of that house already
            private int _left;
            private readonly int _most; // so many things in the map
            private readonly bool _house; // more rooms are filled: they use each other's maps
            private readonly bool _tight; // so small that a picture on the wall is in the way too
            private bool _blocked; // it was hard to walk through already

            public Filling(MapData map, RoomData room, Kind kind, int amount, bool old, int seed, Share share)
            {
                (_map, _room, _kind, _amount, _old, _random) = (map, Shape.Main(map, room), kind, amount, old, new Random(seed));
                _tiles = Shape.Tiles(map, _room);
                _walls = _tiles.SelectMany(t => Placing.WallsOf(map, t)).ToList();
                _parts = Layout.GoodParts(map).Where(p => p.Floor == _room.Floor).ToList();
                _here = map.Items.Where(i => i.Floor == _room.Floor && _tiles.Exists(t => Layout.IsIn(map, t, i))).ToList();
                _packs = map.Items.Select(i => Catalog.Get(i.Asset)?.Pack).Where(p => p != null).Append("").ToHashSet();
                _area = _tiles.Sum(t => t.Width * t.Depth);
                _tight = _tiles.TrueForAll(t => MathF.Min(t.Width, t.Depth) < 1.5f);
                _left = Math.Min(ViewsLeft(map), share?.Views ?? int.MaxValue);
                _most = Math.Min(MapFile.MaxItems, map.Items.Count + (share?.Items ?? MapFile.MaxItems));
                _house = share != null;
            }

            public List<int> Run()
            {
                _blocked = Ways() != null;
                // A bedroom without a bed is none: when the bed of one house is too big for this room, that of another.
                var tried = new HashSet<string>();
                Piece first = _kind.Pieces[0];
                do { if (tried.Count > 0 && !_mine) _packs.Remove(_main); ChooseMap(tried); Add(first); }
                while (_added.Count == 0 && !_here.Exists(i => Is(i, first.Types)) && tried.Add(_main) && tried.Count < 5);
                foreach (Piece piece in _kind.Pieces) if (piece != first) Add(piece);
                foreach (ItemData item in _added.ToList()) Top(item);
                return _added.ConvertAll(i => i.Id);
            }

            // ── What ────────────────────────────────────────────────────────────

            /// <summary>Things of one of the game's houses go well together, and each other map has to be loaded: so most comes from one of them, and at most one is new.</summary>
            private void ChooseMap(HashSet<string> not)
            {
                string[] big = _kind.Pieces.Where(p => p.Way is not (Way.Hang or Way.Above or Way.On)).SelectMany(p => p.Types).Distinct().ToArray();
                var able = big.SelectMany(t => Tags.With(t).Select(id => (type: t, asset: Catalog.Get(id)))).Where(p => p.asset is { Pack.Length: > 0 } a && Usable(a) && Fits(a)).GroupBy(p => p.asset.Pack)
                    .Select(g => (pack: g.Key, types: g.Select(p => p.type).Distinct().Count())).OrderByDescending(g => g.types).ThenBy(g => g.pack, StringComparer.Ordinal).Where(g => !not.Contains(g.pack)).Take(6).ToList();
                if (able.Count == 0) { _main = ""; return; }
                able.RemoveAll(g => g.types < able[0].types * 0.7f);
                if (_house && able.Exists(g => _packs.Contains(g.pack))) able.RemoveAll(g => !_packs.Contains(g.pack));
                _main = able[_random.Next(able.Count)].pack;
                _mine = !_packs.Add(_main);
            }

            private bool Fits(Asset a) => Tags.Has(a.Id, _kind.Tag) && (_old ? !Tags.Has(a.Id, "broken") : !Tags.Has(a.Id, "dirty") && !Tags.Has(a.Id, "broken") && !Tags.Has(a.Id, "spooky"));

            private bool Usable(Asset a) => !a.Hides && Belongs(a.Name) && !Stairs.Is(a.Id) && !NotAlone.IsMatch(a.Name) && !Stock.Odd.IsMatch(a.Name.Replace("rug", "", StringComparison.OrdinalIgnoreCase)) && !Wiring.IsCeilingLamp(a.Id);

            private bool Belongs(string name) => (_kind.Tag == "kitchen" || !OfKitchen.IsMatch(name)) && (_kind.Tag == "garage" || !OfGarage.IsMatch(name)) && !OfSchool.IsMatch(name) && (_old || !Dead.IsMatch(name));

            /// <summary>The things of these types that could be used, the best first.</summary>
            private List<Asset> Choice(Piece piece)
            {
                bool hangs = piece.Way is Way.Hang or Way.Above, on = piece.Way == Way.On;
                bool Stand(Asset a) => hangs ? a.Stands == Stands.Wall : on ? a.Stands == Stands.Top : a.Stands == Stands.Floor || a.Stands == Stands.Top && piece.Types[0] is "shoes" or "toilet roll" or "towel";
                IEnumerable<Asset> all = piece.Types.SelectMany(t => Tags.With(t)).Distinct().Select(Catalog.Get).Where(a => a != null && _packs.Contains(a.Pack) && Stand(a) && Usable(a) && (piece.Way != Way.Around || !NoDining.IsMatch(a.Name) || piece.By != "table") && a.Width <= piece.Widest && a.Depth <= MathF.Max(piece.Widest, 2f));
                List<Asset> fit = all.Where(Fits).ToList();
                // A clock or a plant for another room is better than none.
                if (fit.Count == 0) fit = all.Where(a => _old || !(Tags.Has(a.Id, "dirty") || Tags.Has(a.Id, "broken"))).ToList();
                float Score(Asset a)
                {
                    float score = (float)_random.NextDouble() + (a.Pack == _main ? 0.6f : 0f);
                    if (_old && (Tags.Has(a.Id, "worn") || Tags.Has(a.Id, "dirty"))) score += 0.8f;
                    foreach (string colour in Tags.Of(a.Id, TagKind.Colour)) if (_colours.Contains(colour)) { score += 0.25f; break; }
                    return score;
                }
                return fit.Select(a => (a, score: Score(a))).OrderByDescending(p => p.score).Select(p => p.a).ToList();
            }

            private void Add(Piece piece)
            {
                // With only a little the first four are there, and of the rest about half.
                if (_random.NextDouble() >= piece.Chance * (_amount == 0 && Array.IndexOf(_kind.Pieces, piece) > 3 ? 0.5f : 1f)) return;
                int many = piece.Many + (piece.Every > 0f ? (int)(_area / piece.Every) : 0);
                bool around = piece.Way == Way.Around;
                if (!around && many > 1) many = Math.Max(1, (int)MathF.Round(many * (_amount switch { 0 => 0.5f, 1 => 1f, _ => 1.6f })));
                many -= around || piece.By != null ? 0 : _here.Count(i => !_added.Contains(i) && Is(i, piece.Types));
                if (many <= 0) return;
                List<ItemData> by = piece.By == null ? new List<ItemData> { null } : _here.Where(i => Is(i, Any(piece.By))).ToList();
                if (piece.Way == Way.Row) { Row(piece, many); return; }
                // Side by side things, like bedside tables and chairs, are all the same; the others all different.
                bool same = piece.Way is Way.Around or Way.Beside;
                List<Asset> choice = Choice(piece);
                foreach (ItemData anchor in by)
                {
                    if (anchor != null && !around && _here.Exists(o => o.Id != anchor.Id && !_added.Contains(o) && Is(o, piece.Types) && Layout.Away(anchor, o.X, o.Z) < 0.8f)) continue; // it has one already
                    int tries = 0;
                    foreach (Asset asset in choice.ToList())
                    {
                        if (many <= 0 || tries++ > 12) break;
                        int placed = Put(asset, piece, anchor, same ? many : 1);
                        if (placed == 0) continue;
                        many -= placed;
                        if (same) { choice.Remove(asset); choice.Insert(0, asset); break; }
                        choice.Remove(asset);
                        if (anchor != null) break;
                    }
                }
            }

            private static bool Is(ItemData item, string[] types) { foreach (string type in types) if (Tags.Has(item.Asset, type)) return true; return false; }

            // ── Where ───────────────────────────────────────────────────────────

            private ItemData New(Asset asset) => new() { Asset = asset.Id, Floor = _room.Floor, X = _room.MiddleX, Z = _room.MiddleZ, Control = Wiring.Usual(asset.Id) };

            /// <returns>How many were placed.</returns>
            private int Put(Asset asset, Piece piece, ItemData anchor, int many)
            {
                int placed = 0;
                switch (piece.Way)
                {
                    case Way.Wall: return AtWall(asset, _walls);
                    case Way.Facing:
                        int side = (int)MathF.Round(Placing.LooksTo(anchor) / 90f) & 3;
                        return AtWall(asset, _walls.Where(w => w.Side == side).ToList(), anchor) is > 0 and var facing ? facing : AtWall(asset, _walls);
                    case Way.Corner: return InCorner(asset);
                    case Way.Hang: return Hang(asset, null);
                    case Way.Above: return Hang(asset, anchor);
                    case Way.Middle:
                    {
                        RoomData tile = _tiles.MaxBy(t => t.Width * t.Depth);
                        ItemData item = New(asset);
                        (item.X, item.Z) = (tile.MiddleX, tile.MiddleZ);
                        var (w, _, d) = Layout.SizeOf(item);
                        // Along the room.
                        if (w > d != tile.Width > tile.Depth) item.Angle = 90f;
                        return Keep(item) ? 1 : 0;
                    }
                    case Way.Under:
                    {
                        ItemData item = New(asset);
                        if (!Placing.IsFlat(item)) return 0;
                        (item.X, item.Z) = (anchor.X, anchor.Z);
                        var (w, _, d) = Layout.SizeOf(item);
                        var (aw, ad) = Layout.Footprint(anchor);
                        if (w > d != aw > ad) item.Angle = 90f;
                        Placing.KeepIn(_map, item, Layout.RoomAt(_map, item) ?? _room);
                        return Keep(item) ? 1 : 0;
                    }
                    case Way.Before:
                    {
                        ItemData item = New(asset);
                        float look = Placing.LooksTo(anchor), away = Deep(anchor, look) + Deep(item, 0f, true) + (Placing.IsFlat(item) ? 0.05f : 0.4f);
                        item.Angle = Placing.Facing(item, look);
                        (item.X, item.Z) = (anchor.X + MathF.Sin(look * Rad) * away, anchor.Z + MathF.Cos(look * Rad) * away);
                        return Keep(item) ? 1 : 0;
                    }
                    case Way.Beside:
                    {
                        foreach (int way in _random.Next(2) == 0 ? new[] { 1, -1 } : new[] { -1, 1 })
                        {
                            if (placed >= many) break;
                            ItemData item = New(asset);
                            float look = Placing.LooksTo(anchor), right = (look + 90f) * Rad;
                            item.Angle = Placing.Facing(item, look);
                            float along = Deep(anchor, look + 90f) + Deep(item, look + 90f) + 0.04f, back = Deep(item, look) - Deep(anchor, look);
                            (item.X, item.Z) = (anchor.X + MathF.Sin(right) * along * way + MathF.Sin(look * Rad) * back, anchor.Z + MathF.Cos(right) * along * way + MathF.Cos(look * Rad) * back);
                            if (Keep(item)) placed++;
                        }
                        return placed;
                    }
                    case Way.Around: return ChairsAt(asset, anchor, many);
                    case Way.On:
                    {
                        List<Slot> slots = Slots.Of(anchor, 0.5f);
                        foreach (Slot slot in slots.OrderByDescending(s => s.Level).ThenBy(s => MathF.Abs(s.Right) + MathF.Abs(s.Forward)))
                            if (Slots.In(_here, anchor, slot) == null && Slots.Put(_here, anchor, slot, asset, out _) is { } item && Pay(asset)) { Take(item); return 1; }
                        return 0;
                    }
                }
                return 0;
            }

            /// <summary>Half the size of an item in a direction of the world; or of its own depth, however it is turned.</summary>
            private static float Deep(ItemData item, float direction, bool own = false)
            {
                if (own) direction = Placing.LooksTo(item);
                var (w, d) = Layout.Footprint(item);
                return MathF.Abs(MathF.Sin(direction * Rad)) > 0.7f ? w / 2f : d / 2f;
            }

            private int AtWall(Asset asset, List<WallSide> walls, ItemData before = null)
            {
                for (int tries = 0; tries < 14 && walls.Count > 0; tries++)
                {
                    WallSide wall = walls[_random.Next(walls.Count)];
                    ItemData item = New(asset);
                    // Before something at the other side as well as it goes; otherwise in the middle, in a corner or anywhere.
                    float along = before != null ? wall.Along(before.X, before.Z) + (tries / 2 * 0.25f) * (tries % 2 == 0 ? 1f : -1f)
                        : tries == 0 && asset.Width > 1.2f ? (wall.From + wall.To) / 2f : wall.From + (wall.To - wall.From) * _random.Next(0, 11) / 10f;
                    Placing.Against(item, wall, along);
                    if (Keep(item)) return 1;
                }
                return 0;
            }

            private int InCorner(Asset asset)
            {
                foreach (WallSide wall in _walls.OrderBy(_ => _random.Next()))
                    foreach (bool end in _random.Next(2) == 0 ? new[] { true, false } : new[] { false, true })
                    {
                        ItemData item = New(asset);
                        Placing.Against(item, wall, end ? wall.To : wall.From);
                        if (Keep(item)) return 1;
                    }
                return AtWall(asset, _walls);
            }

            /// <summary>Kitchens: everything side by side, along one wall as far as there is place, and then along the next one.</summary>
            private void Row(Piece piece, int many)
            {
                List<Asset> choice = Choice(piece);
                // Counters of one kind.
                if (choice.Count == 0) return;
                string pack = choice[0].Pack;
                choice = choice.OrderByDescending(a => a.Pack == pack).ToList();
                for (int n = 0, tries = 0; many > 0 && tries < 40; tries++)
                {
                    Asset asset = choice[n++ % choice.Count];
                    if (AtRow(asset)) many--;
                    else if (n >= choice.Count && tries >= choice.Count) return;
                }
            }

            private WallSide? _row;
            private float _rowAt;

            private bool AtRow(Asset asset)
            {
                foreach (WallSide wall in _row is { } now ? _walls.OrderByDescending(w => w == now).ToList() : _walls.OrderByDescending(w => w.To - w.From + (float)_random.NextDouble()).ToList())
                    for (float along = wall == _row ? _rowAt : wall.From; along < wall.To; along += 0.1f)
                    {
                        ItemData item = New(asset);
                        item.Angle = Placing.Facing(item, wall.Side * 90f + 180f);
                        float wide = wall.Of(Layout.Footprint(item)).wide;
                        if (along + wide > wall.To) break;
                        Placing.Against(item, wall, along + wide / 2f + 0.002f);
                        if (Kitchen.IsUnit(item)) Kitchen.Join(_map, _room, _here, item, wall, 0.02f, false, new List<Guide>());
                        if (!Keep(item)) continue;
                        (_row, _rowAt) = (wall, wall.Along(item.X, item.Z) + wide / 2f);
                        return true;
                    }
                return false;
            }

            private int ChairsAt(Asset asset, ItemData table, int many)
            {
                // Each side gets as many as fit; a desk only at its front.
                var (w, _, d) = Layout.SizeOf(table);
                bool desk = !Tags.Has(table.Asset, "table");
                float wide = MathF.Max(asset.Width, asset.Depth) + 0.12f;
                float look = (Placing.LooksTo(table) - table.Angle) * Rad;
                var sides = new List<(int right, int forward, float length)> { (1, 0, d), (-1, 0, d), (0, 1, w), (0, -1, w) };
                if (desk) sides.RemoveAll(s => s.right * MathF.Sin(look) + s.forward * MathF.Cos(look) < 0.7f);
                int placed = 0;
                foreach (var (right, forward, length) in sides.OrderByDescending(s => s.length))
                {
                    int here = Math.Max(1, (int)(length / wide));
                    for (int n = 0; n < here && placed < many; n++)
                    {
                        ItemData chair = New(asset);
                        Placing.Before(chair, table, right, forward, desk ? 0f : ((n + 0.5f) / here - 0.5f) * length);
                        if (Keep(chair, table)) placed++;
                        if (desk) break;
                    }
                }
                return placed;
            }

            private int Hang(Asset asset, ItemData above)
            {
                float top = above == null ? 0f : above.Y + Layout.SizeOf(above).height;
                List<WallSide> walls = _walls;
                if (above != null)
                {
                    int side = ((int)MathF.Round(Placing.LooksTo(above) / 90f) + 2) & 3;
                    walls = _walls.Where(w => w.Side == side && w.Away(above.X, above.Z) < Deep(above, side * 90f) + 0.2f).ToList();
                }
                for (int tries = 0; tries < (above == null ? 16 : 1) && walls.Count > 0; tries++)
                {
                    WallSide wall = walls[_random.Next(walls.Count)];
                    ItemData item = New(asset);
                    Placing.Against(item, wall, above != null ? wall.Along(above.X, above.Z) : wall.From + (wall.To - wall.From) * (_random.Next(1, 20) / 20f));
                    item.Y = Placing.RestHeight(_here, item);
                    if (above != null) item.Y = MathF.Max(item.Y, top + (above.Asset.Length > 0 && Tags.Has(asset.Id, "wall cabinet") ? 0.45f : 0.15f));
                    if (item.Y + asset.Height > Layout.Height - 0.05f) item.Y = Layout.Height - 0.05f - asset.Height;
                    if (item.Y > top && Keep(item)) return 1;
                }
                return 0;
            }

            // ── Whether ─────────────────────────────────────────────────────────

            /// <summary>Puts it in the map when nothing is wrong with it there.</summary>
            private bool Keep(ItemData item, ItemData table = null)
            {
                Asset asset = Catalog.Get(item.Asset);
                if (_map.Items.Count >= _most || !_tiles.Exists(t => t.Contains(item.X, item.Z))) return false;
                bool flat = Placing.IsFlat(item), hangs = asset.Stands == Stands.Wall;
                if (Inside(item) == false) return false;
                if (!flat)
                {
                    if (Placing.Problem(_map, _here, item) != null) return false;
                    foreach (WallPart part in _parts) if (InTheWay(part, item)) return false;
                    if (!hangs && table == null && Crowded(item)) return false;
                }
                else if (Placing.OverHole(_map, item) || _here.Exists(o => Placing.IsFlat(o) && Layout.Away(o, item.X, item.Z) < 0.5f)) return false; // a rug on a rug
                if (!Pay(asset)) return false;
                Take(item);
                if (flat || hangs && !_tight || _blocked || Ways() == null) return true;
                // Nobody would get past it.
                _map.Items.Remove(item);
                _here.Remove(item);
                _added.Remove(item);
                _left += Cost(asset);
                return false;
            }

            /// <summary>Rugs too: not through the walls.</summary>
            private bool Inside(ItemData item)
            {
                var (w, d) = Layout.Footprint(item);
                if (_tiles.Count > 1) return true;
                return item.X - w / 2f > _room.X + 0.08f && item.X + w / 2f < _room.East - 0.08f && item.Z - d / 2f > _room.Z + 0.08f && item.Z + d / 2f < _room.North - 0.08f;
            }

            /// <summary>Doors need place to open and to walk through; before a window only low things.</summary>
            private static bool InTheWay(WallPart part, ItemData item)
            {
                float height = Layout.SizeOf(item).height;
                if (part.Kind == WallKind.Window && Windows.SizeOf(part) is var size && (item.Y + height < size.Sill + 0.05f || item.Y > size.Sill + size.Height)) return false;
                if (part.Kind is WallKind.Door or WallKind.Passage or WallKind.Open && item.Y > 2.1f) return false;
                var (w, d) = Layout.Footprint(item);
                float along = part.AlongZ ? MathF.Abs(item.Z - part.Z) - d / 2f : MathF.Abs(item.X - part.X) - w / 2f;
                float away = part.AlongZ ? MathF.Abs(item.X - part.X) - w / 2f : MathF.Abs(item.Z - part.Z) - d / 2f;
                float free = part.Kind switch { WallKind.Door => item.Y > 0.5f ? 0.2f : 1.05f, WallKind.Passage or WallKind.Closet => 0.8f, WallKind.Breaker => 0.7f, WallKind.Window => 0.3f, _ => 0.2f };
                return along < Layout.WidthOf(part) / 2f + 0.08f && away < free;
            }

            /// <summary>In front of a bed, a cupboard or a sofa has to be some place, also when that came later.</summary>
            private bool Crowded(ItemData item)
            {
                foreach (ItemData o in _here)
                {
                    if (Placing.IsFlat(o) || Catalog.Get(o.Asset) is not { Stands: Stands.Floor }) continue;
                    if (Before(o, item) || Before(item, o)) return true;
                }
                return false;
            }

            private static bool Before(ItemData of, ItemData what)
            {
                Asset asset = Catalog.Get(of.Asset);
                if (asset == null || asset.Height < 0.7f || asset.Width < 0.5f || asset.Group == "Tables" || Placing.IsChair(asset) || Tags.Has(of.Asset, "plant") || Tags.Has(of.Asset, "floor lamp")) return false;
                float look = Placing.LooksTo(of), free = Tags.Has(of.Asset, "sofa") ? 0.3f : 0.55f;
                float sin = MathF.Sin(look * Rad), cos = MathF.Cos(look * Rad), dx = what.X - of.X, dz = what.Z - of.Z;
                float away = dx * sin + dz * cos - Deep(of, look) - Deep(what, look), along = MathF.Abs(dx * cos - dz * sin) - Deep(of, look + 90f) - Deep(what, look + 90f);
                return away > -0.1f && away < free && along < -0.05f;
            }

            private string Ways() => MapCheck.WaysIn(_map, _room, _parts).Problem;

            private static int Cost(Asset asset) => CostOf(asset);

            private bool Pay(Asset asset)
            {
                if (Cost(asset) > _left || _map.Items.Count >= _most) return false;
                _left -= Cost(asset);
                return true;
            }

            private void Take(ItemData item)
            {
                item.Id = _map.TakeId();
                _map.Items.Add(item);
                _here.Add(item);
                _added.Add(item);
                if (Catalog.Get(item.Asset) is { Stands: Stands.Floor }) _colours.UnionWith(Tags.Of(item.Asset, TagKind.Colour));
            }

            // ── Small things ────────────────────────────────────────────────────

            private readonly Dictionary<string, int> _used = new(StringComparer.Ordinal);

            /// <summary>Two of the same at most, and of some kinds only one.</summary>
            private bool Enough(Asset a, string type) => _used.GetValueOrDefault(a.Id) >= 2 || Array.IndexOf(Once, type) >= 0 && (_used.ContainsKey(type) || _here.Exists(i => Tags.Has(i.Asset, type)));

            /// <summary>On what was added; what is behind doors nobody sees, so that stays empty.</summary>
            private void Top(ItemData item)
            {
                Asset asset = Catalog.Get(item.Asset);
                if (asset is not { Table: true, Stands: not Stands.Top } || asset.Group is "Beds" or "Seats" || Tags.Has(item.Asset, "toilet") || Tags.Has(item.Asset, "bath") || Tags.Has(item.Asset, "cooker") || Placing.IsFlat(item)) return;
                List<Slot> slots = Slots.Of(item, 0.3f);
                if (Leaves.Shut(item.Asset).Any() && slots.Count > 0) { int top = slots.Max(s => s.Level); slots.RemoveAll(s => s.Level < top); }
                List<Asset> all = _kind.Small.SelectMany(t => Tags.With(t)).Distinct().Select(Catalog.Get).Where(a => a is { Stands: Stands.Top } && _packs.Contains(a.Pack) && Usable(a) && Fits(a) && a.Width <= 0.6f && a.Depth <= 0.6f).ToList();
                if (all.Count == 0) return;
                // Not from one long list, or most of it would be books.
                var byType = all.GroupBy(a => Tags.Of(a.Id, TagKind.Type).FirstOrDefault() ?? "").Select(g => (name: g.Key, all: g.ToList())).ToList();
                float full = _amount switch { 0 => 0.25f, 1 => 0.5f, _ => 0.8f };
                foreach (Slot slot in slots)
                {
                    if (_random.NextDouble() > full || Slots.In(_here, item, slot) != null) continue;
                    for (int tries = 0; tries < 10; tries++)
                    {
                        var (type, some) = byType[_random.Next(byType.Count)];
                        Asset small = some[_random.Next(some.Count)];
                        if (Enough(small, type) || Slots.Put(_here, item, slot, small, out _, _random.Next(-3, 4) * 5f) is not { } made || !Pay(small)) continue;
                        Take(made);
                        _used[small.Id] = _used.GetValueOrDefault(small.Id) + 1;
                        _used[type] = 1;
                        break;
                    }
                }
            }
        }
    }
}
