using System;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>A curtain of the catalogue that can hang at a window.</summary>
    /// <param name="Gap">The middle of the opening in it, as a part of its width from its own middle; nothing: it covers the whole window.</param>
    public sealed record CurtainStyle(Asset Asset, float? Gap)
    {
        public bool Closed => Gap == null;
    }

    /// <summary>Where a curtain hangs: its size, and how high its underside is above the floor.</summary>
    public readonly record struct CurtainSize(float Width, float Height, float Bottom, float Depth);

    /// <summary>The curtains to choose from, as <see cref="WallPart.Curtain"/>: those with their own pole, and a blind.</summary>
    public static class Curtains
    {
        private const float Beside = 0.12f, Above = 0.12f, Below = 0.15f, Highest = Layout.Height - 0.03f, Lowest = 0.02f, Deepest = 0.22f;

        public static readonly CurtainStyle[] All =
        {
            // Where the opening is was measured in the models.
            Of("blinds-narrow", 0f), Of("farmhouse-curtains-6", 0.108f), Of("farmhouse-curtains-10", -0.108f), Of("farmhouse-curtains-9"), Of("curtain-2"),
            Of("farmhouse-curtains", 0f), Of("farmhouse-curtains-2", 0.108f), Of("farmhouse-curtains-4", 0f), Of("farmhouse-curtains-5", 0.108f), Of("farmhouse-curtains-12", -0.092f),
            Of("curtains-3", 0f), Of("curtains-4", 0f), Of("curtains-6", 0f), Of("curtains-s-aa-2", 0f),
            Of("curtains-12", 0f), Of("curtains-8", 0f), Of("curtains-9", 0f), Of("curtains-10", -0.092f), Of("curtains-11")
        };

        /// <returns>Null for no curtain, and for one that this version doesn't know.</returns>
        public static CurtainStyle Get(string id) => string.IsNullOrEmpty(id) ? null : Array.Find(All, c => c.Asset.Id == id);

        /// <summary>A little bigger than the window, as far as there is wall.</summary>
        public static CurtainSize SizeAt(CurtainStyle curtain, WallPart window)
        {
            WindowSize size = Windows.SizeOf(window);
            float top = MathF.Min(size.Sill + size.Height + Above, Highest), bottom = MathF.Max(size.Sill - Below, Lowest);
            return new CurtainSize(size.Width + 2f * Beside, top - bottom, bottom, MathF.Min(curtain.Asset.Depth, Deepest));
        }

        private static CurtainStyle Of(string id, float? gap = null) => new(Catalog.Get(id) ?? throw new InvalidOperationException($"there is no curtain \"{id}\""), gap);
    }
}
