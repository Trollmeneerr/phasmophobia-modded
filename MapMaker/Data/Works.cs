using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>What a piece of another map still does in a match.</summary>
    public sealed record Work(string Id, string Does, int Views);

    /// <summary>
    /// The things that can be used in the game: taps, toilets, pianos, televisions, toys and so on. Nearly all of them need
    /// nothing outside themselves, so they keep their own scripts. Which ones, and how many network IDs they take, was read
    /// from the game's files by Tools/catalog/works.py.
    /// </summary>
    public static class Works
    {
        /// <summary>The scripts of the game that may stay on a piece. Others belong to the map it came from. works.py reads this list too.</summary>
        public static readonly HashSet<string> Scripts = new(StringComparer.Ordinal)
        {
            "PhotonView", "PhotonTransformView", "Prop", "VRGrabbable", "PhotonObjectInteract", "ChildPhotonInteract", "DisallowSmallMeshCulling",
            "InteractEffects", "InteractEffects2", "AutoInteractEffects2", "InteractEffectsAudioController", "Noise", "NoiseTrigger", "RandomAudioClip", "SoundRecorderRecordable", "SetSoundMixerOutput",
            "PlayOnEnableOnDisable", "RandomSoundStart", "AudioEffects", "CollisionNoiseOverride", "Painting", "Evidence", "Fingerprint", "LOSTargets", "UVCharge", "HingeDoor", "SlideDoor", "ClothDoor",
            "LookAtTarget", "Drawer", "Toilet", "Sink", "DOTweenAnimation", "DOTweenRotate", "AnalogueClock", "AnalogClockScript", "PoseManager", "Mannequin", "ExcludeFromPose", "LaserPen", "Locomotive",
            "RootMotionController", "RaySensor", "ProjectorToyController", "ProjectorToyGun", "ProjectorToyUI", "TextMeshPro", "CassettePlayer", "TierSocket", "VRSocket", "ChangeParent", "Equipment", "PropHelmet",
            "WashingMachine", "VendingMachine", "ReactToFuseboxState", "Car", "KinematicToPhysics", "Window", "LightSwitch", "LightSource", "AutoLightSource", "UniversalAdditionalLightData", "Candle",
            "FaceCamera", "FireSource", "FogPointLight", "IgnitionSignalProcessor", "RangeSensor", "LightPulse", "HeatSpot"
        };

        /// <summary>Things with a screen that a remote, a keyboard or a mouse turns on. Without one of those near, they are clicked themselves.</summary>
        public static readonly HashSet<string> Screens = new(StringComparer.Ordinal)
        {
            "tv", "tv-2", "tv-3", "tv-4", "tv-5", "tv-6", "tv-dirty", "tv-hanging", "monitor", "old-pc", "pc"
        };
        private static readonly HashSet<string> Computers = new(StringComparer.Ordinal) { "monitor", "old-pc", "pc" };
        private static readonly HashSet<string> Remotes = new(StringComparer.Ordinal) { "remote", "remote-2", "remote-3", "tv-remote", "remote-dirty" };
        private static readonly HashSet<string> Keys = new(StringComparer.Ordinal) { "pc-keyboard", "keyboard-2", "keyboard-3", "mouse" };

        /// <summary>A remote or keyboard, which turns on something else.</summary>
        public static bool IsControl(string asset) => asset != null && (Remotes.Contains(asset) || Keys.Contains(asset));
        public static bool IsScreen(string asset) => asset != null && Screens.Contains(asset);

        private static readonly Dictionary<string, Work> ById = Load();
        public static IEnumerable<Work> All => ById.Values;
        public static Work Get(string asset) => asset != null && ById.TryGetValue(asset, out Work work) ? work : null;

        /// <summary>One line for the player, or nothing.</summary>
        public static string Text(string asset) => asset == null ? null : IsGuitar(asset) ? "Plays. Louder through an amplifier in its room." : IsAmp(asset) ? "Plays the nearest electric guitar in its room." : IsPedal(asset) ? "Effects for the nearest electric guitar with an amplifier."
            : IsTape(asset) ? "Goes in the cassette player." : asset == CassettePlayer ? "Plays cassette tapes." : IsControl(asset) ? "Switches the nearest screen in its room." : IsScreen(asset) ? "Goes on with a remote or keys; without, click it."
            : (Lent.TryGetValue(asset, out Lender by) ? by.Does : Get(asset)?.Does) switch
            {
                "sink" => "The tap works.", "flush" => "It can be flushed.", "switch" => "It can be switched on.", "use" => "It can be used, and makes a sound.", "open" => "It opens.",
                "fall" => "The ghost can make it fall.", "take" => "It can be taken, or things of it.", "candle" => "It can be lit.", "doll" => "It moves when nobody looks.", "robot" => "It drives around.",
                "clock" => "It runs.", "print" => "The ghost can leave fingerprints.", "hum" => "It hums while there is power.", _ => Leaves.Of(asset).Length > 0 ? "It opens." : null
            };

        // ── Things the game never made work ─────────────────────────────────────

        /// <summary>
        /// A working thing that is put, unseen, in the place of one that has no scripts anywhere in the game: its click, its sound
        /// and what the ghost does with it. Water stays visible. "Fit": made as big as the thing, so that the water is in its basin.
        /// "Top" is the height of the basin's edge, when that isn't the top of the whole thing, and "Wide" and "Deep" its own size.
        /// </summary>
        public sealed record Lender(string Asset, string Does, bool Fit = false, float Top = 0f, float Wide = 0f, float Deep = 0f);

        private static readonly Dictionary<string, Lender> Lent = Lending();
        public static Lender LenderOf(string asset) => asset != null && Lent.TryGetValue(asset, out Lender by) ? by : null;
        public static IEnumerable<KeyValuePair<string, Lender>> AllLent => Lent;

        private static Dictionary<string, Lender> Lending()
        {
            var all = new Dictionary<string, Lender>(StringComparer.Ordinal);
            void Add(string by, string does, params string[] things) { foreach (string one in things) all[one] = new Lender(by, does); }
            Add("toilet-3", "flush", "toilet-4", "toilet-5", "toilet-6", "toilet-7", "toilet-8", "toilet-9", "toilet-10", "toilet-11");
            Add("urinal", "flush", "toilet-urinal");
            Add("oven", "use", "kitchen-oven", "cooker-stove");
            Add("toaster-2", "use", "toaster-3");
            Add("washing-machine-3", "use", "washing-machine", "top-loading-machine", "washer-machine", "dryer-machine");
            Add("dryer-2", "use", "dryer-3");
            Add("coffee-machine-2", "use", "coffee-machine");
            Add("house-phone", "use", "smartphone");
            Add("alarm-clock-2", "use", "fire-alarm", "fire-bell");
            Add("radio", "use", "speaker-2", "speaker-3");
            Add("guitar-acoustic", "use", "acoustic-guitar");
            foreach (string bath in new[] { "bath", "bath-3", "bath-4", "bath-5" }) all[bath] = new Lender("bath-2", "sink", true);
            all["bathroom-sink-3"] = new Lender("sink-2", "sink", true, 0.85f, 0.8f, 0.5f);
            all["metal-table-2"] = new Lender("sink-2", "sink", true, 0.82f, 0.5f, 0.41f);
            return all;
        }

        // ── Remotes and screens ─────────────────────────────────────────────────

        /// <summary>Every remote and every keyboard or mouse goes with the nearest television or computer in its room, as in the game's houses. Several can go with the same one.</summary>
        public static List<(ItemData screen, List<ItemData> controls)> Pairs(MapData map)
        {
            var screens = map.Items.Where(i => Screens.Contains(i.Asset) && i.Only == HideState.Always).Select(i => (screen: i, controls: new List<ItemData>())).ToList();
            foreach (ItemData one in map.Items)
            {
                if (!IsControl(one.Asset) || one.Only != HideState.Always) continue;
                bool keys = Keys.Contains(one.Asset);
                RoomData room = Layout.RoomAt(map, one);
                float Away(ItemData s) => MathF.Abs(s.X - one.X) + MathF.Abs(s.Z - one.Z);
                var near = screens.Where(s => Computers.Contains(s.screen.Asset) == keys && Shape.Together(Layout.RoomAt(map, s.screen), room)).OrderBy(s => Away(s.screen)).FirstOrDefault();
                near.controls?.Add(one);
            }
            return screens;
        }

        // ── Guitars, amplifiers and pedals ──────────────────────────────────────

        /// <summary>A guitar with the amplifier and the pedal board it sounds through; null when it has none.</summary>
        public sealed record Band(ItemData Guitar, ItemData Amp, ItemData Pedal);

        private static readonly HashSet<string> Guitars = new(StringComparer.Ordinal) { "electric-guitar", "electric-guitar-2", "guitar" };
        private static readonly HashSet<string> Amps = new(StringComparer.Ordinal) { "guitar-amp", "guitar-amp-3" };
        private static readonly HashSet<string> Pedals = new(StringComparer.Ordinal) { "pedal-board", "pedal-board-2" };
        /// <summary>The game has only one sound with effects for this one, and no pedal in Edgefield.</summary>
        public const string NoPedalGuitar = "guitar";

        public static bool IsGuitar(string asset) => asset != null && Guitars.Contains(asset);
        public static bool IsAmp(string asset) => asset != null && Amps.Contains(asset);
        public static bool IsPedal(string asset) => asset != null && Pedals.Contains(asset);
        public static bool IsBand(string asset) => IsGuitar(asset) || IsAmp(asset) || IsPedal(asset);

        /// <summary>
        /// Every electric guitar with at most one amplifier and one pedal of its room, the nearest first: two amplifiers would
        /// switch each other off. A pedal rather goes with a guitar that has an amplifier, as it does nothing without one.
        /// The order of the things in the map doesn't matter, so that every player gets the same.
        /// </summary>
        /// <param name="works">What still works in a match; null: all of it.</param>
        public static List<Band> Bands(MapData map, HashSet<ItemData> works = null)
        {
            var all = map.Items.Where(i => IsBand(i.Asset) && (works == null || works.Contains(i))).Select(i => (item: i, room: Layout.RoomAt(map, i))).ToList();
            var guitars = all.Where(a => IsGuitar(a.item.Asset)).ToList();
            if (guitars.Count == 0) return new List<Band>();

            Dictionary<ItemData, ItemData> Join(Func<string, bool> kind, Func<ItemData, bool> may, Func<ItemData, int> rank)
            {
                var found = new Dictionary<ItemData, ItemData>();
                var taken = new HashSet<ItemData>();
                var ways = from g in guitars where may(g.item)
                           from o in all where kind(o.item.Asset) && o.item.Floor == g.item.Floor && Shape.Together(o.room, g.room)
                           orderby rank(g.item), MathF.Abs(o.item.X - g.item.X) + MathF.Abs(o.item.Z - g.item.Z), g.item.Id, o.item.Id
                           select (guitar: g.item, other: o.item);
                foreach (var (guitar, other) in ways)
                    if (!found.ContainsKey(guitar) && taken.Add(other)) found[guitar] = other;
                return found;
            }
            var amps = Join(IsAmp, _ => true, _ => 0);
            var pedals = Join(IsPedal, g => g.Asset != NoPedalGuitar, g => amps.ContainsKey(g) ? 0 : 1);
            return guitars.Select(g => g.item).OrderBy(g => g.Id).Select(g => new Band(g, amps.GetValueOrDefault(g), pedals.GetValueOrDefault(g))).ToList();
        }

        /// <summary>One line for the player about what is chosen: what it is joined with, or what it still needs.</summary>
        public static string BandText(IReadOnlyList<Band> bands, ItemData item, out bool joined)
        {
            Band band = bands.FirstOrDefault(b => b.Guitar == item || b.Amp == item || b.Pedal == item);
            joined = band != null && (band.Amp != null || band.Pedal != null);
            if (IsGuitar(item.Asset))
                return band?.Amp == null ? "Put an amplifier in this room to play it louder." : band.Pedal != null ? "Plays through its amplifier and pedal board."
                    : item.Asset == NoPedalGuitar ? "Plays through its amplifier. This guitar has no pedal sounds." : "Plays through its amplifier. A pedal board adds effects.";
            if (IsAmp(item.Asset)) return joined ? "Makes its guitar loud when it is on." : "Only hums: no electric guitar in this room is free.";
            return !joined ? "Only clicks: no electric guitar in this room is free." : band.Amp == null ? "Its guitar needs an amplifier too." : "Gives its guitar effects while the amplifier is on.";
        }

        // ── The cassette player ─────────────────────────────────────────────────

        public const string CassettePlayer = "4-track", Tape = "cassette-tape";
        public static bool IsTape(string asset) => asset != null && asset.StartsWith(Tape, StringComparison.Ordinal);

        /// <summary>
        /// A map with a cassette player always has one tape at hand, unseen, also when none was put down: the mod Custom
        /// Cassettes copies it for the player's own songs.
        /// </summary>
        public static string TapeFor(string asset) => asset == CassettePlayer ? Tape : null;

        // ── How many ────────────────────────────────────────────────────────────

        private const int ClickSpot = 2;
        /// <summary>What is only sometimes there in a hiding place is always decoration.</summary>
        private static bool Can(ItemData item) => item.Only == HideState.Always && (Get(item.Asset) != null || Lent.ContainsKey(item.Asset) || Leaves.Of(item.Asset).Length > 0 || Handling.IsMadeLoose(item));
        private static int ViewsOf(ItemData item, HashSet<ItemData> alone) =>
            (Get(item.Asset)?.Views ?? 0) + (Lent.TryGetValue(item.Asset, out Lender by) ? Get(by.Asset)?.Views ?? 0 : 0) + Leaves.Views(item.Asset) + (Handling.IsMadeLoose(item) ? 1 : 0) + (alone.Contains(item) ? ClickSpot : 0);
        // What is missed least comes last: things that only fall, and prints on glass.
        private static int Order(ItemData item) => Handling.IsMadeLoose(item) ? 2 : Get(item.Asset)?.Does switch { "fall" => 3, "print" => 2, "open" => 1, null when !Lent.ContainsKey(item.Asset) => 1, _ => 0 };

        private static (HashSet<ItemData> works, HashSet<ItemData> still, int views) Choose(MapData map)
        {
            var (works, still, views) = (new HashSet<ItemData>(), new HashSet<ItemData>(), MapCheck.FixedViews(map));
            HashSet<ItemData> alone = Pairs(map).Where(p => p.controls.Count == 0).Select(p => p.screen).ToHashSet();
            // Of the rest the cheap ones first, so that a few chess boards don't take the place of the kitchen.
            foreach (ItemData item in map.Items.Where(Can).OrderBy(Order).ThenBy(i => ViewsOf(i, alone)))
            {
                int more = ViewsOf(item, alone);
                if (views + more > MapCheck.MaxViews) { still.Add(item); continue; }
                views += more;
                works.Add(item);
            }
            return (works, still, views);
        }

        /// <summary>The game can only keep track of so many things. These work; the rest only looks real.</summary>
        public static HashSet<ItemData> Chosen(MapData map) => Choose(map).works;
        public static HashSet<ItemData> Still(MapData map) => Choose(map).still;
        public static int Cost(MapData map) => Choose(map).views;

        private static Dictionary<string, Work> Load()
        {
            using Stream stream = typeof(Works).Assembly.GetManifestResourceStream("MapMaker.works.tsv");
            if (stream == null) return new Dictionary<string, Work>(); // the check program for rooms goes without
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(line => line.TrimEnd('\r').Split('\t'))
                .ToDictionary(c => c[0], c => new Work(c[0], c[1], int.Parse(c[2], CultureInfo.InvariantCulture)), StringComparer.Ordinal);
        }
    }
}
