using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MapMaker.Data
{
    /// <summary>What <see cref="MoreTags"/> says something about.</summary>
    public enum MoreKind { Map, FoundIn, Size, CanDo, Cost }

    /// <summary>A kind of tag from tags.tsv or from <see cref="MoreTags"/>, for filters and lists that take both.</summary>
    public readonly record struct AnyKind(int Slot)
    {
        public static readonly int Count = Tags.Kinds + Enum.GetValues<MoreKind>().Length;
        public static implicit operator AnyKind(TagKind kind) => new((int)kind);
        public static implicit operator AnyKind(MoreKind kind) => new(Tags.Kinds + (int)kind);
        private bool IsMore => Slot >= Tags.Kinds;
        private MoreKind More => (MoreKind)(Slot - Tags.Kinds);

        public bool Has(Asset asset, string tag) => IsMore ? Array.IndexOf(MoreTags.Of(asset, More), tag) >= 0 : Tags.Has(asset.Id, tag);
        public IEnumerable<string> Of(Asset asset) => IsMore ? MoreTags.Of(asset, More) : Tags.Of(asset.Id, (TagKind)Slot);
        /// <summary>Tags as they come in a list: sizes from small to big, the rest by name.</summary>
        public IEnumerable<string> Sorted(IEnumerable<string> tags) => this == MoreKind.Size ? tags.OrderBy(t => Array.IndexOf(MoreTags.Sizes, t)) : tags.OrderBy(t => t, StringComparer.Ordinal);
    }

    /// <summary>
    /// Tags that nobody has to write down, because the catalogue says it already: the map and the room of the game a model was
    /// taken from, how big it is, what can be done with it and what it costs. Not in tags.tsv, so they don't count for its 10.
    /// </summary>
    public static class MoreTags
    {
        public static readonly string[] Sizes = { "tiny", "small", "medium", "large", "huge" };
        /// <summary>The longest side from which it is the next size, in metres: a cup, a lamp, a chair, a table, and beds and wardrobes.</summary>
        private static readonly float[] From = { 0.2f, 0.5f, 1.2f, 2.2f };
        public const string PickUp = "can be picked up", Holds = "things fit on it", Shelves = "has shelves", InWindow = "can stand in a window", NoIds = "no network ID", NoMap = "loads no other map";

        /// <summary>The words they are searched by, where the tag itself has words that are in everything ("can", "it").</summary>
        private static readonly Dictionary<string, string> Search = new(StringComparer.Ordinal) { [PickUp] = "pickup", [Holds] = "surface", [Shelves] = "shelf", [InWindow] = "", [NoIds] = "", [NoMap] = "" };

        /// <summary>Rooms by the words in their name in the game, the first that fits. What isn't here has no clear name.</summary>
        private static readonly (Regex words, string room)[] Rooms = new[]
        {
            ("nursery", "nursery"), ("attic", "attic"), ("morgue", "morgue"), ("chapel", "chapel"), ("basement|boiler ?house", "basement"), ("cafeteria", "cafeteria"), ("locker room", "locker room"),
            ("security|central control", "security room"), ("cell|[ab] block", "cell block"), ("class ?room|lecture", "classroom"), ("hospital|infirmary|examination|operating|nurse", "hospital room"),
            ("princess|space ?room|child|kids|boys bedroom|girls bedroom|twin ?bedroom", "kids room"), ("bathroom|toilet|en ?suite", "bathroom"), ("wardrobe|closet", "walk-in wardrobe"), ("bedroom|dorm|servants room|(fe)?male room", "bedroom"),
            ("food store|dairy|cooler|kitchen storage", "pantry"), ("kitchen|scullery|bakehouse", "kitchen"), ("tea ?room", "tea room"), ("dining", "dining room"), ("trophy", "trophy room"), ("living ?room|day room", "living room"),
            ("artist", "art studio"), ("seamstress", "sewing room"), ("hobby", "hobby room"), ("gamer|games room", "games room"), ("gym|basketball", "gym"), ("library", "library"), ("break room", "break room"),
            ("office|study", "office"), ("utility|laundry|white ?goods|linen|wash house", "laundry"), ("garage", "garage"), ("green ?house", "greenhouse"), ("tent", "tent"), ("campfire|campsite|picnic|lovers", "campsite"),
            ("reception|waiting|visit", "reception"), ("foyer|hallway|corridor|entrance|lobby", "hallway"), ("lantern", "lantern room"), ("maintenance|storage", "storeroom"), ("garden|porch|courtyard|side ?path", "garden"), ("exterior|outside|car ?park|truck", "outside")
        }.Select(r => (new Regex($@"\b(?:{r.Item1})", RegexOptions.CultureInvariant), r.Item2)).ToArray();

        private static readonly ConcurrentDictionary<Asset, string[][]> Known = new(ReferenceEqualityComparer.Instance);
        private static readonly ConcurrentDictionary<string, string> RoomOfStep = new(StringComparer.Ordinal); // many things stand in the same room

        /// <summary>Of one kind; worked out when it is asked for the first time.</summary>
        public static string[] Of(Asset asset, MoreKind kind)
        {
            if (!Known.TryGetValue(asset, out string[][] all)) Known[asset] = all = Make(asset);
            return all[(int)kind];
        }

        /// <summary>The words it is found by besides its name and its other tags.</summary>
        public static IEnumerable<string> WordsOf(Asset asset) => Enum.GetValues<MoreKind>().SelectMany(k => Of(asset, k)).SelectMany(t => SearchWords.WordsOf(Search.TryGetValue(t, out string words) ? words : t));

        /// <summary>A scene of the game as players know it.</summary>
        public static string MapName(string scene) => scene switch
        {
            null or "" or "Test_Level" => "Test level",
            "Nells_Diner" => "Nell's Diner",
            "Brownstone_High_School" => "Brownstone",
            _ => Regex.Replace(scene, "_(Street|Road)?_?(House|Farmhouse|Campsite)$", "").Replace('_', ' ')
        };

        /// <summary>Made by this mod, so it comes from no map.</summary>
        private static bool IsOurs(Asset asset) => asset.Id is Catalog.Barrier or Catalog.Hideout || Stairs.Is(asset.Id);

        private static string[][] Make(Asset asset)
        {
            var can = new List<string>();
            var item = new ItemData { Asset = asset.Id, Control = Wiring.Usual(asset.Id) };
            if (Handling.CanPickUp(item)) can.Add(PickUp);
            if (asset.Table) can.Add(Holds);
            if (asset.Group != "Seats" && asset.Stands != Stands.Ceiling && Placing.Levels(asset).Count > 1) can.Add(Shelves);
            if (InOpening.MayBeAnywhere(item)) can.Add(InWindow);
            var cost = new List<string>();
            if (Works.Cost(new MapData { Items = { item } }) == 0) cost.Add(NoIds);
            if (LoadsNothing(asset)) cost.Add(NoMap);
            static string[] One(string tag) => tag == null ? Array.Empty<string>() : new[] { tag };
            bool box = asset.Id is Catalog.Barrier or Catalog.Hideout; // as big as somebody makes it
            return new[] { One(IsOurs(asset) ? null : MapName(asset.Pack)), One(RoomOf(asset)), One(box ? null : SizeOf(asset)), can.ToArray(), cost.ToArray() };
        }

        /// <summary>Not for itself, and not for a thing that it borrows its scripts from.</summary>
        private static bool LoadsNothing(Asset asset)
        {
            bool Here(string id) => id == null || Catalog.Get(id) is not { Pack.Length: > 0 };
            return asset.Pack == "" && Here(Works.LenderOf(asset.Id)?.Asset) && Leaves.LendersOf(asset.Id).All(Here);
        }

        private static string SizeOf(Asset asset)
        {
            var whole = Catalog.LooksLike(asset);
            float longest = MathF.Max(whole.X, MathF.Max(whole.Y, whole.Z));
            int n = 0;
            while (n < From.Length && longest >= From[n]) n++;
            return Sizes[n];
        }

        /// <summary>The room in the game it stands in, or null when its name isn't clear.</summary>
        public static string RoomOf(Asset asset)
        {
            string[] steps = asset.Path.Split('/');
            // The last step is the thing itself. The nearest room around it goes first.
            for (int n = steps.Length - 2; n >= 0; n--)
            {
                string step = steps[n];
                bool lighthouse = n > 0 && steps[n - 1] == "Lighthouse";
                if (!lighthouse && !step.StartsWith("ROOM_") && !step.StartsWith("AREA_") && !step.StartsWith("ZONE_Exterior") && !step.Contains("_ROOM") && step != "Exterior") continue;
                if (RoomOfStep.GetOrAdd(step, Named) is { Length: > 0 } room) return room;
            }
            return null;
        }

        private static string Named(string step)
        {
            // "ROOM_MasterBedroom_R0" is "master bedroom r0".
            string name = Regex.Replace(Regex.Replace(step, "^(ROOM|AREA|ZONE)_|_ROOM", ""), "(?<=[a-z])(?=[A-Z])|_", " ").ToLowerInvariant();
            foreach (var (words, room) in Rooms) if (words.IsMatch(name)) return room;
            return "";
        }
    }
}
