using System;
using System.Collections.Generic;
using System.Linq;

namespace NavMeshFixer
{
    /// <summary>
    /// Every event version of a map, measured against the map's normal ("None") version in the game files of 0.21.1.0:
    /// how much of the walkable floor differs. Decorations alone change it by 0–4%; more means the event's navmesh is
    /// outdated. Used by the "Outdated or missing" setting; by default every event map is fixed, except the ones that are up to date.
    /// Update 0.21.1.0 built the navmeshes of Edgefield's events, Maple Lodge Holiday and Nell's Diner Holiday again. Edgefield's normal
    /// one was left as it was, although the map changed, so there the event's own navmesh is the better one.
    /// </summary>
    public static class KnownMaps
    {
        public const string MeasuredVersion = "0.21.1.0";
        public static bool IsMeasuredVersion => UnityEngine.Application.version == MeasuredVersion;
        public const float OutdatedPercent = 4f;

        public sealed class Variant
        {
            public Variant(string scene, float differentPercent, bool missing = false, bool upToDate = false) =>
                (Scene, DifferentPercent, Missing, UpToDate) = (scene, differentPercent, missing, upToDate);

            /// <summary>The event's scene, like "Willow_Street_House Holiday".</summary>
            public string Scene { get; }
            public float DifferentPercent { get; }
            /// <summary>The event version has no navmesh at all: the ghost can't walk.</summary>
            public bool Missing { get; }
            /// <summary>The game built this navmesh again for the current map, so it is better than the normal map's one.</summary>
            public bool UpToDate { get; }
            public bool Outdated => Missing || (!UpToDate && DifferentPercent > OutdatedPercent);
            public string Map => Scene[..Scene.LastIndexOf(' ')];
            public string Season => Scene[(Scene.LastIndexOf(' ') + 1)..];

            public string Finding => Missing ? "no navmesh at all" : $"{DifferentPercent:0.#}% different";
        }

        public static readonly IReadOnlyList<Variant> All = new[]
        {
            new Variant("Bleasdale_Farmhouse Easter", 0.6f),
            new Variant("Bleasdale_Farmhouse Halloween", 0.1f),
            new Variant("Bleasdale_Farmhouse Holiday", 0.8f),
            new Variant("Camp_Woodwind Easter", 0f, missing: true),
            new Variant("Camp_Woodwind Halloween", 0.9f),
            new Variant("Camp_Woodwind Holiday", 0.7f),
            new Variant("Edgefield_Street_House Easter", 3.3f, upToDate: true),
            new Variant("Edgefield_Street_House Halloween", 14.9f, upToDate: true),
            new Variant("Edgefield_Street_House Holiday", 0.9f, upToDate: true),
            new Variant("Grafton_Farmhouse Easter", 4.6f),
            new Variant("Grafton_Farmhouse Halloween", 1.4f),
            new Variant("Grafton_Farmhouse Holiday", 1.4f),
            new Variant("Maple_Lodge_Campsite Easter", 4.5f),
            new Variant("Maple_Lodge_Campsite Holiday", 0.3f, upToDate: true),
            new Variant("Nells_Diner Easter", 3.1f),
            new Variant("Nells_Diner Halloween", 0.1f),
            new Variant("Nells_Diner Holiday", 0.0f, upToDate: true),
            new Variant("Point_Hope Easter", 1.8f),
            new Variant("Point_Hope Halloween", 0.0f),
            new Variant("Point_Hope Holiday", 0.9f),
            new Variant("Ridgeview_Road_House Easter", 15.7f),
            new Variant("Ridgeview_Road_House Holiday", 4.8f),
            new Variant("Tanglewood_Street_House Easter", 5.3f),
            new Variant("Tanglewood_Street_House Halloween", 0.7f),
            new Variant("Tanglewood_Street_House Holiday", 1.3f),
            new Variant("Willow_Street_House Easter", 24.0f),
            new Variant("Willow_Street_House Halloween", 1.3f),
            new Variant("Willow_Street_House Holiday", 6.4f),
        };

        public static Variant Find(string scene) => All.FirstOrDefault(v => string.Equals(v.Scene, scene, StringComparison.OrdinalIgnoreCase));

        /// <summary>"Willow_Street_House" → "Willow Street House", "Nells_Diner" → "Nell's Diner".</summary>
        public static string Readable(string map) => map.Replace("Nells", "Nell's").Replace('_', ' ');
    }
}
