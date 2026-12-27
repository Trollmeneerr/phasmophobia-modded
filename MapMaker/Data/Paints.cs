using System;

namespace MapMaker.Data
{
    /// <summary>The colours that can be laid over a wall, floor, ceiling, door or thing. A colour only tints the picture that is there.</summary>
    public static class Paints
    {
        public static readonly (string Id, string Name, byte R, byte G, byte B)[] All =
        {
            ("white", "White", 255, 255, 255), ("cream", "Cream", 240, 225, 190), ("grey", "Grey", 150, 150, 150), ("black", "Black", 55, 55, 55),
            ("red", "Red", 190, 60, 55), ("orange", "Orange", 220, 130, 55), ("yellow", "Yellow", 225, 195, 80), ("green", "Green", 95, 145, 90),
            ("teal", "Teal", 70, 140, 145), ("blue", "Blue", 75, 110, 175), ("purple", "Purple", 125, 90, 160), ("pink", "Pink", 215, 140, 160),
            ("brown", "Brown", 130, 90, 60), ("beige", "Beige", 200, 175, 140)
        };

        /// <summary>For drawings: a colour with another one over it.</summary>
        public static int Over(int rgb, string id)
        {
            if (id == null) return rgb;
            var (_, _, r, g, b) = Array.Find(All, c => c.Id == id);
            return (rgb >> 16 & 255) * r / 255 << 16 | (rgb >> 8 & 255) * g / 255 << 8 | (rgb & 255) * b / 255;
        }

        /// <summary>Null when it isn't one of them.</summary>
        public static string Clean(string id) => Array.Exists(All, c => c.Id == id) ? id : null;
    }
}
