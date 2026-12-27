using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// The leaves of the game's doors, from doors.tsv. A door in a custom map is always the working door of Test_Level, with its hinge,
    /// lock and network parts; one of these takes the place of what is seen of it. How the list is made: Tools/catalog/doors.py
    /// </summary>
    public static class Doors
    {
        private static readonly Asset[] All = Load();
        /// <summary>Test_Level's own leaves, only for their measures.</summary>
        public static readonly Asset Inside = All.First(d => d.Id == "base-inside"), Front = All.First(d => d.Id == "base-front");
        /// <summary>Those that can be chosen; all but the double one come from other maps.</summary>
        public static readonly Asset[] Assets = All.Where(d => !d.Id.StartsWith("base-")).ToArray();
        public static readonly string[] Groups = Assets.Select(d => d.Group).Distinct().ToArray();

        /// <returns>Null for the usual door.</returns>
        public static Asset Get(string style) => string.IsNullOrEmpty(style) ? null : Array.Find(Assets, d => d.Id == style);

        /// <summary>The hole for a garage door. It needs that much wall, with a post on both sides.</summary>
        public const float GarageWide = 3f, GarageWall = GarageWide + 2f * Layout.Half;
        private static readonly HashSet<string> Garages = Assets.Where(d => d.Group == "Garage").Select(d => d.Id).ToHashSet();
        /// <summary>A wide one with its hinge at the top.</summary>
        public static bool IsGarage(string style) => !string.IsNullOrEmpty(style) && Garages.Contains(style);
        public static bool IsGarage(WallPart part) => part.Kind == WallKind.Door && IsGarage(part.Style);

        /// <summary>Two working doors in one frame, from Willow's kitchen. Test_Level has them too, so this one is copied whole.</summary>
        public const string Double = "door-double-willow";
        public const float DoubleWide = 1.72f;
        public static bool IsDouble(WallPart part) => part.Kind == WallKind.Door && part.Style == Double;

        /// <summary>The hole for a door that is wider than the usual ones; otherwise 0.</summary>
        public static float WideOf(string style) => IsGarage(style) ? GarageWide : style == Double ? DoubleWide : 0f;
        /// <summary>How much straight wall such a door needs, with a post on both sides.</summary>
        public static float WallOf(string style) => WideOf(style) + 2f * Layout.Half;
        /// <summary>Left and right are the same, so there is no other side for its hinge.</summary>
        public static bool IsEven(WallPart part) => part.Kind == WallKind.Door && WideOf(part.Style) > 0f;

        private static Asset[] Load()
        {
            using Stream stream = typeof(Doors).Assembly.GetManifestResourceStream("MapMaker.doors.tsv") ?? throw new InvalidOperationException("doors.tsv isn't in the mod");
            using var reader = new StreamReader(stream);
            return Catalog.Parse(reader.ReadToEnd());
        }
    }
}
