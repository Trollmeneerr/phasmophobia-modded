using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using GhostType = Il2Cpp.ValueTypePublicSealedObLiOb1InLi1BoStObUnique.EnumNPublicSealedvaSpWrPhPoBaJiMaReShUnique;
using Evidence = Il2Cpp.EnumPublicSealedvaNoEMSpulGhTeGhDo9vUnique;

namespace CustomGhosts
{
    /// <summary>One added ghost type: its number after the game's own, its name, its three evidences and its journal page.</summary>
    public sealed class CustomGhost
    {
        public int Id;
        public string Key;   // used in the text keys, like Journal_JibakureiTitle
        public string Name;
        public Evidence[] Evidence;

        /// <summary>
        /// Its page in the journal's Ghosts tab (GhostBookOrderMod shows it), written like the game's own pages:
        /// a line of lore, then "Strength: ..." and "Weakness: ...", separated by blank lines.
        /// </summary>
        public string Journal;

        /// <summary>Its hunting speed in m/s, before the game's own changes (difficulty, smudging, line of sight).
        /// 0 keeps the game's normal speed. Hundun, Jibakurei and Dybbuk have their own code in Behaviours.</summary>
        public float Speed;

        public GhostType Type => (GhostType)Id;
        public string TitleKey => $"Journal_{Key}Title";
    }

    /// <summary>
    /// The added ghosts. The game has 30 ghost types (numbers 0-30, 24 is "None"), which use 30 of the 35 possible sets of
    /// three evidences; the added ghosts use the five left. Echo, the sixth, shares the Spirit's set.
    /// </summary>
    public static class GhostTypes
    {
        public const int FirstId = 31;

        public static readonly CustomGhost Hundun = new()
        {
            Id = 31, Key = "Hundun", Name = "Hundun",
            Evidence = new[] { Evidence.EMF, Evidence.GhostOrb, Evidence.Temperature },
            Journal = "The Hundun is a faceless creature of primordial chaos. It has no eyes to see and no ears to hear, yet it tears through the world all the same.\n\n" +
                      "Strength: Hunduns are extremely fast during a hunt and can reach their prey from further away.\n\n" +
                      "Weakness: Hunduns cannot see or hear anything, so they wander blindly in the rough direction of their prey.",
        };

        public static readonly CustomGhost Jibakurei = new()
        {
            Id = 32, Key = "Jibakurei", Name = "Jibakurei",
            Evidence = new[] { Evidence.GhostOrb, Evidence.ultraViolet, Evidence.GhostWritingBook },
            Journal = "A Jibakurei is a spirit bound to the place where it died, unable to ever leave it. It guards one hiding place as its own.\n\n" +
                      "Strength: Anyone who hides in a Jibakurei's hiding place for too long will not come out alive.\n\n" +
                      "Weakness: Jibakurei always start their hunts from their hiding place.",
        };

        public static readonly CustomGhost Dybbuk = new()
        {
            Id = 33, Key = "Dybbuk", Name = "Dybbuk",
            Evidence = new[] { Evidence.SpiritBox, Evidence.Temperature, Evidence.DotsProjector },
            Journal = "A Dybbuk is a restless soul that clings to the living, refusing to move on to the afterlife.\n\n" +
                      "Strength: Smudging a Dybbuk during a hunt will only anger it, making it ignore the smoke and move much faster.\n\n" +
                      "Weakness: An angered Dybbuk will spare whoever smudged it, and Dybbuks are slow until their soul gets cleansed.",
        };

        public static readonly CustomGhost Kikimora = new()
        {
            Id = 34, Key = "Kikimora", Name = "Kikimora",
            Evidence = new[] { Evidence.ultraViolet, Evidence.Temperature, Evidence.DotsProjector },
            Journal = "A Kikimora is a house spirit of Slavic folklore that keeps the home in order and punishes those who do not.\n\n" +
                      "Strength: A messy house angers a Kikimora, and every door, light and belonging touched since its last hunt makes the next one faster.\n\n" +
                      "Weakness: Kikimoras roam often, but never throw objects, and a hunt calms their grudge over touched things.",
        };

        public static readonly CustomGhost WeepingAngel = new()
        {
            Id = 35, Key = "WeepingAngel", Name = "Weeping Angel",
            Evidence = new[] { Evidence.EMF, Evidence.GhostOrb, Evidence.GhostWritingBook },
            Journal = "A Weeping Angel is a spirit of cold stone that dreads being seen, and strikes when every eye is turned away.\n\n" +
                      "Strength: Weeping Angels are terrifyingly fast during a hunt while nobody is looking at them.\n\n" +
                      "Weakness: Shining a flashlight directly at a Weeping Angel will all but freeze it in place.",
        };

        // All 35 sets are used up, so it shares its evidence with the game's Spirit; its repeated interactions tell them apart.
        public static readonly CustomGhost Echo = new()
        {
            Id = 36, Key = "Echo", Name = "Echo",
            Evidence = new[] { Evidence.EMF, Evidence.SpiritBox, Evidence.GhostWritingBook },
            Journal = "An Echo is the fading remnant of a soul, doomed to relive its every act before it can be at rest.\n\n" +
                      "Strength: Echoes can reach any door, light switch or object in the house without ever leaving their room.\n\n" +
                      "Weakness: Moments after an Echo disturbs something, it is bound to do the very same thing again, unless it begins to hunt.",
        };

        // A plain ghost needs nothing more than this (see ADD-A-GHOST.md):
        //
        // public static readonly CustomGhost Example = new()
        // {
        //     Id = 37, Key = "Example", Name = "Example",
        //     Evidence = new[] { Evidence.EMF, Evidence.GhostOrb, Evidence.GhostWritingBook },
        //     Speed = 2f,
        //     Journal = "Lore.\n\nStrength: ...\n\nWeakness: ...",
        // };

        /// <summary>Every added ghost. A new one is only in the game once it is in this list.</summary>
        public static readonly IReadOnlyList<CustomGhost> All = new[] { Hundun, Jibakurei, Dybbuk, Kikimora, WeepingAngel, Echo };

        public static CustomGhost Get(int id) => All.FirstOrDefault(g => g.Id == id);
        public static CustomGhost Get(GhostType type) => Get((int)type);
        public static bool IsCustom(GhostType type) => Get(type) != null;
    }
}
