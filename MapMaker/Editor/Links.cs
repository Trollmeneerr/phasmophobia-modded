using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>Which switch turns on which lamp: the choices of a lamp, linking by clicking, and the lines that show it.</summary>
    public sealed partial class EditorSession
    {
        private List<Circuit> _circuits;
        private int _circuitsOf = -1;

        /// <summary>Worked out again only after something changed.</summary>
        private List<Circuit> Circuits()
        {
            if (_circuitsOf != Version) (_circuits, _circuitsOf) = (Wiring.Of(Map), Version);
            return _circuits;
        }

        private Works.Band _band;
        private ItemData _bandFor;
        private string _bandText;
        private bool _bandJoined;
        private int _bandsOf = -1;

        /// <summary>What the selected guitar, amplifier or pedal goes with. Worked out again only after something changed.</summary>
        private void FindBand(ItemData item)
        {
            if (_bandsOf == Version && _bandFor == item) return;
            (_bandsOf, _bandFor) = (Version, item);
            List<Works.Band> all = Works.Bands(Map, Works.Chosen(Map));
            _band = all.Find(b => b.Guitar == item || b.Amp == item || b.Pedal == item);
            _bandText = Works.BandText(all, item, out _bandJoined);
        }

        /// <summary>From the guitar to its amplifier and its pedal, when one of the three is selected.</summary>
        private void BandLines(DrawList d)
        {
            if (SelectedItem is not { } item || !Works.IsBand(item.Asset)) return;
            FindBand(item);
            if (_band == null) return;
            Vector3 from = CentreOf(_band.Guitar.Id);
            To(_band.Amp);
            To(_band.Pedal);
            if (item != _band.Guitar) Dot(d, from);

            void To(ItemData other)
            {
                if (other == null) return;
                Vector3 to = CentreOf(other.Id);
                Eye.Line(d, from, to, 2, InLine);
                Dot(d, to);
            }
        }

        private Circuit SelectedCircuit => SelectedItem is { } lamp ? Circuits().Find(c => c.Lamps.Contains(lamp)) : SelectedPart is { Kind: WallKind.Switch } part ? Circuits().Find(c => c.Switches.Contains(part)) : null;

        private bool CanLink => SelectedPart?.Kind == WallKind.Switch || Wiring.IsLamp(SelectedItem?.Asset);

        /// <summary>From now on every click links something to the selected lamp or switch, until Esc.</summary>
        private void StartLinking()
        {
            if (Map.WallParts.All(p => p.Kind != WallKind.Switch)) { Say("Hang a light switch on a wall first: \"Switch\" at the top", true); return; }
            _tool = Tool.Link;
        }

        private bool Linkable(int id) => SelectedItem != null ? Map.WallParts.Any(p => p.Id == id && p.Kind == WallKind.Switch) : Wiring.IsLamp(Map.Items.FirstOrDefault(i => i.Id == id)?.Asset);

        /// <summary>What a click means while linking: the nearest one on the screen, also when something stands in front of it.</summary>
        private int LinkUnder(EditorInput i)
        {
            if (Linkable(_hit.Id)) return _hit.Id;
            var (best, near) = (0, 26f);
            foreach (int id in Here.WallParts.Select(p => p.Id).Concat(Here.Items.Select(o => o.Id)).Where(Linkable))
                if (Eye.OnScreen(CentreOf(id), out float x, out float y) && MathF.Max(MathF.Abs(x - i.X), MathF.Abs(y - i.Y)) is var away && away < near) (best, near) = (id, away);
            return best;
        }

        /// <summary>The middle of a lamp or switch.</summary>
        private Vector3 CentreOf(int id)
        {
            if (Map.Items.FirstOrDefault(o => o.Id == id) is { } lamp) return new Vector3(lamp.X, lamp.Y + Layout.BaseOf(lamp.Floor - Floor) + Layout.SizeOf(lamp).height / 2f, lamp.Z);
            WallPart part = Map.WallParts.First(p => p.Id == id);
            WallSpot at = Layout.SpotOf(part);
            return new Vector3(at.X, Layout.HeightOfSwitch(part) + Layout.BaseOf(part.Floor - Floor), at.Z);
        }

        private void Link(int id)
        {
            bool fromLamp = SelectedItem != null;
            if (!Linkable(id)) { Say(fromLamp ? "Click a light switch" : "Click a lamp", true); return; }
            ItemData lamp = fromLamp ? SelectedItem : Map.Items.First(i => i.Id == id);
            int part = fromLamp ? id : _selected;
            // What it named before is forgotten when it went with its room until now.
            if (lamp.Control != LampControl.Switches) (lamp.Control, lamp.Switches) = (LampControl.Switches, null);
            else if (lamp.Switches is { Length: MapFile.MaxSwitches } full && !full.Contains(part)) { Say($"A lamp can have {MapFile.MaxSwitches} switches", true); return; }
            Wiring.Toggle(lamp, part);
            Done();
        }

        private void SetControl(ItemData lamp, LampControl control)
        {
            if (lamp.Control != control)
            {
                lamp.Control = control;
                Done();
            }
            if (control == LampControl.Switches) StartLinking();
            else if (_tool == Tool.Link) _tool = Tool.Select;
        }

        /// <summary>One line about what is switched with what.</summary>
        private string LinkText()
        {
            Circuit c = SelectedCircuit;
            if (c == null) return "It isn't in a room.";
            int switches = c.SwitchCount, lamps = c.Lamps.Count + (c.Room != null ? Shape.Tiles(Map, c.Room).Sum(t => Layout.LampSpots(t).Count) : 0);
            string Of(int n, string what) => $"{n} {what}{(n == 1 ? "" : what == "switch" ? "es" : "s")}";
            if (SelectedPart != null) return lamps == 0 ? "No lamps yet." : switches > 1 ? $"{Of(lamps, "lamp")}, {Of(switches, "switch")}: each of them works." : $"Switches {Of(lamps, "lamp")}.";
            if (c.Own) return "Click the lamp itself.";
            if (SelectedItem.Control == LampControl.Switches && Wiring.ControlOf(Map, SelectedItem) != LampControl.Switches) return "No switch chosen yet: it goes with its room.";
            return switches == 0 ? "No switch in this room yet." : switches == 1 ? "1 switch." : $"{switches} switches: each of them works.";
        }

        /// <summary>From every switch to every lamp of what is selected.</summary>
        private void Links(DrawList d)
        {
            if (_tool == Tool.Link && !CanLink) _tool = Tool.Select; // it was removed
            if (_tool == Tool.Link)
                foreach (int id in Here.WallParts.Select(p => p.Id).Concat(Here.Items.Select(o => o.Id)).Where(Linkable)) Dot(d, CentreOf(id), id == HoverId ? 0xFFFFFFFF : Theme.Fade(InLine, 0x80));
            if (SelectedCircuit is not { Own: false } c) return;
            var switches = c.Switches.Select(p => CentreOf(p.Id)).ToList();
            var lamps = c.Lamps.Select(l => CentreOf(l.Id)).ToList();
            List<RoomData> tiles = c.Room != null ? Shape.Tiles(Map, c.Room) : null;
            if (tiles != null)
                foreach (Thing thing in _nearThings)
                    if (thing.Kind is ThingKind.Switch or ThingKind.Lamp && thing.N != 0 && tiles.Exists(t => t.Id == thing.Id)) (thing.Kind == ThingKind.Lamp ? lamps : switches).Add(new Vector3(thing.X, thing.Y, thing.Z));
            // Of the selected thing itself only its own lines.
            (SelectedItem != null ? lamps : switches).Clear();
            (SelectedItem != null ? lamps : switches).Add(CentreOf(_selected));
            foreach (Vector3 from in switches)
                foreach (Vector3 to in lamps)
                {
                    Eye.Line(d, from, to, 2, InLine);
                    Dot(d, SelectedItem != null ? from : to);
                }
        }

        private void Dot(DrawList d, Vector3 at, uint? color = null)
        {
            if (Eye.OnScreen(at, out float x, out float y)) d.Fill(x - 5f, y - 5f, 10f, 10f, color ?? InLine);
        }
    }
}
