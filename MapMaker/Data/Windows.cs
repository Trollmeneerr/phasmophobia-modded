using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>How big a window is in a wall, with its frame, and how high its underside is above the floor.</summary>
    public readonly record struct WindowSize(float Width, float Height, float Sill)
    {
        // The frame covers the edge of the hole.
        private const float Edge = 0.01f;
        public float From => Sill + Edge;
        public float To => Sill + Height - Edge;
        public float Hole => Width - 2f * Edge;
    }

    /// <summary>What the mod makes itself around or in front of a window: a frame for bare glass, and bars. In metres, for the usual size.</summary>
    /// <param name="Border">How wide the frame is; 0: it has its own.</param>
    /// <param name="Upright">The middle of each bar from the middle of the window, and how wide it is.</param>
    /// <param name="Level">The same from the underside of what the game has.</param>
    public sealed record WindowBars(float Border, float Depth, bool Iron, (float at, float wide)[] Upright, (float at, float wide)[] Level);

    /// <summary>
    /// A window of the game. The four of Willow are in Test_Level and work: rain, knocking, fingerprints. Every other one is only
    /// what is seen, hung over one of those four; "Asset" is where that comes from.
    /// </summary>
    /// <param name="Under">Willow's: from its zero point down to the underside of the frame.</param>
    public sealed record WindowData(string Id, string Name, string Group, WindowSize Size, string Path = "", float Under = 0f, bool BackToFront = false)
    {
        public Asset Asset { get; init; }
        /// <summary>Null: nothing is added to it.</summary>
        public WindowBars Bars { get; init; }
        /// <summary>Hardly any light comes through.</summary>
        public bool Dark { get; init; }
        /// <summary>The hole follows its frame, which is a circle.</summary>
        public bool Round { get; init; }
        /// <summary>For the player: what it is and how big.</summary>
        public string Label { get; } = $"{Name}, {Size.Width:0.0} x {Size.Height:0.0} m";
        public float Width => Size.Width;
        public float Height => Size.Height;
        public float Sill => Size.Sill;
        public float From => Size.From;
        public float To => Size.To;
        public float Hole => Size.Hole;
    }

    /// <summary>All windows, from windows.tsv. How the list is made: Tools/catalog/windows.py</summary>
    public static class Windows
    {
        private const string Rooms = "Willow Structure_DONT_TOUCH_PLS/ROOM_";
        /// <summary>How much smaller and bigger than in the game, and how low and high in the wall.</summary>
        public const float Least = 0.6f, Most = 1.5f, Lowest = 0.2f, Highest = Layout.Height - 0.08f;

        /// <summary>Those that work, in Test_Level.</summary>
        public static readonly WindowData[] Working =
        {
            new("small", "Small", "Houses", new(0.74f, 0.978f, 1.37f), Rooms + "BathroomFancy_STRUCTURE/Window Small WIL", 0.489f),
            new("medium", "Medium", "Houses", new(1.268f, 1.347f, 1f), Rooms + "LivingRoomRework_STRUCTURE/Window Medium WIL", 0.547f),
            new("large", "Large", "Houses", new(2.146f, 1.359f, 1f), Rooms + "KitchenRework_STRUCTURE/Window Large WIL", 0.729f),
            new("wide", "Extra large", "Houses", new(2.772f, 1.859f, 0.5f), Rooms + "CouplesBedroom_STRUCTURE/Window XL WIL", 1.167f, true)
        };

        public static readonly WindowData[] All = Load();
        /// <summary>What comes from other maps.</summary>
        public static readonly Asset[] Assets = All.Where(w => w.Asset != null).Select(w => w.Asset).ToArray();
        public static readonly string[] Groups = All.Select(w => w.Group).Distinct().ToArray();
        private static readonly Dictionary<string, WindowData> ById = All.ToDictionary(w => w.Id);

        /// <returns>The medium one when there is no such window.</returns>
        public static WindowData Get(string id) => Find(id) ?? Working[1];
        /// <returns>Null when there is no such window.</returns>
        public static WindowData Find(string id) => id != null && ById.TryGetValue(id, out WindowData found) ? found : null;

        /// <summary>
        /// Whether a part that its own map keeps hidden has to be seen here. Only Grafton's: its walls are one big model, and the loose
        /// windows it was made of are switched off. In every other window hidden parts stay hidden, above all the ghost's fingerprint,
        /// which the game itself switches on when it is evidence.
        /// </summary>
        public static bool SwitchesOn(string pack, string part) => pack == "Grafton_Farmhouse" && !part.Contains(Print) && !part.Contains("LOD1");
        /// <summary>What a print is called in all windows of the game.</summary>
        public const string Print = "Fingerprint";

        public static WindowSize SizeOf(WallPart part)
        {
            WindowSize usual = Usual(part);
            return new WindowSize(part.Width > 0f ? part.Width : usual.Width, part.Height > 0f ? part.Height : usual.Height, part.Sill > 0f ? part.Sill : usual.Sill);
        }

        /// <summary>How big it is without a size of its own. On its side a wide one can be too tall for the wall; then all of it is smaller.</summary>
        public static WindowSize Usual(WallPart part)
        {
            WindowSize own = Get(part.Style).Size;
            if (part.Roll % 2 == 0) return own;
            float times = MathF.Min(1f, (Highest - Lowest) / own.Width), height = own.Width * times;
            return new WindowSize(own.Height * times, height, Math.Clamp(own.Sill + (own.Height - height) / 2f, Lowest, Highest - height));
        }

        /// <summary>A quarter turn in its wall; its middle stays as high as it can.</summary>
        public static void Rotate(WallPart part)
        {
            WindowSize was = SizeOf(part), usual = Usual(part);
            bool own = part.Width + part.Height + part.Sill > 0f;
            part.Roll = (part.Roll + 1) % 4;
            if (!own) return;
            WindowSize now = Usual(part);
            float height = now.Height * was.Width / usual.Width;
            Resize(part, new WindowSize(now.Width * was.Height / usual.Height, height, was.Sill + (was.Height - height) / 2f));
        }

        /// <summary>Left and right change places, as they are seen: on its side that is what was above and below.</summary>
        public static void Mirror(WallPart part)
        {
            part.Mirror = !part.Mirror;
            if (part.Roll % 2 == 1) part.Roll = (part.Roll + 2) % 4;
        }

        /// <summary>Its inside looks outside, as if somebody took it out and turned around with it: what is above stays above.</summary>
        public static void TurnAround(WallPart part)
        {
            part.Back = !part.Back;
            if (part.Roll % 2 == 1) part.Roll = (part.Roll + 2) % 4;
        }

        /// <summary>Gives a window another size and height, as far as it can be; what is as usual isn't written down.</summary>
        public static void Resize(WallPart part, WindowSize size)
        {
            WindowSize usual = Usual(part);
            float Within(float value, float own) => float.IsFinite(value) ? Math.Clamp(value, own * Least, own * Most) : own;
            float width = Within(size.Width, usual.Width), height = MathF.Min(Within(size.Height, usual.Height), Highest - Lowest);
            float sill = Math.Clamp(float.IsFinite(size.Sill) ? size.Sill : usual.Sill, Lowest, Highest - height);
            float Unless(float value, float own) => MathF.Abs(value - own) < 0.001f ? 0f : value;
            (part.Width, part.Height, part.Sill) = (Unless(width, usual.Width), Unless(height, usual.Height), Unless(sill, usual.Sill));
        }

        /// <summary>The working window that has to be stretched least to be this big.</summary>
        public static WindowData Under(WindowSize size) => Working.OrderBy(w => MathF.Abs(MathF.Log(size.Width / w.Width)) + MathF.Abs(MathF.Log(size.Height / w.Height))).First();

        // Half of the hole of a round window with a radius of 1: up to where, and how high. The corners stay behind the frame, which starts at 0.81.
        private static readonly (float to, float high)[] Steps = { (0.549f, 0.835f), (0.801f, 0.599f), (1f, 0.135f) };

        /// <summary>The hole of a window as pieces side by side, from the middle of the window: from and to along the wall, and its bottom and top.</summary>
        public static IEnumerable<(float a, float b, float from, float to)> Holes(WallPart part)
        {
            WindowSize size = SizeOf(part);
            if (!Get(part.Style).Round) { yield return (-size.Hole / 2f, size.Hole / 2f, size.From, size.To); yield break; }
            float middle = size.Sill + size.Height / 2f, wide = size.Width / 2f, high = size.Height / 2f;
            float To(int n) => MathF.Min(Steps[n].to * wide, size.Hole / 2f);
            for (int n = Steps.Length - 1; n > 0; n--) yield return (-To(n), -To(n - 1), middle - Steps[n].high * high, middle + Steps[n].high * high);
            yield return (-To(0), To(0), middle - Steps[0].high * high, middle + Steps[0].high * high);
            for (int n = 1; n < Steps.Length; n++) yield return (To(n - 1), To(n), middle - Steps[n].high * high, middle + Steps[n].high * high);
        }

        private static string Read(string name)
        {
            using Stream stream = typeof(Windows).Assembly.GetManifestResourceStream("MapMaker." + name) ?? throw new InvalidOperationException(name + " isn't in the mod");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        /// <summary>Those that work, those of other maps, and those that the mod makes of a working one with bars.</summary>
        private static WindowData[] Load()
        {
            var all = Working.ToList();
            foreach (var (asset, flags) in Catalog.Parse(Read("windows.tsv"), out string[] flagsOf).Zip(flagsOf))
                if (asset.Pack != "") all.Add(new WindowData(asset.Id, asset.Name, asset.Group, new WindowSize(asset.Width, asset.Height, asset.Hangs)) { Asset = asset, Dark = flags.Contains('d'), Round = flags.Contains('r') });
            foreach (string line in Read("window-bars.tsv").Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1))
            {
                string[] cell = line.TrimEnd('\r').Split('\t');
                float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);
                (float, float)[] Rows(string text) => text.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(r => r.Split(':')).Select(r => (Number(r[0]), Number(r[1]))).ToArray();
                var bars = new WindowBars(Number(cell[4]), Number(cell[5]), cell[6] != "", Rows(cell[7]), Rows(cell[8]));
                if (cell[1] == "")
                {
                    int at = all.FindIndex(w => w.Id == cell[0]);
                    WindowData bare = all[at];
                    all[at] = new WindowData(bare.Id, bare.Name, bare.Group, bare.Size with { Width = bare.Width + 2f * bars.Border, Height = bare.Height + 2f * bars.Border }) { Asset = bare.Asset, Dark = bare.Dark, Bars = bars };
                    continue;
                }
                WindowData of = Array.Find(Working, w => w.Id == cell[1]);
                all.Add(new WindowData(cell[0], cell[2], cell[3], of.Size, of.Path, of.Under, of.BackToFront) { Bars = bars });
            }
            return all.ToArray();
        }
    }
}
