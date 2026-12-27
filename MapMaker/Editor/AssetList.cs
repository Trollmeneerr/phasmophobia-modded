using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using MapMaker.Data;

namespace MapMaker.Editor
{
    internal enum SortBy { Name, Small, Big }

    /// <summary>One thing to choose in the browser: an asset, a room, a look for walls or floors, or a cursed item (one of the four is set).</summary>
    internal sealed class Card
    {
        /// <summary>For favourites and recently used; null for own rooms, which already are a list of their own.</summary>
        public string Key;
        public string Name = "", Group = "", Map = "", Size = "";
        public Asset Asset;
        public LookData Look;
        public CursedKind Cursed;
        public MapData Room;
        /// <summary>A hiding place that was made here, once it is read, and the asset that is its picture.</summary>
        public MapData Hideout;
        public string Picture;
        public bool Own, Hides;
        /// <summary>Why an own room or hiding place can't be read.</summary>
        public string Problem;
        /// <summary>For sorting: square metres, and the name with numbers of equal length so that 10 comes after 9.</summary>
        public float Area;
        public string Order, Find;
        /// <summary>For the search: the name in small letters, and the words of its tags.</summary>
        public string Plain;
        public string[] TagWords = Array.Empty<string>();
        /// <summary>The name as it fits on a card of this width; worked out once.</summary>
        public float CutAt;
        public List<string> NameLines;
    }

    /// <summary>The tags that things must have to be shown: at most one of each kind. Null: any.</summary>
    internal sealed class TagFilter
    {
        private readonly string[] _tags = new string[Tags.Kinds];
        /// <summary>Goes up with every change, so that lists know when to look again.</summary>
        public int Version { get; private set; }
        public bool Any { get; private set; }

        public string this[TagKind kind]
        {
            get => _tags[(int)kind];
            set
            {
                if (_tags[(int)kind] == value) return;
                _tags[(int)kind] = value;
                Version++;
                Any = Array.Exists(_tags, t => t != null);
            }
        }

        public void Clear()
        {
            if (!Any) return;
            Array.Clear(_tags, 0, _tags.Length);
            Any = false;
            Version++;
        }

        /// <param name="but">Without looking at this kind.</param>
        public bool Fits(Asset asset, TagKind? but = null)
        {
            if (!Any) return true;
            if (asset == null) return false;
            for (int n = 0; n < _tags.Length; n++) if (_tags[n] != null && (int?)but != n && !Tags.Has(asset.Id, _tags[n])) return false;
            return true;
        }

        public override string ToString() => string.Join(", ", _tags.Where(t => t != null));
    }

    /// <summary>All cards of the browser, and which of them have to be seen. Only looks through them again when something about that changed.</summary>
    internal sealed class AssetList
    {
        public const int All = 0, Recent = 1, Stars = 2, Rooms = 3, Own = 4, Looks = 5, Cursed = 6, FirstGroup = 7;
        private static readonly string[] Fixed = { "All", "Recent", "Favourites", "Ready-made rooms", "My rooms", "Walls and floors", "Cursed items" };
        private static readonly string[] Order = { "Hiding places", "Seats", "Tables", "Beds", "Storage", "Kitchen", "Bathroom", "Lamps", "Electronics", "Decoration", "Kids", "Hobby", "Garage", "Garden", Catalog.OutsideGroup, "Medical", "School", "Prison", "Camping", "Food", "Books", "Small things", "Building parts", "Other" };

        private readonly Kept _kept;
        private List<Card> _assets, _rooms, _looks, _cursed, _own = new(), _hideouts = new();
        private Dictionary<string, Card> _byKey;
        private (int group, string search, string filter, SortBy sort, int version, int tags) _shownFor;
        private List<Card> _shown;
        private int[] _counts;
        private (string map, int tags) _countedFor;
        private int _version;

        public string[] Groups { get; private set; }

        public AssetList(IEnumerable<Asset> assets, Kept kept)
        {
            _kept = kept;
            Use(assets);
        }

        /// <summary>Other assets than those of the mod itself are only for tests.</summary>
        public void Use(IEnumerable<Asset> assets)
        {
            List<Card> Ready(IEnumerable<Card> cards)
            {
                var list = cards.ToList();
                foreach (Card c in list)
                {
                    (c.Order, c.Find) = (Regex.Replace(c.Name.ToLowerInvariant(), @"\d+", m => m.Value.PadLeft(5, '0')), SearchWords.Plain($"{c.Name} {c.Group} {c.Map}{(c.Asset?.Hides == true ? " hiding place hide" : "")}"));
                    c.Plain = SearchWords.Plain(c.Name);
                    if (c.Asset != null) c.TagWords = Tags.Of(c.Asset.Id).SelectMany(SearchWords.WordsOf).Distinct().ToArray();
                }
                return list;
            }
            _assets = Ready(assets.Select(a => new Card { Key = a.Id, Name = a.Name, Group = a.Group, Map = a.Id is Catalog.Barrier or Catalog.Hideout ? "Map Maker" : MapName(a.Pack), Size = SizeOf(a, false), Asset = a, Area = a.Width * a.Depth })).OrderBy(c => c.Order, StringComparer.Ordinal).ToList();
            _rooms = Ready(Presets.Rooms.Select(r => new Card { Key = "room:" + r.Name, Name = r.Name, Group = r.Group, Room = r.Room, Size = SizeOf(r.Room), Area = AreaOf(r.Room) })); // by kind already
            _looks = Ready(Data.Looks.All.Where(l => l.Kind <= LookKind.Ceiling).Select(l => new Card { Key = l.Key, Name = l.Name, Group = l.Kind == LookKind.Ceiling ? "Ceilings" : $"{l.Kind}s: {l.Group.ToLowerInvariant()}", Map = MapName(l.Pack), Size = MapName(l.Pack), Look = l }));
            _cursed = Ready(Data.Cursed.All.Select(k => new Card { Key = k.Picture, Name = k.Name, Group = "Cursed items", Map = "cursed possessions", Cursed = k }));
            _byKey = new Dictionary<string, Card>(StringComparer.Ordinal);
            foreach (Card c in _assets.Concat(_rooms).Concat(_looks).Concat(_cursed)) _byKey[c.Key] = c;
            Groups = Fixed.Concat(_assets.Select(c => c.Group).Distinct().OrderBy(g => Array.IndexOf(Order, g) is >= 0 and var n ? n : Order.Length)).ToArray();
            Changed();
        }

        /// <summary>As big as it looks; the crown of a tree counts.</summary>
        public static string SizeOf(Asset a, bool exact)
        {
            System.Numerics.Vector3 s = Catalog.LooksLike(a);
            if (exact) return s.X >= 30f ? $"{s.X:0} x {s.Z:0} m, {s.Y:0} m high" : $"{s.X:0.00} x {s.Z:0.00} m, {s.Y:0.00} m high";
            return a.Group != Catalog.OutsideGroup ? $"{s.X:0.0} x {s.Z:0.0} m" : s.X >= 10f || s.Y >= 10f ? $"{s.X:0} x {s.Z:0} x {s.Y:0} m" : $"{s.X:0.0} x {s.Z:0.0} x {s.Y:0.0} m";
        }

        public static string SizeOf(MapData room) => Shape.Around(room.Rooms) is var a ? $"{a.X1 - a.X0:0.#} x {a.Z1 - a.Z0:0.#} m" : "";
        public static float AreaOf(MapData room) => room.Rooms.Sum(r => r.Width * r.Depth);

        public void UseOwn(IEnumerable<string> names)
        {
            _own = names.Select(n => new Card { Name = n, Order = n.ToLowerInvariant(), Find = SearchWords.Plain(n), Plain = SearchWords.Plain(n), Own = true }).ToList();
            Changed();
        }

        /// <summary>The hiding places somebody saved: before the game's own.</summary>
        public void UseHideouts(IEnumerable<string> names)
        {
            _hideouts = names.Select(n => new Card { Name = n, Order = n.ToLowerInvariant(), Group = "Made by you", Find = SearchWords.Plain(n + " hiding place hide"), Plain = SearchWords.Plain(n), Own = true, Hides = true }).ToList();
            Changed();
        }

        public int HidingGroup => Math.Max(All, Array.IndexOf(Groups, Data.Hideout.Asset.Group));

        /// <summary>A star was given or taken, or there are other cards.</summary>
        public void Changed() { _version++; _counts = null; }

        // ── What to show ────────────────────────────────────────────────────────

        /// <summary>It is limited to a kind, not to one of the game's maps.</summary>
        public static bool HasKinds(int group) => group is Rooms or Looks;

        /// <summary>What the list can be limited to, with how many there are: the kinds of rooms, or else the game's maps.</summary>
        public List<(string name, int count)> Filters(int group) =>
            (HasKinds(group) ? (group == Rooms ? _rooms : _looks).GroupBy(c => c.Group) : _assets.GroupBy(c => c.Map).OrderBy(g => g.Key, StringComparer.Ordinal)).Select(g => (g.Key, g.Count())).ToList();

        /// <param name="map">Null: all maps.</param>
        public int Count(int group, string map, TagFilter tags = null)
        {
            if (_counts == null || _countedFor != (map, tags?.Version ?? 0))
            {
                _counts = new int[Groups.Length];
                _countedFor = (map, tags?.Version ?? 0);
                var at = Groups.Select((g, n) => (g, n)).Skip(FirstGroup).ToDictionary(g => g.g, g => g.n);
                foreach (Card c in _assets)
                    if ((map == null || c.Map == map) && (tags == null || tags.Fits(c.Asset))) { _counts[All]++; _counts[at[c.Group]]++; }
                if (map == null && tags is not { Any: true })
                {
                    _counts[All] += _hideouts.Count;
                    if (HidingGroup != All) _counts[HidingGroup] += _hideouts.Count;
                }
                (_counts[Rooms], _counts[Own], _counts[Looks], _counts[Cursed]) = (_rooms.Count, _own.Count, _looks.Count, _cursed.Count);
            }
            return group switch { Recent => _kept.Recent.Count(_byKey.ContainsKey), Stars => _kept.Stars.Count(_byKey.ContainsKey), _ => _counts[group] };
        }

        /// <param name="search">Not empty: looks through everything, not only the group.</param>
        /// <param name="filter">A name from <see cref="Filters"/>, or null.</param>
        /// <param name="tags">The tags the assets must have; ready-made and own rooms and looks have none.</param>
        public List<Card> Show(int group, string search, string filter, SortBy sort, TagFilter tags = null)
        {
            // Recently used things don't change places while they are looked at: a second click would hit another one.
            var now = (group, search, filter, sort, _version, tags?.Version ?? 0);
            if (_shown != null && now == _shownFor) return _shown;
            _shownFor = now;
            var words = new SearchWords(search);
            IEnumerable<Card> cards = Within(group, words.Any, filter);
            if (tags is { Any: true } && (words.Any || HasTags(group))) cards = cards.Where(c => tags.Fits(c.Asset));
            if (sort != SortBy.Name && (group != Recent || words.Any)) cards = sort == SortBy.Small ? cards.OrderBy(c => c.Area) : cards.OrderByDescending(c => c.Area);
            if (words.Any) cards = cards.Select(c => (card: c, fit: words.Fit(c.Plain, c.Find, c.TagWords))).Where(c => c.fit >= 0).OrderBy(c => c.fit).Select(c => c.card);
            return _shown = cards.ToList();
        }

        /// <summary>For "search everything": the best cards, without touching what the browser shows.</summary>
        public IEnumerable<Card> Find(SearchWords words, int most) =>
            Within(All, true, null).Select(c => (card: c, fit: words.Fit(c.Plain, c.Find, c.TagWords))).Where(c => c.fit >= 0).OrderBy(c => c.fit).Take(Math.Max(0, most)).Select(c => c.card);

        /// <summary>The group itself; when something is searched for, everything there is.</summary>
        private IEnumerable<Card> Within(int group, bool search, string filter)
        {
            IEnumerable<Card> cards = search ? _cursed.Concat(_assets).Concat(_rooms).Concat(_own).Concat(_hideouts).Concat(_looks) : group switch
            {
                All => filter == null ? _hideouts.Concat(_assets) : _assets,
                Recent => _kept.Recent.Select(k => _byKey.GetValueOrDefault(k)).Where(c => c != null),
                Stars => _assets.Concat(_rooms).Concat(_looks).Concat(_cursed).Where(c => _kept.HasStar(c.Key)),
                Rooms => _rooms,
                Own => _own,
                Looks => _looks,
                Cursed => _cursed,
                _ => (group == HidingGroup && filter == null ? _hideouts : Enumerable.Empty<Card>()).Concat(_assets.Where(c => c.Group == Groups[group]))
            };
            if (filter == null) return cards;
            return HasKinds(group) && !search ? cards.Where(c => c.Group == filter) : cards.Where(c => c.Map == filter || c.Asset == null && !search);
        }

        /// <summary>There are assets in it; rooms and looks have no tags.</summary>
        public static bool HasTags(int group) => group is not (Rooms or Own or Looks or Cursed);

        /// <summary>The tags of one kind that can still be chosen with all the rest as it is, with how many things there are of each.</summary>
        public List<(string name, int count)> Choices(TagKind kind, int group, string search, string filter, TagFilter tags)
        {
            var words = new SearchWords(search);
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (Card c in Within(group, words.Any, filter))
            {
                if (c.Asset == null || !tags.Fits(c.Asset, kind) || words.Any && words.Fit(c.Plain, c.Find, c.TagWords) < 0) continue;
                foreach (string tag in Tags.Of(c.Asset.Id, kind)) counts[tag] = counts.GetValueOrDefault(tag) + 1;
            }
            return Tags.Values(kind).Where(counts.ContainsKey).Select(t => (t, counts[t])).ToList();
        }

        // ── Words ───────────────────────────────────────────────────────────────

        /// <summary>A scene of the game as players know it.</summary>
        public static string MapName(string scene) => scene switch
        {
            null or "" or "Test_Level" => "Test level",
            "Nells_Diner" => "Nell's Diner",
            "Brownstone_High_School" => "Brownstone",
            _ => Regex.Replace(scene, "_(Street|Road)?_?(House|Farmhouse|Campsite)$", "").Replace('_', ' ')
        };

        public static string UseOf(Asset a) => a.Niche ? "Players can hide behind this: its back to a wall" : a.Hides ? "Players can hide in this" : a.Stands switch
        {
            Stands.Top => "Small: belongs on furniture",
            Stands.Wall => "Hangs on a wall",
            Stands.Ceiling => "Hangs from the ceiling",
            _ => "Stands on the floor"
        };
    }
}
