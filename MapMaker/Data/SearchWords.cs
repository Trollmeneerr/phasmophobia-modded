using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>Something that can be searched for.</summary>
    public interface ISearched
    {
        /// <summary>Its name, as <see cref="SearchWords.Plain"/> makes it.</summary>
        string Plain { get; }
        /// <summary>The name with the group, the map and whatever else it may be found by, plain too.</summary>
        string Find { get; }
        /// <summary>The words of its tags, from <see cref="SearchWords.WordsOf"/>.</summary>
        string[] TagWords { get; }
        /// <summary>The words of its <see cref="MoreTags"/>; these come after the others.</summary>
        string[] MoreWords { get; }
    }

    /// <summary>
    /// What was typed in the search field, ready to compare: every word also as one thing instead of more ("chairs"), and with
    /// other words for the same ("couch"). All words have to fit, each in the name, the group, the map or the tags. A word with
    /// a "-" before it leaves out what is called or tagged so. <see cref="For"/> also forgives a wrong letter.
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
            "crib cot", "torch flashlight", "pan pot", "drawers dresser", "bin wastebasket", "clothes clothing", "laundry utility", "jewellery jewelry", "armchair recliner", "plate dish", "amplifier amp",
            "large big", "tiny mini", "huge giant enormous", "radiator heater", "blanket duvet", "worktop countertop", "pushchair pram stroller buggy", "speaker loudspeaker", "ladder stepladder",
            "morgue mortuary", "greenhouse glasshouse conservatory", "reception lobby", "gym gymnasium", "pantry larder", "campfire bonfire"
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
            "seating seat", "openable opens", "noise sound", "lighting light", "nightstand bedside", "couch sofa", "plush soft", "teddy soft", "stuffed soft", "tabletop top", "vase pot", "veg vegetable", "groceries food", "vehicle car",
            "little small", "scary spooky", "creepy spooky", "haunted spooky", "vintage antique", "victorian antique", "damaged broken", "smashed broken", "filthy dirty", "contemporary modern",
            "foyer hallway", "entrance hallway", "canteen cafeteria", "cell prison", "studio art", "farmhouse bleasdale", "farmhouse grafton", "asylum sunny", "lighthouse hope", "school brownstone", "highschool brownstone", "restaurant diner", "campsite camp",
            "throwable pickup", "holdable pickup", "grabbable pickup", "shelving shelf", "newspaper paper", "artwork painting"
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
        private const int InName = 0, IsTag = 2, IsMore = 3, SameInName = 4, SameTag = 6, SameMore = 7, StartOfTag = 8, StartOfMore = 9, Somewhere = 10, WrongLetter = 12, No = 1000;
        /// <summary>From how many letters on one may be wrong; shorter words look too much like each other.</summary>
        private const int LeastWrong = 5;

        /// <param name="Near">Words that differ from it in one letter; null: it has to be right.</param>
        private readonly record struct Word(string Typed, string One, string[] Others, bool Whole, Word[] Near = null);
        private readonly Word[] _words, _without;
        private readonly string _whole, _wholeOne;

        public SearchWords(string text)
        {
            string[] typed = Plain(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            _words = typed.Where(w => w[0] != '-').Select(WordOf).ToArray();
            _without = typed.Where(w => w[0] == '-').Select(w => w.Trim('-')).Where(w => w != "").Select(WordOf).ToArray();
            (_whole, _wholeOne) = Join(_words);
        }

        private SearchWords(Word[] words, Word[] without)
        {
            (_words, _without) = (words, without);
            (_whole, _wholeOne) = Join(words);
        }

        private static (string, string) Join(Word[] words) => (string.Join(' ', words.Select(w => w.Typed)), string.Join(' ', words.Select(w => w.One)));
        private static Word WordOf(string typed) => One(typed) is var one && Others.TryGetValue(one, out string[] others) ? new Word(typed, one, others, TagWords.Contains(one)) : new Word(typed, one, Array.Empty<string>(), TagWords.Contains(one));

        public bool Any => _words.Length + _without.Length > 0;

        // ── When nothing fits ───────────────────────────────────────────────────

        /// <summary>The words that find something in all this: as they were typed; or else with one wrong letter in words that are nowhere; or else without one word.</summary>
        /// <param name="left">The word that was left out, or null.</param>
        public static SearchWords For(string text, IReadOnlyList<ISearched> all, out string left)
        {
            left = null;
            var words = new SearchWords(text);
            if (words._words.Length == 0 || words.Best(all) != No) return words;
            SearchWords near = words.Forgiving(all);
            if (near != null && near.Best(all) != No) return near;
            near ??= words;
            // What it is says more than how it is, so the word goes without which the rest fits best; when it makes no difference the last one.
            (SearchWords found, int best) = (null, No);
            for (int n = near._words.Length - 1; n >= 0 && near._words.Length > 1; n--)
            {
                var rest = new SearchWords(near._words.Where((_, k) => k != n).ToArray(), near._without);
                if (rest.Best(all) is var fit && fit < best) (found, best, left) = (rest, fit, near._words[n].Typed);
            }
            return found ?? words;
        }

        /// <summary>How well the best of them fits.</summary>
        private int Best(IReadOnlyList<ISearched> all)
        {
            int best = No;
            for (int n = 0; n < all.Count && best > 0; n++) if (Fit(all[n]) is >= 0 and var fit && fit < best) best = fit;
            return best;
        }

        /// <summary>The same with a wrong letter allowed in every word that fits nothing by itself; null when that finds no other words.</summary>
        private SearchWords Forgiving(IReadOnlyList<ISearched> all)
        {
            HashSet<string> known = null;
            Word[] now = null;
            for (int n = 0; n < _words.Length; n++)
            {
                Word w = _words[n];
                if (w.Typed.Length < LeastWrong || all.Any(c => Fit(w, c.Plain, c.Find, c.TagWords, c.MoreWords) != No)) continue;
                if (known == null)
                {
                    known = new HashSet<string>(Others.Keys, StringComparer.Ordinal);
                    foreach (ISearched c in all)
                    {
                        known.UnionWith(c.Plain.Split(Between, StringSplitOptions.RemoveEmptyEntries));
                        known.UnionWith(c.TagWords);
                        known.UnionWith(c.MoreWords);
                    }
                }
                Word[] near = known.Where(k => OneWrong(w.Typed, k)).OrderBy(k => k, StringComparer.Ordinal).Select(WordOf).ToArray();
                if (near.Length > 0) (now ??= (Word[])_words.Clone())[n] = w with { Near = near };
            }
            return now == null ? null : new SearchWords(now, _without);
        }
        private static readonly char[] Between = { ' ', ',', '(', ')', '-', '/', '.' };

        /// <summary>One letter is another one, too many, missing, or has changed places with the next.</summary>
        internal static bool OneWrong(string a, string b)
        {
            if (Math.Abs(a.Length - b.Length) > 1 || a == b) return false;
            if (a.Length > b.Length) (a, b) = (b, a);
            int at = 0;
            while (at < a.Length && a[at] == b[at]) at++;
            ReadOnlySpan<char> restA = a.AsSpan(at), restB = b.AsSpan(at);
            if (a.Length < b.Length) return restA.SequenceEqual(restB[1..]);
            return restA[1..].SequenceEqual(restB[1..]) || restA.Length > 1 && restA[0] == restB[1] && restA[1] == restB[0] && restA[2..].SequenceEqual(restB[2..]);
        }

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

        /// <summary>How well something fits: 0 is the best, below 0 is not at all.</summary>
        public int Fit(ISearched one)
        {
            var (name, all, tags, more) = (one.Plain, one.Find, one.TagWords, one.MoreWords);
            int worst = 0;
            foreach (Word w in _words)
            {
                int now = Fit(w, name, all, tags, more);
                if (now == No) return -1;
                worst += now;
            }
            foreach (Word w in _without) if (IsSo(w, name, tags, more)) return -1;
            if (worst > 0 || _words.Length == 0) return 4 + worst;
            int rank = Rank(name, _whole);
            return _whole == _wholeOne ? rank : Math.Min(rank, Rank(name, _wholeOne));
        }

        /// <summary>For a word with "-": only whole words, or "-red" would leave out what is "bored".</summary>
        private static bool IsSo(Word w, string name, string[] tags, string[] more)
        {
            if (IsWord(name, w.Typed) || IsWord(name, w.One) || Array.IndexOf(tags, w.One) >= 0 || Array.IndexOf(more, w.One) >= 0) return true;
            // What is a tag itself says exactly what it means.
            if (!w.Whole) foreach (string other in w.Others) if (IsWord(name, other) || Array.IndexOf(tags, other) >= 0) return true;
            return false;
        }

        private static int Fit(Word w, string name, string all, string[] tags, string[] more)
        {
            if (w.Near != null)
            {
                int best = No;
                foreach (Word near in w.Near) best = Math.Min(best, Fit(near, name, all, tags, more));
                return best >= Somewhere ? No : WrongLetter + best;
            }
            if (StartsIn(name, w.Typed) || !ReferenceEquals(w.One, w.Typed) && StartsIn(name, w.One)) return InName;
            if (Array.IndexOf(tags, w.One) >= 0) return IsTag;
            if (Array.IndexOf(more, w.One) >= 0) return IsMore;
            foreach (string other in w.Others) if (StartsIn(name, other)) return SameInName;
            foreach (string other in w.Others) if (Array.IndexOf(tags, other) >= 0) return SameTag;
            foreach (string other in w.Others) if (Array.IndexOf(more, other) >= 0) return SameMore;
            // "Bed" is a tag of its own, so it isn't the beginning of "bedroom".
            if (!w.Whole && w.Typed.Length >= ShortestStart)
            {
                foreach (string tag in tags) if (tag.StartsWith(w.Typed, StringComparison.Ordinal)) return StartOfTag;
                foreach (string tag in more) if (tag.StartsWith(w.Typed, StringComparison.Ordinal)) return StartOfMore;
            }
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

        /// <summary>It is a whole word of the text, also when that says there are more of it.</summary>
        private static bool IsWord(string text, string word)
        {
            for (int at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.Ordinal))
            {
                int end = at + word.Length;
                if (at > 0 && char.IsLetterOrDigit(text[at - 1])) continue;
                if (end < text.Length && text[end] == 's') end++;
                if (end == text.Length || !char.IsLetterOrDigit(text[end])) return true;
            }
            return false;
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
