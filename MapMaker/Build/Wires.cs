using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using MapMaker.Data;
using MapMaker.Editor;
using MapMaker.Game;
using UnityEngine;

namespace MapMaker.Build
{
    /// <summary>
    /// Makes the light switches and lamps of a match and ties them together as <see cref="Wiring"/> says, the way real
    /// houses are: all switches of a circuit have the same lamps, one of them is the main one and the others are linked to it.
    /// </summary>
    internal sealed class Wires
    {
        private const float Around = 0.02f; // a click must hit this before the lamp itself

        private sealed class InRoom { public readonly List<LightSwitch> Switches = new(); public readonly List<LightSource> Lamps = new(); public LightSwitch Hangs; }

        private readonly HouseParts _parts;
        private readonly MapData _map;
        private readonly Dictionary<ItemData, GameObject> _lamps = new();
        private readonly Dictionary<ItemData, LightSwitch> _clicked = new();
        private readonly Dictionary<int, InRoom> _rooms;
        private readonly List<(LightSwitch one, RoomData room, int of)> _homes = new();
        private readonly List<Collider> _spots = new();
        private readonly Dictionary<ItemData, LightSource> _screens = new();
        private readonly Dictionary<ItemData, LightSwitch> _controls = new();
        private readonly Dictionary<ItemData, GameObject> _shown = new();
        private int _pairs, _own, _failed, _things, _remotes;

        /// <summary>For the breaker: every switch of the house.</summary>
        public List<LightSwitch> All { get; } = new();
        /// <summary>Lamps of other maps that give light.</summary>
        public int Extra { get; private set; }
        /// <summary>Ceiling lamps of rooms that look as chosen, and that don't.</summary>
        public int Styled { get; private set; }
        public int Bare { get; private set; }

        public Wires(HouseParts parts, MapData map)
        {
            (_parts, _map) = (parts, map);
            StuckLamps.Forget();
            _rooms = Shape.Mains(map).ToDictionary(r => r.Id, _ => new InRoom());
        }

        /// <summary>The switches of a room for the game: of two that belong together only the main one.</summary>
        public List<LightSwitch> SwitchesOf(RoomData room) => _rooms[room.Id].Switches;
        public List<LightSource> LampsOf(RoomData room) => _rooms[room.Id].Lamps;

        /// <summary>Furniture that was put down. Things with scripts of their own may have a switch, like Test_Level's floor lamp.</summary>
        public void Furniture(RoomData room, ItemData item, GameObject copy, bool other)
        {
            if (!Wiring.IsLamp(item.Asset))
            {
                // A hob, a television and so on: the breaker switches it off, but the room's lamps have nothing to do with it.
                if (Works.IsScreen(item.Asset) && copy.GetComponentInChildren<LightSource>(true) is { } screen && screen != null) (_screens[item], _shown[item]) = (screen, copy);
                foreach (LightSwitch one in copy.GetComponentsInChildren<LightSwitch>(true))
                {
                    if (Works.IsControl(item.Asset)) (_controls[item], _shown[item]) = (one, copy); else _things++;
                    All.Add(one);
                    _homes.Add((one, room ?? Nearest(item), 1));
                }
                return;
            }
            if (other)
            {
                if (Wiring.IsLamp(item.Asset)) _lamps[item] = copy;
                if (room == null && Wiring.ControlOf(_map, item) != LampControl.Switches) foreach (Light light in copy.GetComponentsInChildren<Light>(true)) light.enabled = false;
                return;
            }
            // Test_Level's floor lamp has its own light and scripts, whichever switch it has and also outside the house.
            var itsLamps = copy.GetComponentsInChildren<LightSource>(true).ToList();
            foreach (LightSource light in itsLamps) if (light.lightSource != null) OtherLamps.Shines(light.lightSource, RoomLight.Of(_map, item.Glow));
            foreach (LightSwitch own in copy.GetComponentsInChildren<LightSwitch>(true))
            {
                if (Wiring.IsLamp(item.Asset) && Wiring.ControlOf(_map, item) == LampControl.Switches) { _clicked[item] = own; continue; }
                if (room == null) continue;
                StuckLamps.Add(itsLamps, own);
                _rooms[room.Id].Switches.Add(own);
                if (Wiring.IsLamp(item.Asset)) _rooms[room.Id].Lamps.AddRange(itsLamps);
                All.Add(own);
                _homes.Add((own, room, 1));
            }
        }

        /// <summary>For the game a room of more rectangles is its first one.</summary>
        private RoomData At(ItemData item) => Shape.Main(_map, Layout.RoomAt(_map, item));

        private RoomData Nearest(ItemData item) => Shape.Main(_map, _map.Rooms.OrderBy(r => Mathf.Abs(r.MiddleX - item.X) + Mathf.Abs(r.MiddleZ - item.Z)).First());

        /// <summary>Remotes with their television, keyboards and mice with their computer. A screen without any of those is clicked itself.</summary>
        private void Screens()
        {
            var free = new HashSet<ItemData>(_controls.Keys);
            foreach (var (item, controls) in Works.Pairs(_map))
            {
                if (!_screens.TryGetValue(item, out LightSource screen)) continue;
                try
                {
                    var switches = new List<LightSwitch>();
                    foreach (ItemData one in controls)
                    {
                        if (!_controls.TryGetValue(one, out LightSwitch control)) continue;
                        GameAccess.ShowsOn(control, _shown[one], _shown[item]);
                        switches.Add(control);
                        free.Remove(one);
                        _remotes++;
                    }
                    if (switches.Count == 0)
                    {
                        LightSwitch click = ClickSpot(item);
                        switches.Add(click);
                        All.Add(click);
                        _homes.Add((click, At(item) ?? Nearest(item), 1));
                    }
                    GameAccess.WireSwitches(switches, new List<LightSource> { screen });
                }
                catch (Exception ex) { _failed++; Core.Fail($"CHECK BAD the screen {item.Asset} isn't connected: {ex.Message}"); }
            }
            // Without a screen a remote does nothing, as the one in Test_Level. What it names is still in its own map.
            foreach (ItemData one in free) { GameAccess.ShowsOn(_controls[one], _shown[one], null); GameAccess.WireSwitches(new List<LightSwitch> { _controls[one] }, new List<LightSource>()); }
        }

        /// <summary>After all furniture, and before the rooms are made.</summary>
        public void Connect()
        {
            OtherLamps.Forget();
            Screens();
            foreach (Circuit circuit in Wiring.Of(_map))
                try { Connect(circuit); }
                catch (Exception ex)
                {
                    _failed++;
                    Core.Fail($"CHECK BAD lamps of {circuit.Room?.Name ?? circuit.Lamps.FirstOrDefault()?.Asset ?? "a switch"} aren't connected: {ex.Message}");
                }
            foreach (RoomData room in Shape.Mains(_map))
            {
                // The game expects a switch in every room. One without lamps does nothing, but it is always off.
                InRoom here = _rooms[room.Id];
                if (here.Switches.Count > 0) continue;
                try
                {
                    LightSwitch none = here.Hangs;
                    if (none == null)
                    {
                        GameObject hidden = _parts.Switch(new Vector3(room.X + Layout.Half + 0.05f, Layout.UsualSwitch + Layout.BaseOf(room.Floor), room.MiddleZ), 0f);
                        Hide(hidden);
                        foreach (Collider hard in hidden.GetComponentsInChildren<Collider>(true)) hard.enabled = false;
                        none = hidden.GetComponent<LightSwitch>();
                        _homes.Add((none, room, 1));
                    }
                    here.Switches.Add(none);
                }
                catch (Exception ex) { Core.Fail($"{room.Name} has no switch at all: {ex.Message}"); }
            }
        }

        private void Connect(Circuit circuit)
        {
            if (circuit.Own && circuit.Lamps[0].Asset == Wiring.Always) return; // it has all it needs
            var switches = new List<(LightSwitch one, RoomData room)>();
            var sources = new List<LightSource>();
            if (circuit.Room is { } own)
            {
                if (circuit.RoomSwitch) switches.Add((_parts.Switch(_map, own).GetComponent<LightSwitch>(), own));
                foreach (var (lamp, look) in Shape.Tiles(_map, own).SelectMany(t => _parts.Lamps(_map, t)))
                {
                    LightSource source = lamp.GetComponent<LightSource>();
                    sources.Add(source);
                    if (look != null) OtherLamps.Follows(source, look, RoomLight.Of(_map, own.Glow));
                    if (own.LampStyle != null) { if (look != null) Styled++; else Bare++; }
                }
                _rooms[own.Id].Lamps.InsertRange(0, sources);
            }
            LightSource ofRoom = sources.FirstOrDefault(); // none when the player wants to place all lamps
            foreach (WallPart part in circuit.Switches)
            {
                WallSpot spot = Layout.SpotOf(part);
                RoomData room = Shape.Main(_map, Layout.RoomOf(_map, part));
                LightSwitch hung = _parts.Switch(new Vector3(spot.X, Layout.HeightOfSwitch(part) + Layout.BaseOf(part.Floor), spot.Z), (spot.Facing - 1) * 90f, part.Style).GetComponent<LightSwitch>();
                switches.Add((hung, room));
                _rooms[room.Id].Hangs ??= hung;
            }
            foreach (var lamps in circuit.Lamps.GroupBy(At))
            {
                var copies = new List<(GameObject, Glow)>();
                int hang = lamps.Key == null ? 0 : lamps.Count(l => Wiring.IsCeilingLamp(l.Asset));
                foreach (ItemData lamp in lamps)
                {
                    if (_clicked.TryGetValue(lamp, out LightSwitch itself))
                    {
                        // Test_Level's floor lamp keeps its own switch: one more for the same lamps.
                        LightSource light = itself.GetComponentInChildren<LightSource>(true);
                        if (light != null) { sources.Add(light); if (lamps.Key != null) _rooms[lamps.Key.Id].Lamps.Add(light); }
                        switches.Add((itself, lamps.Key));
                    }
                    if (!_lamps.TryGetValue(lamp, out GameObject copy)) continue;
                    if (lamps.Key == null || !Wiring.IsCeilingLamp(lamp.Asset) || _rooms[lamps.Key.Id].Lamps.Count >= MapFile.MaxLamps) { copies.Add((copy, RoomLight.Of(_map, lamp.Glow))); continue; }
                    // One on the ceiling lights up its part of the room, like those a room gets by itself.
                    float side = Mathf.Clamp(Mathf.Sqrt(Shape.Tiles(_map, lamps.Key).Sum(t => t.Width * t.Depth) / hang), 2f, Layout.LampEvery);
                    LightSource real = LightAt(lamp, copy, side);
                    sources.Add(real);
                    _rooms[lamps.Key.Id].Lamps.Add(real);
                    Extra++;
                }
                if (copies.Count == 0) continue;
                // They follow a lamp that the game knows. Where there is none, one that can't be seen.
                LightSource leader = lamps.Key != null && lamps.Key == circuit.Room ? ofRoom : null;
                if (leader == null)
                {
                    ItemData first = lamps.First();
                    leader = _parts.HiddenLamp(new Vector3(first.X, first.Y + Layout.BaseOf(first.Floor) + Layout.SizeOf(first).height / 2f, first.Z)).GetComponent<LightSource>();
                    sources.Add(leader);
                    if (lamps.Key != null) _rooms[lamps.Key.Id].Lamps.Add(leader);
                }
                Extra += OtherLamps.Join(leader, copies, at => Spill.Free(_map, at.x, at.y, at.z));
            }
            if (circuit.Own && circuit.Lamps[0] is var clicked && _lamps.ContainsKey(clicked) && At(clicked) is { } around)
            {
                switches.Add((ClickSpot(clicked), around));
                _own++;
            }
            if (switches.Count == 0) return;
            if (sources.Count == 0 && circuit.Room is { } dark) // a switch that works, for a room without lamps
            {
                sources.Add(_parts.HiddenLamp(new Vector3(dark.MiddleX, Layout.Height + Layout.BaseOf(dark.Floor), dark.MiddleZ)).GetComponent<LightSource>());
                _rooms[dark.Id].Lamps.Add(sources[0]);
            }

            GameAccess.WireSwitches(switches.ConvertAll(s => s.one), sources);
            StuckLamps.Add(sources, switches[0].one);
            if (switches.Count > 1) _pairs++;
            foreach (var (one, room) in switches)
            {
                All.Add(one);
                _homes.Add((one, room ?? switches[0].room, switches.Count)); // a lamp outside belongs to where its switch hangs
            }
            foreach (RoomData room in Wiring.RoomsOf(_map, circuit))
                if (room == circuit.Room) _rooms[room.Id].Switches.Insert(0, switches[0].one); else _rooms[room.Id].Switches.Add(switches[0].one);
        }

        /// <summary>The light for a ceiling lamp that the player placed.</summary>
        private LightSource LightAt(ItemData lamp, GameObject copy, float side)
        {
            GameObject light = _parts.Lamp(new Vector3(lamp.X, Mathf.Min(Layout.Height, lamp.Y + Layout.SizeOf(lamp).height) + Layout.BaseOf(lamp.Floor), lamp.Z), side, side, RoomLight.Of(_map, lamp.Glow));
            HouseParts.OnlyLight(light, copy);
            LightSource source = light.GetComponent<LightSource>();
            OtherLamps.Follows(source, copy, RoomLight.Of(_map, lamp.Glow));
            return source;
        }

        /// <summary>A switch that can't be seen, as big as the lamp.</summary>
        private LightSwitch ClickSpot(ItemData lamp)
        {
            const int lampLayer = 25; // where the game has its own lamps
            var (w, h, d) = Layout.SizeOf(lamp);
            // Its front, with the fingerprint, looks the way the lamp does.
            GameObject spot = _parts.Switch(new Vector3(lamp.X, lamp.Y + Layout.BaseOf(lamp.Floor), lamp.Z), lamp.Angle + 90f);
            spot.name = "Click " + lamp.Asset;
            Hide(spot);
            spot.layer = lampLayer;
            BoxCollider box = spot.GetComponent<BoxCollider>();
            // Players bump into it. Of a string of lights only the post at its end, or it would close off all of it.
            float wide = w > 1.2f ? 0.5f : w;
            box.center = new Vector3((w - wide) / 2f, h / 2f, 0f);
            box.size = new Vector3(wide + 2f * Around, h + 2f * Around, d + 2f * Around);
            box.enabled = false; // until the ghost's walking area is made: that has its own boxes
            _spots.Add(box);
            Transform print = spot.transform.Find("Small Fingerprint");
            if (print != null) print.localPosition = new Vector3(0f, Mathf.Min(h / 2f, 0.1f), d / 2f);
            return spot.GetComponent<LightSwitch>();
        }

        /// <summary>The plate and lever; a fingerprint stays.</summary>
        private static void Hide(GameObject one)
        {
            foreach (string part in new[] { "", "Switch_lever" })
            {
                Transform at = part == "" ? one.transform : one.transform.Find(part);
                MeshRenderer look = at == null ? null : at.GetComponent<MeshRenderer>();
                if (look != null) look.enabled = false;
            }
        }

        /// <summary>The rooms exist now, and each has its reflections or none.</summary>
        public void Finish(Dictionary<int, LevelRoom> rooms, Dictionary<int, (ReflectionProbe probe, int room)> probes)
        {
            foreach (var (one, home, of) in _homes)
            {
                GameAccess.SetRoom(one, rooms[home.Id]);
                // The game adds up what every switch of a circuit gives a room.
                LightSwitch main = GameAccess.MainOf(one);
                GameAccess.WireProbes(one, probes.Values.Where(p => _rooms[p.room].Switches.Any(s => s == main)).Select(p => p.probe).ToList(), of);
            }
        }

        /// <summary>After the walking area is made.</summary>
        public void Done()
        {
            foreach (Collider spot in _spots) spot.enabled = true;
            string bad = GameAccess.WrongWires(All);
            string text = $"wiring: {All.Count} switches, {_screens.Count} screen(s) with {_remotes} remote(s) or keys, {_things} other thing(s) with a switch, {_pairs} circuit(s) with two or more, {_own} lamp(s) of other maps with their own click, {Extra} lamp(s) of other maps give light, {Styled} ceiling lamp(s) look as chosen and {Bare} don't{(bad == "" ? "" : "; " + bad)}";
            if (_failed == 0 && Bare == 0 && bad == "") Core.Log("CHECK OK  " + text); else Core.Fail("CHECK BAD " + text);
        }
    }
}
