using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// Moving what isn't a thing of the map itself: the truck, and everything around the house at once (the road, the trees,
    /// the neighbours, the mountains). Both hang on the mouse like all else, and turn in quarter turns.
    /// </summary>
    public sealed partial class EditorSession
    {
        private const float TruckHigh = 3.2f, SnapGround = 0.5f, FreeGround = 0.05f, GroundStep = 0.5f;

        private bool _truckOn, _truckUnder;
        /// <summary>The mode in which dragging moves everything around the house.</summary>
        private bool _aroundOn;
        /// <summary>Where it would be without steps, and the last place of the mouse on the ground.</summary>
        private Vector2 _carryTo;
        private Vector2? _carryMouse;
        private int _carryTurn;
        private bool _carryTruck;
        private string _carryAs;
        private (string of, bool reaches) _wayKnown;

        /// <summary>The truck is chosen; the inspector shows <see cref="EnvironmentPart"/> for it.</summary>
        public bool TruckChosen => _truckOn && _selectedId == 0 && _tag < 0 && _piece == null && !Walking;
        /// <summary>Dragging moves the road, trees and neighbours instead of choosing things.</summary>
        public bool MovesEnvironment => _aroundOn && !Walking;

        /// <summary>Where someone who walks around the map begins.</summary>
        private Vector2 BehindTruck { get { var (x, z) = TruckPlace.Of(Map).At(3f, 11.5f); return new Vector2(x, z); } }

        /// <summary>The row "Truck" of the hierarchy.</summary>
        public void PickTruck()
        {
            StopTyping();
            Cancel();
            SetTool(Tool.Select);
            _selected = 0;
            LetGo();
            _aroundOn = false;
            if (Floor != 0) GoTo(0);
            _truckOn = true;
        }

        private void MoveEnvironment(bool on)
        {
            StopTyping();
            Cancel();
            if (on && Surroundings.Get(Map.Surroundings) == Surroundings.None) { Say("There is only bare ground: choose surroundings first", true); return; }
            SetTool(Tool.Select);
            _selected = 0;
            LetGo();
            _aroundOn = on;
            if (on) OpenGarden(false);
            if (on && Floor != 0) GoTo(0);
        }

        // ── The mouse ───────────────────────────────────────────────────────────

        private static Picker.Box TruckBox(TruckPlace place)
        {
            Area b = place.Body;
            return new Picker.Box(new Vector3((b.X0 + b.X1) / 2f, 0f, (b.Z0 + b.Z1) / 2f), new Vector3(b.X1 - b.X0, TruckHigh, b.Z1 - b.Z0), 0f);
        }

        /// <summary>Before anything else that comes by itself: while the environment is moved, nothing can be chosen.</summary>
        private Hit OverTruck(Hit hit)
        {
            _truckUnder = false;
            if (_aroundOn) return new Hit(HitKind.None, 0, hit.At, Vector3.UnitY, 0f);
            if (Floor != 0 || !Picker.Through(TruckBox(TruckPlace.Of(Map)), Eye.Place, _way, out float away, out Vector3 normal) || hit.Kind != HitKind.None && hit.Away <= away) return hit;
            _truckUnder = true;
            return new Hit(HitKind.None, 0, Eye.Place + _way * away, normal, away);
        }

        /// <returns>True when the mouse went down on the truck, or everything around the house is being moved.</returns>
        private bool PressGround(EditorInput i)
        {
            bool truck = _truckUnder;
            _truckOn = false;
            if (!truck && !_aroundOn) return false;
            _selected = 0;
            LetGo();
            _truckOn = truck && !_aroundOn;
            (_act, _press, _pressX, _pressY, _wasSelected) = (Act.Press, _hit, i.X, i.Y, false);
            return true;
        }

        private bool HoldsGround => TruckChosen || MovesEnvironment;

        private void CarryGround(bool byDrag, int turn = 0)
        {
            Begin(Act.Carry, byDrag);
            _carryTruck = !_aroundOn;
            TruckPlace truck = TruckPlace.Of(Map);
            Shift shift = Shift.Of(Map);
            (_carryTo, _carryTurn) = _carryTruck ? (new Vector2(truck.X, truck.Z), truck.Turn + turn) : (new Vector2(shift.X, shift.Z), shift.Turn + turn);
            (_carryMouse, _carryAs) = (null, null);
            if (!_carryTruck) FindBigPieces();
            if (byDrag && Picker.AtHeight(Eye.Place, Eye.Through(_pressX, _pressY), 0f, out Vector3 at)) _carryMouse = new Vector2(at.X, at.Z);
        }

        // ── The ring around it ──────────────────────────────────────────────────

        private int _groundFrom;
        private Vector2 _groundAt;

        private void FindGroundRing()
        {
            TruckPlace truck = TruckPlace.Of(Map);
            if (TruckChosen) (_turnAt, _turnWide, _turnFront) = (new Vector3(truck.X, 0.05f, truck.Z), 6.5f, truck.Turn * 90f + 90f); // its back
            else if (Shift.Of(Map) is var s) (_turnAt, _turnWide, _turnFront) = (new Vector3(Shift.Middle + s.X, 0.05f, Shift.Middle + s.Z), 17f, s.Turn * 90f);
        }

        private void StartGroundTurn()
        {
            TruckPlace truck = TruckPlace.Of(Map);
            Shift s = Shift.Of(Map);
            (_groundFrom, _groundAt, _carryAs) = TruckChosen ? (truck.Turn, new Vector2(truck.X, truck.Z), "0") : (s.Turn, new Vector2(s.X, s.Z), "0");
        }

        /// <summary>Only in quarter turns, whatever is held: roads and drives run straight.</summary>
        private void TurnGround()
        {
            float by = float.TryParse(_turnTyped, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) ? number : _turned;
            int quarters = (int)MathF.Round(Math.Clamp(by, -720f, 720f) / 90f);
            _turnBy = quarters * 90f;
            string to = quarters.ToString(CultureInfo.InvariantCulture);
            if (to == _carryAs) return;
            _carryAs = to;
            bool truck = TruckChosen;
            Map = _start.Clone();
            _why = PutGround(truck, _groundAt.X, _groundAt.Y, _groundFrom + quarters);
            ItemsChanged();
        }

        /// <summary>It goes as far as the mouse goes over the ground: Shift in steps of half a metre, Alt slowly and exactly.</summary>
        private void CarryOn()
        {
            if (_inside && Picker.AtHeight(Eye.Place, _way, 0f, out Vector3 at))
            {
                var now = new Vector2(at.X, at.Z);
                if (_carryMouse is { } was) _carryTo += now - was; // with Alt the mouse itself goes slower, see Slip
                _carryMouse = now;
            }
            float step = _mode == PlaceMode.Precise ? 0.01f : _mode == PlaceMode.Snap ? SnapGround : FreeGround;
            float x = MathF.Round(_carryTo.X / step) * step, z = MathF.Round(_carryTo.Y / step) * step;
            if (_lock == AxisX) z = _lockFrom.Z; else if (_lock == AxisY) x = _lockFrom.X;
            string to = FormattableString.Invariant($"{x:0.00} {z:0.00} {_carryTurn & 3}");
            if (to == _carryAs) return;
            _carryAs = to;
            Map = _start.Clone();
            _why = PutGround(_carryTruck, x, z, _carryTurn);
            ItemsChanged();
        }

        /// <returns>Why it can't be there, or null.</returns>
        private string PutGround(bool truck, float x, float z, int turn)
        {
            if (truck)
            {
                var place = new TruckPlace(x, z, turn & 3);
                Map.Truck = place.Kept();
                return TruckPlace.Of(Map).Problem(Map);
            }
            Map.Around = Surroundings.CleanAround(new MovedData { X = x, Z = z, Turn = turn });
            return MathF.Abs(x) > Surroundings.MostShift || MathF.Abs(z) > Surroundings.MostShift ? $"{Surroundings.MostShift:0} m is as far as it goes" : Surroundings.CantShift(Map);
        }

        // ── Keys, buttons and numbers ───────────────────────────────────────────

        /// <summary>To another place at once, as one step for Undo.</summary>
        private void SetGround(bool truck, float x, float z, int turn)
        {
            if (_act != Act.None) return;
            MapData was = Map.Clone();
            if (PutGround(truck, x, z, turn) is { } why) { Map = was; Say(why, true); return; }
            Done();
        }

        private void ChangeGround(bool truck, float east, float north, int turn)
        {
            TruckPlace t = TruckPlace.Of(Map);
            Shift s = Shift.Of(Map);
            if (truck) SetGround(true, t.X + east, t.Z + north, t.Turn + turn); else SetGround(false, s.X + east, s.Z + north, s.Turn + turn);
        }

        private void TruckBack()
        {
            if (_act != Act.None) return;
            if (Map.Truck == null) { Say("The truck is at its usual place"); return; }
            SetGround(true, TruckPlace.Usual.X, TruckPlace.Usual.Z, 0);
            if (Map.Truck == null) Say("The truck is back at its usual place");
        }

        private void EnvironmentBack()
        {
            if (_act != Act.None) return;
            Map.Around = null;
            Done();
            Say("The environment is back at its usual place");
        }

        /// <summary>What was typed in one of the number fields of the truck or the environment.</summary>
        private bool SetGroundField(string field)
        {
            if (field is not ("truckx" or "truckz" or "aroundx" or "aroundz")) return false;
            string text = _text.Replace(',', '.').Trim(' ', 'm');
            if (text == "") return true;
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value)) { Say($"\"{_text}\" isn't a number", true); return true; }
            value = Math.Clamp(value, -1000f, 1000f);
            TruckPlace t = TruckPlace.Of(Map);
            Shift s = Shift.Of(Map);
            if (field[0] == 't') SetGround(true, field == "truckx" ? value : t.X, field == "truckz" ? value : t.Z, t.Turn);
            else SetGround(false, field == "aroundx" ? value : s.X, field == "aroundz" ? value : s.Z, s.Turn);
            return true;
        }

        private static readonly string[] Winds = { "east", "south", "west", "north" };

        /// <summary>In the inspector: for the truck when that is chosen, otherwise for everything around the house.</summary>
        internal void EnvironmentPart(DrawList d, Ui ui, float x, ref float y, float w)
        {
            float top = y;
            void Line(string text, uint color = 0) { d.Text(x, top, w, 21f, Ui.Cut(text, w, 13, false), 13, color == 0 ? Dim : color); top += 21f; }
            bool Wide(string text, bool on = false, bool enabled = true, string icon = null, string tip = null)
            {
                bool hit = ui.Button(x, top, w, 30f, text, on, enabled, Align.Middle, 0, 13, icon, tip);
                top += 35f;
                return hit && _act == Act.None;
            }
            float Number(string text, float value, string field)
            {
                float change = 0f;
                d.Text(x, top, 112f, 28f, text, 13, Ink);
                TextField(d, ui, field, x + 114f, top, w - 190f, 28f, FormattableString.Invariant($"{value:0.00} m"));
                if (ui.Button(x + w - 68f, top, 32f, 28f, "-", false, true, Align.Middle, 0, 16)) { StopTyping(); change = -GroundStep; }
                if (ui.Button(x + w - 32f, top, 32f, 28f, "+", false, true, Align.Middle, 0, 16)) { StopTyping(); change = GroundStep; }
                top += 32f;
                return _act == Act.None ? change : 0f;
            }

            if (TruckChosen)
            {
                TruckPlace truck = TruckPlace.Of(Map);
                Line("Players begin in it. It can stand anywhere on the");
                Line("plot, but not in the house or on your things.");
                top += 3f;
                float east = Number("East", truck.X, "truckx"), north = Number("North", truck.Z, "truckz");
                if (east != 0f || north != 0f) ChangeGround(true, east, north, 0);
                if (Wide($"Its back looks {Winds[truck.Turn]}: turn (R)", icon: "turn")) ChangeGround(true, 0f, 0f, 1);
                if (Wide("Back to its usual place", enabled: Map.Truck != null, icon: "undo")) TruckBack();
                if (Map.Rooms.Count > 0 && _act == Act.None)
                {
                    if (!ReferenceEquals(_wayKnown.of, _lastText)) _wayKnown = (_lastText, Surroundings.WayOf(Map).Reaches);
                    if (_wayKnown.reaches) Line("There is a way from it to every front door.", Good); else Line("There is no way to every front door from here.", Doubt);
                }
            }
            else if (Surroundings.Get(Map.Surroundings) == Surroundings.None) Line("Bare ground: there is nothing to move.");
            else
            {
                if (Wide(_aroundOn ? "Ready with moving" : "Move environment", _aroundOn, icon: "move", tip: "The road, trees, neighbours and mountains together; the house and the truck stay")) MoveEnvironment(!_aroundOn);
                if (Map.Outlook < Surroundings.Newest && Wide("Use the improved version", icon: "tree", tip: "This map was made with an older version of these surroundings and still looks as it did then")) { Surroundings.Choose(Map, Map.Surroundings); Done(); }
                if (_aroundOn || Map.Around != null)
                {
                    Shift shift = Shift.Of(Map);
                    if (_aroundOn) Line("Drag in the picture to move all of it. R: turn.");
                    float east = Number("To the east", shift.X, "aroundx"), north = Number("To the north", shift.Z, "aroundz");
                    if (east != 0f || north != 0f) ChangeGround(false, east, north, 0);
                    if (Wide($"A quarter turn: {shift.Turn * 90} degrees now", icon: "turn")) ChangeGround(false, 0f, 0f, 1);
                    if (Wide("Back to its usual place", enabled: Map.Around != null, icon: "undo")) EnvironmentBack();
                }
            }
            y = top;
        }

        // ── In the picture ──────────────────────────────────────────────────────

        private void GroundMarks(DrawList d)
        {
            bool carries = _act == Act.Carry;
            if (carries && !_carryTruck || _aroundOn)
            {
                uint color = Wrong ? Bad : Accent;
                if (Surroundings.RoadOf(Map) is { } road)
                {
                    // As far as can be seen; the lines are only drawn where the camera looks.
                    Area g = Layout.Ground;
                    var near = new Area(MathF.Max(road.X0, g.X0 - 60f), MathF.Max(road.Z0, g.Z0 - 60f), MathF.Min(road.X1, g.X1 + 60f), MathF.Min(road.Z1, g.Z1 + 60f));
                    if (near.X1 > near.X0 && near.Z1 > near.Z0) Square(d, near.X0, near.Z0, near.X1, near.Z1, 0.1f, 3, color);
                }
                if (carries) foreach (Picker.Box box in _bigPieces) Cage(d, Shifted(box), color, 2);
            }
            if (carries && _carryTruck || TruckChosen)
            {
                TruckPlace place = TruckPlace.Of(Map);
                uint color = Wrong ? Bad : Accent;
                Cage(d, TruckBox(place), color, 2);
                Area space = place.Space;
                Square(d, space.X0, space.Z0, space.X1, space.Z1, 0.04f, 2, color);
                // An arrow where players get out.
                var (bx, bz) = place.At(TruckPlace.Behind, TruckPlace.Middle);
                var (wx, wz) = place.Way;
                Vector3 from = new(bx, 0.05f, bz), way = new(wx, 0f, wz), side = new(wz, 0f, -wx), tip = from + way * 2.4f;
                Eye.Line(d, from, tip, 3, color);
                Eye.Line(d, tip, tip - way * 0.7f + side * 0.5f, 3, color);
                Eye.Line(d, tip, tip - way * 0.7f - side * 0.5f, 3, color);
            }
            else if (_truckUnder && _act is Act.None or Act.Press) Cage(d, TruckBox(TruckPlace.Of(Map)), 0xFFFFFFB0, 1);
        }

        /// <summary>Houses and other big things around the house, as they were when the environment was taken; shown as boxes, as the real ones only follow when the mouse is still.</summary>
        private readonly List<Picker.Box> _bigPieces = new();
        private Shift _bigFrom;

        private void FindBigPieces()
        {
            _bigPieces.Clear();
            _bigFrom = Shift.Of(Map);
            if (Surroundings.Plan(Map) is not { } made) return;
            foreach (Placed p in made.Pieces)
                if (Surroundings.Piece(p.Asset) is var a && a.Width * a.Depth > 80f && a.Depth > 4f && a.Width < 60f && _bigPieces.Count < 24)
                    _bigPieces.Add(new Picker.Box(new Vector3(p.X, p.Y, p.Z), new Vector3(a.Width, a.Height, a.Depth) * p.Size, p.Angle));
        }

        private Picker.Box Shifted(Picker.Box box)
        {
            Shift now = Shift.Of(Map);
            var (x, z) = _bigFrom.In(box.At.X, box.At.Z);
            (x, z) = now.Out(x, z);
            return box with { At = new Vector3(x, box.At.Y, z), Angle = box.Angle + (now.Turn - _bigFrom.Turn) * 90f };
        }

        /// <summary>For the bar at the bottom; null when neither is being moved.</summary>
        private string GroundHint() => _act == Act.Carry ? _byDrag ? "Let go to put it down   R: a quarter turn   Shift: steps of half a metre" : "Click: put it down   R: a quarter turn   Esc: cancel"
            : HoldsGround && _act == Act.Turn ? "Let go when it's right: it goes in quarter turns   Esc: cancel" : HoldsGround && _ringUnder ? "Drag the ring: a quarter turn"
            : MovesEnvironment ? "Drag, or G: move everything around the house   R or the ring: a quarter turn   Esc: ready"
            : TruckChosen ? "G or drag: move   R or the ring: a quarter turn   T: back to its usual place" : null;
    }
}
