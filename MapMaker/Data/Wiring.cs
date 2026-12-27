using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// Which switch turns on which lamps. Lamps that share a switch are one circuit, for in the game all switches of a
    /// pair have one state and the same list of lamps: each of them turns everything on or off.
    /// </summary>
    public sealed class Circuit
    {
        /// <summary>The room whose own switch and ceiling lamps are in it, or null.</summary>
        public RoomData Room;
        public readonly List<WallPart> Switches = new();
        /// <summary>The lamps among the furniture.</summary>
        public readonly List<ItemData> Lamps = new();
        /// <summary>One lamp that is clicked itself.</summary>
        public bool Own;

        /// <summary>The switch the room gets by itself. When the player hung others for its lamps, it can be gone.</summary>
        public bool RoomSwitch => Room != null && !(Room.NoSwitch && Switches.Count > 0);
        /// <summary>All of them; with two or more each one turns the lamps over, whatever the others say.</summary>
        public int SwitchCount => Switches.Count + (RoomSwitch ? 1 : 0);
        public bool HasLamps => Room != null || Lamps.Count > 0;
        public bool HasSwitch => Room != null || Switches.Count > 0 || Own;
    }

    public static class Wiring
    {
        /// <summary>Lamps with a light in them, read from the game's files. In their own map these are clicked themselves.</summary>
        private static readonly HashSet<string> Clicked = new(StringComparer.Ordinal)
        {
            Always, "bankers-lamp", "bankers-lamp-dirty", "camping-lamp", "camping-lamp-2", "desk-lamp", "desk-lamp-2", "desk-lamp-3", "desk-lamp-4", "fairy-lights-4", "fairy-lights-5",
            "fairy-lights-6", "floor-lamp", "floor-lamp-2", "floor-lamp-3", "floor-lamp-4", "floor-lamp-5", "floor-lamp-6", "floor-lamp-7", "floor-lamp-8", "floor-lamp-9", "kids-table-lamp", "lamp-2",
            "lamp-desk", "lamp-desk-2", "lamp-desk-3", "lamp-desk-4", "lamp-table", "mirror-light", "moon-lamp", "moon-lamp-2", "night-light", "nursery-lamp", "outdoor-light", "salt-lamp", "table-lamp",
            "table-lamp-2", "table-lamp-3", "table-lamp-4", "table-lamp-5", "table-lamp-6", "table-lamp-style", "table-lamp-style-2", "table-lamp-style-3"
        };
        /// <summary>And these hang on the switch of the room.</summary>
        private static readonly HashSet<string> Switched = new(StringComparer.Ordinal)
        {
            "bathroom-light", "bulb", "ceiling-bulb", "ceiling-fan", "ceiling-fan-2", "ceiling-light", "ceiling-light-2", "ceiling-light-kitchen", "ceiling-lights", "ceiling-lights-2", "ceiling-lights-3",
            "chandelier", "fluorescent-light", "hallway-light", "hanging-bulb", "hanging-bulb-0-2", "lamp", "lamp-1-b-point", "lamp-1-spot", "lamp-3", "lamp-4", "lamp-f-on", "lamp-fluorescent",
            "lamp-fluorescent-builtin-a-on-poin", "lamp-fluorescent-hanging-2", "lamp-fluorescent-hanging-a-on", "lamp-gym-on", "lamp-wall", "operating-lamp", "under-light", "wall-light", "woodwind-tree-lights"
        };
        /// <summary>Test_Level's floor lamp keeps all its scripts, so it can always be clicked, also when it has switches.</summary>
        public const string Always = "floorlamp";

        private static HashSet<string> _ceiling;
        /// <summary>Hangs on the ceiling and gives light by a switch: it can take the place of the lamps a room gets by itself.</summary>
        public static bool IsCeilingLamp(string asset) => asset != null && (_ceiling ??= CeilingLamps.Select(a => a.Id).ToHashSet(StringComparer.Ordinal)).Contains(asset);
        public static IEnumerable<Asset> CeilingLamps => Catalog.All.Where(a => a.Stands == Stands.Ceiling && Switched.Contains(a.Id));

        public static bool IsLamp(string asset) => asset != null && (Clicked.Contains(asset) || Switched.Contains(asset));

        /// <summary>How a new lamp is switched: as in the map it comes from.</summary>
        public static LampControl Usual(string asset) => asset != null && Clicked.Contains(asset) ? LampControl.Own : LampControl.Room;

        /// <summary>How a lamp is really switched. One whose switches are all gone goes with its room.</summary>
        public static LampControl ControlOf(MapData map, ItemData lamp)
        {
            if (lamp.Control == LampControl.Switches && SwitchesOf(map, lamp).Any()) return LampControl.Switches;
            return lamp.Control == LampControl.Own || lamp.Asset == Always ? LampControl.Own : LampControl.Room;
        }

        /// <summary>The switches a lamp names that are there and hang in a room.</summary>
        public static IEnumerable<WallPart> SwitchesOf(MapData map, ItemData lamp) =>
            lamp.Switches == null ? Enumerable.Empty<WallPart>() : map.WallParts.Where(p => p.Kind == WallKind.Switch && lamp.Switches.Contains(p.Id) && Layout.RoomOf(map, p) != null);

        /// <summary>
        /// All circuits of a map, also switches without lamps and lamps without a switch. A placed switch that no lamp
        /// names is one more for the room it hangs in.
        /// </summary>
        public static List<Circuit> Of(MapData map)
        {
            var circuits = new List<Circuit>();
            var ofRoom = new Dictionary<RoomData, Circuit>();
            Circuit For(RoomData room)
            {
                room = Shape.Main(map, room);
                if (!ofRoom.TryGetValue(room, out Circuit c)) { ofRoom[room] = c = new Circuit { Room = room.OwnLight ? null : room }; circuits.Add(c); }
                return c;
            }
            foreach (RoomData room in Shape.Mains(map)) if (!room.OwnLight) For(room);

            var named = new Dictionary<WallPart, Circuit>();
            foreach (ItemData lamp in map.Items)
            {
                if (!IsLamp(lamp.Asset)) continue;
                switch (ControlOf(map, lamp))
                {
                    case LampControl.Own: circuits.Add(new Circuit { Own = true, Lamps = { lamp } }); break;
                    case LampControl.Room: if (Layout.RoomAt(map, lamp) is { } room) For(room).Lamps.Add(lamp); break;
                    default:
                        var all = SwitchesOf(map, lamp).ToList();
                        var joined = all.Where(named.ContainsKey).Select(s => named[s]).Distinct().ToList();
                        Circuit c = joined.FirstOrDefault();
                        if (c == null) circuits.Add(c = new Circuit());
                        // This lamp ties circuits together that were apart until now.
                        foreach (Circuit other in joined.Skip(1))
                        {
                            c.Lamps.AddRange(other.Lamps);
                            c.Switches.AddRange(other.Switches);
                            circuits.Remove(other);
                        }
                        c.Lamps.Add(lamp);
                        c.Switches.AddRange(all.Except(c.Switches));
                        foreach (WallPart s in c.Switches) named[s] = c;
                        break;
                }
            }
            foreach (WallPart part in map.WallParts)
                if (part.Kind == WallKind.Switch && !named.ContainsKey(part) && Layout.RoomOf(map, part) is { } room) For(room).Switches.Add(part);
            return circuits;
        }

        /// <summary>The rooms that a circuit gives light.</summary>
        public static List<RoomData> RoomsOf(MapData map, Circuit circuit) =>
            circuit.Lamps.Select(l => Shape.Main(map, Layout.RoomAt(map, l))).Append(circuit.Room).Where(r => r != null).Distinct().ToList();

        /// <summary>Adds a switch to a lamp, or takes it away.</summary>
        public static void Toggle(ItemData lamp, int part)
        {
            int[] now = lamp.Switches ?? Array.Empty<int>();
            now = now.Contains(part) ? now.Where(s => s != part).ToArray() : now.Length < MapFile.MaxSwitches ? now.Append(part).ToArray() : now;
            lamp.Switches = now.Length == 0 ? null : now;
        }

        /// <summary>After parts of the map were removed: lamps forget the switches that are gone.</summary>
        public static void Clean(MapData map)
        {
            // The room's own switch is back when no other one is left for its lamps.
            if (map.Rooms.Any(r => r.NoSwitch)) foreach (Circuit c in Of(map)) if (c.Room is { NoSwitch: true } room && c.Switches.Count == 0) foreach (RoomData tile in Shape.Tiles(map, room)) tile.NoSwitch = false;
            foreach (ItemData lamp in map.Items)
                if (lamp.Switches != null && lamp.Switches.Where(s => map.WallParts.Any(p => p.Id == s && p.Kind == WallKind.Switch)).ToArray() is var left && left.Length < lamp.Switches.Length)
                    lamp.Switches = left.Length == 0 ? null : left;
        }
    }
}
