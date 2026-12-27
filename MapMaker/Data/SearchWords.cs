using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// What was typed in the search field, ready to compare: every word also as one thing instead of more ("chairs"), and with
    /// other words for the same ("couch"). All words have to fit, each in the name, the group, the map or the tags.
    /// </summary>
    public sealed class SearchWords
    {
        // Words for the same thing. What players type or what the names and tags say; it works both ways.
        private static readonly string[] Same =
        {
            "sofa couch settee", "fridge refrigerator", "grey gray", "colour color", "coloured colored", "wardrobe closet", "tv television telly", "bin trash garbage rubbish", "rug carpet", "tap faucet",
            "cooker stove oven", "cabinet cupboard", "phone telephone", "computer pc", "sink washbasin basin", "curtain drape", "diaper nappy", "bath bathtub tub", "toilet loo wc",
            "cushion pillow", "stairs staircase stairway", "photo photograph", "picture image", "car automobile", "garden yard", "wood wooden timber", "metal metallic", "bookcase bookshelf",
            "vacuum hoover", "tissue kleenex", "children child kid", "bicycle bike", "hallway corridor", "lamp light", "music musical", "plant houseplant", "campsite campground", "film movie", "soap handsoap",
            "crib cot", "torch flashlight", "pan pot", "drawers dresser", "bin wastebasket", "clothes clothing", "laundry utility", "jewellery jewelry", "armchair recliner", "plate dish", "amplifier amp"
        };
        // Only this way: the second is what the tags call it.
        private static readonly string[] Also =
        {
            "crimson red", "scarlet red", "maroon red", "burgundy red", "navy blue", "cyan blue", "teal blue", "turquoise blue", "azure blue", "lime green", "olive green", "violet purple", "lilac purple",
            "magenta pink", "cream beige", "ivory beige", "tan beige", "silver grey", "golden gold", "brass gold", "copper gold", "bronze brown", "transparent clear", "see-through clear",
            "old antique", "old worn", "vintage antique", "vintage retro", "used worn", "filthy dirty", "damaged broken", "destroyed broken", "new clean", "new modern", "contemporary modern", "creepy spooky", "scary spooky", "horror spooky",
            "nautical seaside", "maritime seaside", "farmhouse rustic", "country rustic", "lounge living", "restroom bathroom", "washroom bathroom", "ensuite bathroom", "nursery kids", "playroom kids", "workshop garage", "shed garage", "study office",
            "diner restaurant", "cafe restaurant", "bar restaurant", "school classroom", "jail prison", "asylum hospital", "clinic hospital", "cellar basement", "loft attic", "outside outdoor", "outdoors outdoor", "camping campsite",
            "textile fabric", "cloth fabric", "steel metal", "iron metal", "timber wood", "marble stone", "porcelain ceramic", "china ceramic", "pottery ceramic", "cutlery fork", "crockery kitchenware", "dishes kitchenware", "silverware cutlery",
            "seating seat", "openable opens", "noise sound", "lighting light", "nightstand bedside", "couch sofa", "plush soft", "teddy soft", "stuffed soft", "tabletop top", "vase pot", "veg vegetable", "groceries food", "vehicle car"
        };
        private static readonly Dictionary<string, string> Odd = new(StringComparer.Ordinal)
        {
            ["shelves"] = "shelf", ["knives"] = "knife", ["leaves"] = "leaf", ["loaves"] = "loaf", ["scarves"] = "scarf", ["mice"] = "mouse", ["cookies"] = "cookie", ["movies"] = "movie", ["children"] = "children", ["stairs"] = "stairs"
        };
        private static readonly Dictionary<string, string[]> Others = Read();
        private static readonly HashSet<string> TagWords = new(Enum.GetValues<TagKind>().SelectMany(Tags.Values).SelectMany(t => WordsOf(t)), StringComparer.Ordinal);
        /// <summary>A shorter beginning would fit nearly everything.</summary>
        private const int ShortestStart = 2;

        /// <summary>How well one word fits; lower is better.</summary>
        private const int InName = 0, IsTag = 1, SameInName = 2, SameTag = 3, StartOfTag = 4, Somewhere = 5, No = 100;

        private readonly record struct Word(string Typed, string One, string[] Others, bool Whole);
        private readonly Word[] _words;
        private readonly string _whole, _wholeOne;

        public SearchWords(string text)
        {
            string[] typed = Plain(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            _words = Array.ConvertAll(typed, w => One(w) is var one && Others.TryGetValue(one, out string[] others) ? new Word(w, one, others, TagWords.Contains(one)) : new Word(w, one, Array.Empty<string>(), TagWords.Contains(one)));
            (_whole, _wholeOne) = (string.Join(' ', typed), string.Join(' ', _words.Select(w => w.One)));
        }

        public bool Any => _words.Length > 0;

        /// <summary>"Kids' room" is also found without the apostrophe.</summary>
        public static string Plain(string text) => text.ToLowerInvariant().Replace("'", "");

        /// <summary>The words of a tag as they are compared.</summary>
        public static string[] WordsOf(string tag) => Array.ConvertAll(Plain(tag).Split(' ', StringSplitOptions.RemoveEmptyEntries), One);

        /// <summary>One of it: "chairs", "boxes", "shelves", "berries".</summary>
        public static string One(string word)
        {
            if (Odd.TryGetValue(word, out string odd)) return odd;
            if (word.Length < 4 || word[^1] != 's' || word[^2] is 's' or 'u' or 'i') return word;
            if (word.EndsWith("ies", StringComparison.Ordinal)) return word[..^3] + "y";
            if (word.EndsWith("xes", StringComparison.Ordinal) || word.EndsWith("ches", StringComparison.Ordinal) || word.EndsWith("shes", StringComparison.Ordinal) || word.EndsWith("sses", StringComparison.Ordinal)) return word[..^2];
            return word[..^1];
        }

        /// <summary>How well a card fits: 0 is the best, below 0 is not at all.</summary>
        /// <param name="name">Plain, as <see cref="Plain"/> makes it.</param>
        /// <param name="all">The name with the group, the map and whatever else it may be found by, plain too.</param>
        /// <param name="tags">The words of its tags, from <see cref="WordsOf"/>.</param>
        public int Fit(string name, string all, string[] tags)
        {
            int worst = 0;
            foreach (Word w in _words)
            {
                int now = Fit(w, name, all, tags);
                if (now == No) return -1;
                worst += now;
            }
            if (worst > 0) return 4 + worst;
            int rank = Rank(name, _whole);
            return _whole == _wholeOne ? rank : Math.Min(rank, Rank(name, _wholeOne));
        }

        private static int Fit(Word w, string name, string all, string[] tags)
        {
            if (StartsIn(name, w.Typed) || !ReferenceEquals(w.One, w.Typed) && StartsIn(name, w.One)) return InName;
            if (Array.IndexOf(tags, w.One) >= 0) return IsTag;
            foreach (string other in w.Others) if (StartsIn(name, other)) return SameInName;
            foreach (string other in w.Others) if (Array.IndexOf(tags, other) >= 0) return SameTag;
            // "Bed" is a tag of its own, so it isn't the beginning of "bedroom".
            if (!w.Whole && w.Typed.Length >= ShortestStart)
                foreach (string tag in tags) if (tag.StartsWith(w.Typed, StringComparison.Ordinal)) return StartOfTag;
            return all.Contains(w.Typed, StringComparison.Ordinal) || !ReferenceEquals(w.One, w.Typed) && all.Contains(w.One, StringComparison.Ordinal) ? Somewhere : No;
        }

        /// <summary>All words are in the name. 0: it is called exactly that. Then what it is one of ("table": "Coffee table, glass top" before "Table lamp"), names that start with it, and the rest.</summary>
        private static int Rank(string name, string whole)
        {
            if (name == whole) return 0;
            int comma = name.IndexOf(',');
            ReadOnlySpan<char> kind = comma < 0 ? name : name.AsSpan(0, comma);
            if (kind.EndsWith(whole, StringComparison.Ordinal) && (kind.Length == whole.Length || kind[kind.Length - whole.Length - 1] == ' ')) return 1;
            return name.StartsWith(whole, StringComparison.Ordinal) ? 2 : 3;
        }

        /// <summary>A word in the text starts with this.</summary>
        private static bool StartsIn(string text, string word)
        {
            for (int at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.Ordinal))
                if (at == 0 || !char.IsLetterOrDigit(text[at - 1])) return true;
            return false;
        }

        private static Dictionary<string, string[]> Read()
        {
            var found = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            void Add(string word, string other)
            {
                (word, other) = (One(word), One(other));
                if (word == other) return;
                if (!found.TryGetValue(word, out List<string> list)) found[word] = list = new List<string>();
                if (!list.Contains(other)) list.Add(other);
            }
            foreach (string line in Same)
            {
                string[] words = line.Split(' ');
                foreach (string a in words) foreach (string b in words) Add(a, b);
            }
            foreach (string line in Also) Add(line[..line.IndexOf(' ')], line[(line.IndexOf(' ') + 1)..]);
            return found.ToDictionary(f => f.Key, f => f.Value.ToArray(), StringComparer.Ordinal);
        }
    }
}
