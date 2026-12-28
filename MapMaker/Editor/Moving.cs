using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// Everything that hangs on the mouse until it's put down: moving (G), new things, new rooms and pulling
    /// walls. The map is always worked out again from how it was at the start, so nothing is lost by going back and forth.
    /// </summary>
    public sealed partial class EditorSession
    {
        private enum Act { None, Press, Pan, Frame, Move, Turn, NewRoom, Resize, Stretch, Widen, Spot, Carry, Mix }

        private Act _act;
        private MapData _start;
        /// <summary>Why it can't stay here, or null.</summary>
        private string _why;
        private bool _byDrag;
        private float _pressX, _pressY;
        private Hit _press;
        private bool _wasSelected;

        // Moving furniture
        private ItemData _newItem;
        private List<ItemData> _newRiders = new(); // what stands on the new item: a copied table keeps its cups
        /// <summary>How the item hangs on the mouse; the others, which it keeps to; where it goes; from where it would rest to where it was grabbed.</summary>
        private Hanging _hanging = new();
        private List<ItemData> _others = new();
        private Aim? _aim;
        private Vector3? _grab;
        private float _lift, _usualTurn;
        /// <summary>What it stood on when it was taken, and whether the player gave it another height since: only then it keeps being higher on other furniture.</summary>
        private int _liftOn;
        private bool _lifted;
        /// <summary>Where a new switch is copied from: it keeps the height.</summary>
        private WallPart _like;
        /// <summary>It can stay here, but it's in something else.</summary>
        private string _doubt;

        // Moving the rest
        private MapData _newRoom;
        private WallKind? _newPart;
        private Vector2? _grip, _point; // from the mouse to the thing's middle; the last place of the mouse
        private int _turns;
        private bool _flip, _sideKnown, _side;
        private Picker.Box? _refused; // a new door that doesn't fit is only shown as a box

        /// <summary>How things follow the mouse now: freely, in steps (Shift) or exactly (Alt).</summary>
        private PlaceMode _mode;
        /// <summary>How far what hangs on the mouse stays behind it since it was moved slowly; and where the mouse was.</summary>
        private float _slipX, _slipY, _wasX, _wasY;

        // Rooms
        private int _edgeX, _edgeZ;
        private float _planeY;
        private static readonly (int x, int z)[] Handles = { (-1, -1), (-1, 0), (-1, 1), (0, -1), (0, 1), (1, -1), (1, 0), (1, 1) };
        private const float HandleY = 0.05f;
        /// <summary>Shift was held on a room while another is chosen: a click makes them one, pulling moves or frames.</summary>
        private bool _combine;
        private readonly List<Guide> _roomGuides = new();
        private RoomStep RoomSteps => _mode switch { PlaceMode.Snap => RoomStep.Grid, PlaceMode.Precise => RoomStep.Exact, _ => RoomStep.Free };

        /// <summary>The hiding spot that was chosen, to go back to.</summary>
        private int _spotBefore;

        private bool IsNew => _newItem != null || _newRoom != null || _newPart != null;

        // ── Starting and ending ─────────────────────────────────────────────────

        private void Begin(Act act, bool byDrag)
        {
            _start = Map.Clone();
            _spotBefore = HideId;
            (_act, _byDrag, _why, _doubt, _grip, _point, _turns, _flip, _sideKnown, _refused, _windowLike) = (act, byDrag, null, null, null, null, 0, false, false, null, null);
            (_slipX, _slipY, _ringUnder) = (0f, 0f, false);
            (_grab, _aim, _lift, _others, _lifted, _liftOn) = (null, null, 0f, Solids(_start.Items), true, 0);
            (_newItem, _newRoom, _newPart, _mirrored, _wallBack) = (null, null, null, false, 0);
            (_spotAt, _like) = (null, null);
            _roomGuides.Clear();
            FreeAxis();
        }

        /// <summary>What something can stand on or against: not the outline of a hiding spot.</summary>
        private List<ItemData> Solids(List<ItemData> items) => Hideout.InSight(items, _shut).FindAll(o => !Hideout.Is(o));

        private void StartMove(bool byDrag)
        {
            if (_tag >= 0) { TakeSpot(byDrag, Spots()[_tag].Angle); return; }
            if (HoldsGround) { CarryGround(byDrag); return; }
            if (_piece != null) TakePiece();
            if (_selected == 0) { Say("Click something first; then G moves it", true); return; }
            if (IsLocked() || !TakeLamp()) return;
            Begin(Act.Move, byDrag);
            if (SelectedItem is not { } item) return;
            Hold(item);
            if (byDrag) _grab = _press.At - new Vector3(item.X, item.Y - _lift, item.Z);
            else if (!_inside) _grab = Vector3.Zero; // by the button: it comes to the mouse
        }

        /// <summary>The selected item is taken: what is on it comes along, and the rest is what it can stand on.</summary>
        private void Hold(ItemData item)
        {
            var riders = With(_start.Items, item);
            _others = Solids(_start.Items).Where(o => o.Id != item.Id && riders.All(r => r.Id != o.Id)).ToList();
            _hanging = Placing.HeldAs(_start, _others, item);
            _lift = LiftOf(_start, _hanging, _others, item);
            (_lifted, _liftOn) = (false, Placing.Under(_others, item, default, true).on?.Id ?? 0);
            (_heldLift, _heldTurn, _heldAt) = (_lift, _hanging.Basis + _hanging.Turn, _hanging.At);
        }

        /// <summary>How much higher an item is than where it would rest.</summary>
        private static float LiftOf(MapData map, Hanging held, List<ItemData> others, ItemData item) => held.At.Kind == HoldKind.Opening ? item.Y - InOpening.HeightIn(map.WallParts.Find(p => p.Id == held.At.Id), item) : others.Any(o => Placing.StandsOn(item, o)) ? 0f : item.Y - Placing.RestHeight(others, item, default, true);

        private void HangItem(ItemData like, List<ItemData> riders = null)
        {
            riders ??= new List<ItemData>();
            Cancel();
            if (Map.Items.Count + riders.Count >= MapFile.MaxItems) { Say("This map is full", true); return; }
            Begin(Act.Move, false);
            (_newItem, _newRiders, _grab) = (like.Clone(), riders.ConvertAll(r => r.Clone()), Vector3.Zero);
            _newItem.Floor = Floor;
            _newItem.Locked = false;
            if (Hideout.Is(like)) { _newItem.Name ??= FreeHideName(); _newItem.Box ??= Hideout.First; }
            // Its front to the camera, and turned as the last one was.
            _hanging = new Hanging { Basis = Placing.Facing(like, Eye.Quarter + 180f), Turn = _usualTurn };
            (_selected, _tool) = (0, Tool.Select);
        }

        private void HangRoom(MapData preset)
        {
            Cancel();
            if (Map.Rooms.Count >= MapFile.MaxRooms) { Say("This map is full", true); return; }
            Begin(Act.Move, false);
            (_newRoom, _grip, _selected, _tool) = (preset, Vector2.Zero, 0, Tool.Select);
        }

        /// <summary>The size chosen last, for the next window.</summary>
        private string _windowStyle = "medium";

        private void HangPart(WallKind kind)
        {
            Cancel();
            if (Map.WallParts.Count >= MapFile.MaxWallParts) { Say("This map is full", true); return; }
            Begin(Act.Move, false);
            (_newPart, _wallKind, _grip, _selected, _tool) = (kind, kind, Vector2.Zero, 0, Tool.Wall);
        }

        private void Duplicate()
        {
            if (_piece is { } piece) { HangItem(new ItemData { Asset = piece.Asset, Angle = piece.Angle, Size = MathF.Round(piece.Size * 20f) / 20f }); return; }
            if (!TakeLamp()) return;
            if (SelectedRoom is { } room) HangRoom(Presets.FromRoom(Map, room));
            else if (SelectedItem is { } item)
            {
                List<ItemData> riders = With(Map.Items, item), others = Seen.Items.Where(o => o != item && !riders.Contains(o)).ToList();
                Hanging held = Placing.HeldAs(Map, others, item);
                float lift = LiftOf(Map, held, others, item);
                HangItem(item, riders);
                if (_newItem != null) (_hanging, _lift) = (held, lift);
            }
            else if (SelectedPart is { } part) HangLike(part);
        }

        /// <summary>Another door, window or closet like this one.</summary>
        private void HangLike(WallPart part)
        {
            if (part.Kind == WallKind.Window) _windowStyle = part.Style ?? _windowStyle;
            if (part.Kind == WallKind.Door) { DoorsLike(part.Style); _doorTint = part.Tint; }
            if (part.Kind == WallKind.Breaker) _breakerStyle = part.Style;
            if (part.Kind == WallKind.Switch) _switchStyle = part.Style;
            HangPart(part.Kind);
            _like = part.Clone();
            if (part.Kind == WallKind.Window) _windowLike = part.Clone(); else _mirrored = part.Mirror;
        }

        /// <summary>Puts everything back as it was.</summary>
        private void Cancel()
        {
            if (_mixing) (_mixing, _doorTint, _paintTint) = (false, _wasDoor, _wasPaint);
            if (_act is Act.Move or Act.Turn or Act.NewRoom or Act.Resize or Act.Stretch or Act.Widen or Act.Spot or Act.Carry or Act.Mix)
            {
                Map = _start.Clone();
                if (IsNew || _act == Act.NewRoom) _selected = _spotBefore; // or 0
                Refresh();
            }
            (_act, _start, _why, _doubt, _refused, _newItem, _newRoom, _newPart) = (Act.None, null, null, null, null, null, null, null);
            FreeAxis();
            if (_tool == Tool.Wall) _tool = Tool.Select;
        }

        private void Confirm(bool another)
        {
            if (_act == Act.Move && IsNew && _point == null && _aim == null) return; // it isn't in the world yet
            bool spot = _act == Act.Spot;
            if (spot && _spotAt == null) { if (_byDrag) Cancel(); return; }
            if (_why != null)
            {
                Say(_why, true);
                if (_byDrag) Cancel();
                return;
            }
            var (item, riders, held, preset, part, turns, lift, flip, mirrored, back, like, copied) = (_newItem, _newRiders, _hanging, _newRoom, _newPart, _turns, _lift, _flip, _mirrored, _wallBack, _windowLike, _like);
            if (_lock != 0 && item != null && SelectedItem is { } raised) lift = raised.Y - Placing.RestHeight(_others, raised, default, true); // the next one is as high
            bool drawn = _act == Act.NewRoom;
            int had = item == null ? _start.Items.Find(o => o.Id == _selected)?.Hide ?? 0 : 0;
            if (item != null) _usualTurn = held.Turn;
            (_act, _start, _doubt, _refused, _newItem, _newRoom, _newPart) = (Act.None, null, null, null, null, null, null);
            DropLoose();
            FreeAxis();
            if (drawn) JoinDrawn(another);
            if (back != 0) { Map.WallParts.RemoveAll(p => p.Id == back); _selected = 0; Say("The wall is back"); }
            Done();
            if (spot) { SpotIsDown(another); return; }
            if (SelectedItem is { } down)
            {
                OpenRowOf(_selected);
                SayCrossed(down, had);
                if (item != null && Hideout.Is(item) && riders.Count == 0) Say("Pull the blocks on the outline to scale it, and drag things into it");
            }
            // Until Esc: a house has many doors. A passage or missing wall stays chosen, to give it another width.
            if (part is { } kind && (another || kind != WallKind.Breaker && !Layout.CanWiden(kind))) { HangPart(kind); (_flip, _mirrored, _windowLike, _like, _lift) = (flip, mirrored, like, copied, lift); }
            else if (_tool == Tool.Wall) _tool = Tool.Select;
            if (!another) return;
            if (item != null) { HangItem(item, riders); (_hanging, _lift, _mirrored) = (held, lift, mirrored); }
            if (preset != null) { HangRoom(preset); _turns = turns; }
        }

        private void ActKeys(EditorInput i)
        {
            if (i.Escape || Eye.RightClick) { Cancel(); return; }
            if (_act == Act.Frame) return;
            if (i.Enter && _act is Act.Move or Act.Turn or Act.Spot or Act.Carry && !_byDrag) { Confirm(false); return; }
            if (i.Delete && _act is Act.Move or Act.Turn or Act.Spot) { bool own = !IsNew; Cancel(); if (own) Delete(); return; }
            if (i.Other != 0) { if (_newItem != null) NextAlike(i.Other); return; }
            if (i.Axis != 0) { LockAxis(i.Axis); return; }
            if (_act == Act.Move && (i.Mirror || i.Turn) && (_newPart ?? SelectedPart?.Kind) == WallKind.Window)
            {
                // One after the other: mirrored and then turned isn't the same as turned and then mirrored.
                _windowLike ??= _newPart != null ? new WallPart { Kind = WallKind.Window, Style = _windowStyle } : _start.WallParts.First(p => p.Id == _selected).Clone();
                if (i.Mirror) Windows.Mirror(_windowLike); else Windows.Rotate(_windowLike);
                return;
            }
            if (i.Mirror && _act == Act.Move) { MirrorHeld(); return; }
            if (_act == Act.Carry && i.Turn) { _carryTurn += i.Shift ? 3 : 1; return; }
            if (_act == Act.Spot && i.Turn) { _spotAngle = Layout.Degrees(MathF.Round(_spotAngle / 45f) * 45f + (i.Shift ? -45f : 45f)); return; }
            if (!i.Turn || _act != Act.Move) return;
            _turns++;
            _flip = !_flip;
            float step = (_newItem ?? SelectedItem) is { } item && Stairs.Is(item) ? 90f : _mode == PlaceMode.Precise ? 1f : 45f;
            TurnHeld(step);
        }

        /// <summary>To the next whole step.</summary>
        private void TurnHeld(float step)
        {
            float at = _hanging.Turn / step;
            _hanging.Turn = Layout.Degrees((MathF.Floor(at + 0.01f) + 1f) * step);
        }

        // ── Every frame ─────────────────────────────────────────────────────────

        /// <summary>
        /// While Alt is held the thing goes slower than the mouse. What it stays behind is made up again while the mouse moves on
        /// without Alt, so that it never jumps.
        /// </summary>
        private void Slip(in EditorInput i)
        {
            float dx = i.X - _wasX, dy = i.Y - _wasY;
            (_wasX, _wasY) = (i.X, i.Y);
            if (_act is Act.None or Act.Press or Act.Pan or Act.Frame or Act.Turn) { (_slipX, _slipY) = (0f, 0f); return; }
            if (Eye.Looking || dx == 0f && dy == 0f) return;
            if (_mode == PlaceMode.Precise) (_slipX, _slipY) = (_slipX - dx * (1f - Slowly), _slipY - dy * (1f - Slowly));
            else if (_slipX != 0f || _slipY != 0f)
            {
                float left = MathF.Max(0f, 1f - (MathF.Abs(dx) + MathF.Abs(dy)) / 60f);
                (_slipX, _slipY) = (_slipX * left, _slipY * left);
            }
        }

        private void Work(EditorInput i)
        {
            HoverId = 0;
            if (_act is Act.Move or Act.Turn or Act.Spot or Act.Carry && !_byDrag)
            {
                if (_act == Act.Carry) CarryOn(); else if (_act == Act.Move) Move(i); else if (_act == Act.Spot) MoveSpot(i); else Turn(i);
                if (_inside && i.LeftDown) Confirm(i.Ctrl);
                return;
            }
            switch (_act)
            {
                case Act.None:
                    if (_inside) HoverId = _tool is Tool.Select or Tool.Pick ? _hit.Id : _tool == Tool.Link ? LinkUnder(i) : _tool == Tool.Join && _hit.Kind is HitKind.Floor or HitKind.Wall ? _hit.Id : 0;
                    if (_ringUnder || _spotUnder) HoverId = 0;
                    if (_inside && i.LeftDown) Press(i);
                    return;
                case Act.Press:
                    if (MathF.Abs(i.X - _pressX) + MathF.Abs(i.Y - _pressY) > 7f && i.Left) Drag();
                    break;
                case Act.Pan: Eye.Pan(i.MovedX, i.MovedY); break;
                case Act.Move: Move(i); break;
                case Act.Turn: Turn(i); break;
                case Act.NewRoom: DrawRoom(i); break;
                case Act.Resize: Resize(i); break;
                case Act.Stretch: StretchSpot(); break;
                case Act.Widen: Widen(i); break;
                case Act.Spot: MoveSpot(i); break;
                case Act.Carry: CarryOn(); break;
                case Act.Mix: return; // the colour picker ends it
            }
            if (i.Left) return;
            if (_act == Act.Frame) { ChooseFramed(i); return; }
            if (_act == Act.Press && _combine) { (_act, _combine) = (Act.None, false); Combine(Map.Rooms.FirstOrDefault(r => r.Id == _press.Id)); return; }
            if (_act == Act.Press && _framing) { _selected = _press.Id; if (_selected != 0) OpenRowOf(_selected); } // Shift + click without dragging
            if (_act == Act.Press && _also.Contains(_press.Id)) _selected = _press.Id; // clicked and not dragged: only this one
            if (_act is Act.Press or Act.Pan) _act = Act.None;
            else if (_act == Act.NewRoom && SelectedRoom == null) { Cancel(); Say($"Drag a bit further: a room is at least {Layout.MinRoom} m", true); }
            else Confirm(_act == Act.NewRoom && i.Ctrl);
        }

        private void Press(EditorInput i)
        {
            _framing = _combine = false;
            if (_spotUnder) { Begin(Act.Stretch, true); (_edgeX, _edgeZ) = (_spotX, _spotZ); return; }
            if (_ringUnder) { BeginTurn(true); return; }
            if (_tool == Tool.Room)
            {
                if (Map.Rooms.Count >= MapFile.MaxRooms) { Say("This map is full", true); return; }
                if (!Picker.AtHeight(Eye.Place, _way, 0f, out Vector3 at)) return;
                Begin(Act.NewRoom, true);
                (_grip, _selected) = (new Vector2(at.X, at.Z), 0);
                return;
            }
            if (_tool == Tool.Pick) { SetTool(Tool.Select); PickUp(); return; }
            if (_tool == Tool.Link) { Link(LinkUnder(i)); return; }
            if (_tool == Tool.Join) { Combine(Map.Rooms.FirstOrDefault(r => r.Id == _hit.Id)); return; }
            if (_tool == Tool.Select && PressLoose(i)) return;
            if (TakeEnd(i)) return;
            if (_tool == Tool.Paint)
            {
                if (_hit.Kind == HitKind.Part && Map.WallParts.Find(p => p.Id == _hit.Id) is { Kind: WallKind.Closet } closet)
                {
                    if (Paint(closet)) Done();
                    return;
                }
                if (_hit.Kind is not (HitKind.Wall or HitKind.Floor) || Map.Rooms.FirstOrDefault(r => r.Id == _hit.Id) is not { } room) { Say("Click a wall or a floor", true); return; }
                if (Paint(room, _oneWall != i.Shift)) Done();
                return;
            }
            if (SelectedRoom is { } chosen)
                foreach (var (x, z) in Handles)
                    if (Eye.OnScreen(HandleAt(chosen, x, z), out float hx, out float hy) && MathF.Abs(hx - i.X) < 11f && MathF.Abs(hy - i.Y) < 11f)
                    {
                        Begin(Act.Resize, true);
                        PullEdge(chosen, x, z, HandleY, i.X, i.Y);
                        return;
                    }
            if (i.Shift && _tool == Tool.Select && SelectedRoom != null && _hit.Kind is HitKind.Floor or HitKind.Wall)
            {
                (_combine, _act, _press, _pressX, _pressY, _wasSelected) = (true, Act.Press, _hit, i.X, i.Y, _hit.Id == _selected);
                return;
            }
            if (_hit.Kind == HitKind.Own)
            {
                PickOwn(_hit.Id);
                (_act, _press, _pressX, _pressY, _wasSelected) = (Act.Press, _ownLamp != 0 ? _hit : _hit with { Kind = SelectedPart != null ? HitKind.Part : HitKind.None, Id = _selected }, i.X, i.Y, false);
                OpenRowOf(_selected);
                return;
            }
            _ownLamp = 0;
            _framing = i.Shift && _tool == Tool.Select && SelectedRoom == null && _tag < 0 && _hit.Kind is HitKind.None or HitKind.Floor or HitKind.Wall;
            if (_framing) { (_act, _press, _pressX, _pressY, _wasSelected) = (Act.Press, _hit, i.X, i.Y, false); return; }
            if ((i.Shift || i.Ctrl) && _hit.Kind == HitKind.Item && SelectedItem != null) { AddOrDrop(_hit.Id); return; }
            (_act, _press, _pressX, _pressY, _wasSelected) = (Act.Press, _hit, i.X, i.Y, _hit.Id != 0 && _hit.Id == _selected);
            if (!_also.Contains(_hit.Id)) _selected = _hit.Id; // of a group: all of it is dragged
            if (_selected != 0) OpenRowOf(_selected);
        }

        private static Vector3 HandleAt(RoomData r, int x, int z) => new(r.MiddleX + x * r.Width / 2f, HandleY, r.MiddleZ + z * r.Depth / 2f);

        /// <summary>The mouse went down on something and moves now.</summary>
        private void Drag()
        {
            if (_combine && !_wasSelected) _framing = true; // over the floor of another room
            _combine = false;
            if (_framing) { _act = Act.Frame; return; }
            if (_tag >= 0 || _piece != null || HoldsGround) { StartMove(true); return; }
            if (_press.Kind is HitKind.Item or HitKind.Part or HitKind.Own) { StartMove(true); return; }
            if (_wasSelected && SelectedRoom is { } room)
            {
                // A room that was chosen already: its walls can be pulled, its floor moves all of it.
                bool Near(float a, float b) => MathF.Abs(a - b) < 0.13f;
                int x = Near(_press.At.X, room.X) ? -1 : Near(_press.At.X, room.East) ? 1 : 0, z = Near(_press.At.Z, room.Z) ? -1 : Near(_press.At.Z, room.North) ? 1 : 0;
                if (_press.Kind == HitKind.Wall && (x != 0 || z != 0))
                {
                    Begin(Act.Resize, true);
                    PullEdge(room, x, z, _press.At.Y, _pressX, _pressY);
                }
                else StartMove(true);
                return;
            }
            _act = Eye.Kind == CameraKind.Build ? Act.Pan : Act.None;
        }

        /// <summary>
        /// What is behind the thing that is being moved. For a door that is the closed wall: otherwise its own opening would
        /// be under the mouse, and the wall behind that would get the door.
        /// </summary>
        private Hit PickBehind(Vector3 way)
        {
            if (_newPart == null && SelectedPart == null) return default; // furniture and rooms look for themselves
            // The same in every picture of a move, until the camera turns: the whole building is only worked out when it changes.
            var now = (_start, _selected, _walls, _shownYaw, Floor, _peekKey);
            if (_behind == null || !now.Equals(_behindOf))
            {
                MapData closed = _start.Clone();
                closed.WallParts.RemoveAll(p => p.Id == _selected);
                (_behindOf, _behind, _behindNear) = (now, Floors.On(closed, Floor), Near(Shown.Blocks(closed, Layout.Blocks(closed), _walls, _shownYaw, Floor, _peek), Floor));
            }
            return Picker.Pick(_behind, _behindNear, Eye.Place, way, 0, Floor);
        }

        private (MapData, int, WallView, float, int, ulong) _behindOf;
        private MapData _behind;
        private List<Block> _behindNear;

        private void Move(EditorInput i)
        {
            if (_newItem != null || SelectedItem != null) { MoveItem(i); return; }
            // A room stays on the ground; doors follow the wall that the mouse points at.
            bool room = _newRoom != null || SelectedRoom != null;
            if (_inside)
            {
                Vector3 at = _hit.At;
                bool found = !room && _hit.Kind != HitKind.None || Picker.AtHeight(Eye.Place, _way, 0f, out at);
                if (found) _point = new Vector2(at.X, at.Z);
                if (found && _hit.Kind == HitKind.Wall && _hit.Normal.Y == 0f) (_sideKnown, _side) = (true, _hit.Normal.X + _hit.Normal.Z > 0f);
                else _sideKnown = false;
            }
            if (_point is not { } mouse) return;
            Map = _start.Clone();
            _why = null;
            _refused = null;

            if (room)
            {
                RoomData r = SelectedRoom;
                if (_newRoom != null) { r = Presets.Place(Map, _newRoom, 0f, 0f, Floor); _selected = r.Id; }
                _grip ??= new Vector2(r.MiddleX, r.MiddleZ) - (_byDrag && Picker.AtHeight(Eye.Place, Eye.Through(_pressX, _pressY), 0f, out Vector3 at) ? new Vector2(at.X, at.Z) : mouse);
                for (int n = 0; n < _turns % 4; n++) Layout.TurnRoom(Map, r);
                Vector2 middle = mouse + _grip.Value;
                if (_lock != 0 && _newRoom == null) middle = _lock == AxisX ? new Vector2(middle.X, r.MiddleZ) : new Vector2(r.MiddleX, middle.Y);
                else if (_lock != 0) middle = _lock == AxisX ? new Vector2(middle.X, _lockFrom.Z) : new Vector2(_lockFrom.X, middle.Y);
                Layout.PlaceRoom(Map, r, middle.X - r.Width / 2f, middle.Y - r.Depth / 2f, RoomSteps, _lock);
                CheckRoom(r);
                InLineWith(r);
            }
            else
            {
                WallPart part = _newPart != null ? new WallPart { Floor = Floor, Kind = _newPart.Value, Style = _newPart == WallKind.Window ? _windowStyle : _newPart == WallKind.Switch ? _switchStyle : _newPart == WallKind.Breaker ? _breakerStyle : null, Tint = _newPart == WallKind.Door ? _doorTint : null } : SelectedPart;
                _wallBack = 0;
                if (part == null) { Cancel(); return; }
                part.Floor = Floor;
                if (part.Kind == WallKind.Window && _windowLike is { } like)
                    (part.Width, part.Height, part.Sill, part.Roll, part.Back, part.Mirror, part.Curtain, part.CurtainOut) = (like.Width, like.Height, like.Sill, like.Roll, like.Back, like.Mirror, like.Curtain, like.CurtainOut);
                if (_newPart == WallKind.Closet && _like is { } same)
                    (part.Tint, part.InWall, part.InWallTint, part.InGround, part.InGroundTint) = (same.Tint, same.InWall, same.InWallTint, same.InGround, same.InGroundTint);
                if (_newPart == WallKind.Closet && _like is { } big) (part.InWallSize, part.InGroundSize) = (big.InWallSize, big.InGroundSize);
                if (part.Kind == WallKind.Switch) Lift(i, part);
                if (_lock == AxisZ) RaisePart(part);
                else if (_lock != 0) mouse = _lockPart.AlongZ ? new Vector2(_lockPart.X, mouse.Y) : new Vector2(mouse.X, _lockPart.Z);
                if (_newPart == WallKind.Door)
                {
                    // Which one it is depends on the wall, and where it fits on that depends on which one it is.
                    WallPart first = Layout.Nearest(Map, Floor, WallKind.Door, mouse.X, mouse.Y, 2.5f);
                    part.Style = first == null || LeadsOut(first) ? _frontStyle : _doorStyle;
                }
                float step = 0.25f;
                if (part.Kind == WallKind.Switch)
                {
                    step = _mode == PlaceMode.Snap ? 0.25f : 0.01f;
                    // It stays under the mouse where it was grabbed.
                    if (_byDrag && _mode != PlaceMode.Snap) mouse += part.AlongZ ? new Vector2(0f, part.Z - _press.At.Z) : new Vector2(part.X - _press.At.X, 0f);
                }
                WallPart to = Layout.Nearest(Map, Floor, part.Kind, mouse.X, mouse.Y, 2.5f, part.Style, part.Kind == WallKind.Window || _newPart == null && Layout.CanWiden(part.Kind) ? Layout.WidthOf(part) : 0f, step);
                if (_lock != 0) to = InSameWall(to);
                if (to == null)
                {
                    _why = "Point at a wall";
                    if (_newPart != null) _selected = 0;
                }
                else
                {
                    bool side = _lock != 0 ? _lockPart.Flip : _sideKnown ? _side : to.Flip;
                    (part.AlongZ, part.X, part.Z, part.Flip) = (to.AlongZ, to.X, to.Z, Layout.Hangs(part.Kind) ? side : part.Flip ^ _flip);
                    if (Layout.Hangs(part.Kind) && Layout.RoomOf(Map, part) == null) part.Flip = !part.Flip; // pointed at from outside
                    if (part.Kind == WallKind.Door) part.Mirror = !Doors.IsEven(part) && part.Mirror ^ _mirrored;
                    if (Layout.CanWiden(part.Kind)) part.Width = to.Width;
                    if (_newPart == WallKind.Open && MissingAt(to.AlongZ, to.Line, to.AlongZ ? mouse.Y : mouse.X) is { } gone)
                    {
                        (_wallBack, _selected, _refused) = (gone.Id, gone.Id, Picker.BoxOf(Map, gone));
                        Changed();
                        return;
                    }
                    if (Layout.Problem(Map, part) is { } problem) _why = $"{MapCheck.NameOf(part.Kind)} {problem}";
                    if (_newPart != null && _why == null) { part.Id = Map.TakeId(); Map.WallParts.Add(part); _selected = part.Id; }
                    else if (_newPart != null) (_refused, _selected) = (Picker.BoxOf(Map, part), 0);
                }
            }
            Changed();
        }

        /// <summary>A switch keeps its height wherever the mouse is, as a picture does; the wheel changes it.</summary>
        private void Lift(in EditorInput i, WallPart part)
        {
            if (_newPart != null) part.Sill = _like?.Sill ?? 0f;
            float was = Layout.HeightOfSwitch(part);
            if (_inside && i.Wheel != 0f && !Eye.Looking) _lift += MathF.Sign(i.Wheel) * (i.Ctrl || _mode == PlaceMode.Precise ? 0.01f : 0.05f);
            float high = Math.Clamp(was + _lift, Layout.LeastSwitch, Layout.MostSwitch);
            _lift = high - was;
            part.Sill = MathF.Abs(high - Layout.UsualSwitch) < 0.005f ? 0f : MathF.Round(high, 2);
        }

        private WallPart MissingAt(bool alongZ, float line, float at) =>
            Map.WallParts.FirstOrDefault(p => p.Kind == WallKind.Open && p.Floor == Floor && p.AlongZ == alongZ && MathF.Abs(p.Line - line) < 0.01f && MathF.Abs(p.At - at) <= Layout.WidthOf(p) / 2f);

        private void MoveItem(EditorInput i)
        {
            ItemData item = (_newItem ?? _start.Items.First(o => o.Id == _selected)).Clone();
            if (_inside && i.Wheel != 0f && !Eye.Looking)
            {
                float way = MathF.Sign(i.Wheel);
                if (_mode == PlaceMode.Free && _lock != 0) _lockRise += way * (i.Ctrl ? 0.01f : 0.05f);
                else if (_mode == PlaceMode.Free) (_lift, _lifted) = (_lift + way * (i.Ctrl ? 0.01f : 0.05f), true);
                else TurnHeld(way * (Stairs.Is(item) ? 90f : _mode == PlaceMode.Precise ? 1f : TurnStep));
            }
            item.Mirror ^= _mirrored;
            item.Floor = Floor;
            bool wide = IsWide(item);
            if (_newItem != null) item.Y = _aim == null ? Placing.RestHeight(_others, item, default, true) : SelectedItem?.Y ?? 0f;
            if (_inside)
            {
                // The line of sight goes through the place where it was grabbed; moved along with that it goes through its middle.
                if (_grab == null && Picker.AtHeight(Eye.Place, _way, item.Y, out Vector3 at)) _grab = at - new Vector3(item.X, item.Y - _lift, item.Z);
                if (wide) AimWide(item);
                else if (_grab is { } grab && Picker.AimFor(_start, _others, _near, Eye.Place - grab, _way, item, _mode == PlaceMode.Precise) is { } aim) _aim = aim;
                else if (Catalog.Get(item.Asset)?.Group == Catalog.OutsideGroup) AimWide(item);
            }
            if (_aim is not { } to)
            {
                if (_lock == 0) return;
                to = default;
            }

            Map = _start.Clone();
            _why = null;
            var riders = new List<ItemData>();
            ItemData was = _newItem ?? _start.Items.First(o => o.Id == _selected);
            if (_newItem != null)
            {
                riders = _newRiders.ConvertAll(r => r.Clone());
                var all = riders.Prepend(item).ToList();
                var numbers = all.ToDictionary(o => o.Id, _ => Map.TakeId());
                foreach (ItemData one in all) if (one.Hide != 0 && _start.Items.Exists(o => o.Id == one.Hide)) numbers.TryAdd(one.Hide, one.Hide); // a copied part stays in its place
                Hideout.Renumber(all, numbers);
                foreach (ItemData one in all) one.Id = numbers[one.Id];
                Map.Items.Add(item);
                Map.Items.AddRange(riders);
                _selected = item.Id;
            }
            else
            {
                item = SelectedItem;
                riders = With(Map.Items, item);
                item.Mirror ^= _mirrored;
            }
            item.Floor = Floor;
            foreach (ItemData rider in riders) rider.Floor = Floor;

            _hanging.Lift = _lift;
            if (_lock != 0) PutOnAxis(item);
            else if (wide)
            {
                // There is nothing to line up with out there: Shift is half metres.
                _hanging.Guides.Clear();
                if (_mode == PlaceMode.Snap) to = new Aim(MathF.Round(to.X / SnapGround) * SnapGround, MathF.Round(to.Z / SnapGround) * SnapGround);
                float angle = _hanging.Basis + _hanging.Turn;
                (item.X, item.Z, item.Angle) = (to.X, to.Z, Layout.Degrees(_mode == PlaceMode.Snap ? MathF.Round(angle / TurnStep) * TurnStep : angle));
                item.Y = Placing.RestHeight(_others, item, to);
            }
            else if (_mode == PlaceMode.Snap)
            {
                // In steps, also when it was turned by hand before.
                _hanging.Turn = Layout.Degrees(MathF.Round(_hanging.Turn / TurnStep) * TurnStep);
                if (_hanging.At.Kind == HoldKind.None) _hanging.Basis = Layout.Degrees(MathF.Round(_hanging.Basis / TurnStep) * TurnStep);
                Placing.Follow(Map, _others, item, to, _hanging);
            }
            else Placing.Rest(Map, _others, item, to, _hanging, _mode == PlaceMode.Precise);
            if (_lock == 0)
            {
                float rest = item.Y;
                // How it hung there says nothing about other furniture; back where it came from it is as it was.
                bool other = !_lifted && _lift != 0f && _hanging.Now.Kind == HoldKind.Shelf && _hanging.Now.Id != _liftOn;
                item.Y = Stairs.Is(item) || Hideout.Is(item) ? 0f : Math.Clamp(rest + (other ? 0f : _lift), 0f, Layout.Height - 0.1f);
                if (!other) _lift = item.Y - rest;
            }
            Placing.Carry(riders, was, item);
            if (_newItem != null && _newRiders.Count == 0 && Hideout.Is(item)) Hideout.TakeIn(Map.Items, item, null);
            else CrossSpots(_newItem != null ? null : _start.Items);
            _why = Surroundings.CantStand(Map, item);
            _doubt = Placing.Doubt(Map, _others, item);
            ItemsChanged();
        }

        // ── Rooms ───────────────────────────────────────────────────────────────

        private void CheckRoom(RoomData room)
        {
            foreach (RoomData tile in Shape.Tiles(Map, room))
            {
                if (Map.Rooms.FirstOrDefault(r => r != tile && Layout.Overlap(r, tile)) is { } other) _why = $"{other.Name} is in the way";
                else if (!Layout.OnPlot(tile)) _why = "This is outside the plot";
                else if (RoomEdges.Slit(Map, tile, out float slit) is { } near) _why = $"Only {slit * 100f:0} cm between this and {near.Name}: let them touch, or leave 20 cm";
            }
            if (_why == null && Map.Truck != null && TruckPlace.Of(Map).Problem(Map) != null) _why = "The truck is in the way";
        }

        private void DrawRoom(EditorInput i)
        {
            if (!_inside || !Picker.AtHeight(Eye.Place, _way, 0f, out Vector3 at)) return;
            Map = _start.Clone();
            (_selected, _why) = (0, null);
            Vector2 from = _grip.Value;
            // Not bigger than can be, seen from the corner where it began.
            Vector2 to = new(Math.Clamp(at.X, from.X - Layout.MaxRoom, from.X + Layout.MaxRoom), Math.Clamp(at.Z, from.Y - Layout.MaxRoom, from.Y + Layout.MaxRoom));
            var (x0, z0, x1, z1) = RoomEdges.Place(Map, null, Floor, new Area(MathF.Min(from.X, to.X), MathF.Min(from.Y, to.Y), MathF.Max(from.X, to.X), MathF.Max(from.Y, to.Y)), true, true, true, true, RoomSteps);
            RoomData like = Map.Rooms.LastOrDefault(r => r.Floor == Floor);
            _roomGuides.Clear();
            if (x1 - x0 >= Layout.MinRoom - 0.001f && z1 - z0 >= Layout.MinRoom - 0.001f)
            {
                var room = new RoomData
                {
                    Id = Map.TakeId(), Name = Presets.FreeName(Map, "Room"), Floor = Floor, X = x0, Z = z0, Width = MathF.Min(x1 - x0, Layout.MaxRoom), Depth = MathF.Min(z1 - z0, Layout.MaxRoom),
                    Wall = like?.Wall ?? "offwhite", Ground = like?.Ground ?? (Floor < 0 ? "concrete" : "wood")
                };
                Map.Rooms.Add(room);
                _selected = room.Id;
                CheckRoom(room);
                InLineWith(room);
            }
            Changed();
        }

        private void Resize(EditorInput i)
        {
            if (!_inside || !Picker.AtHeight(Eye.Place, _way, _planeY, out Vector3 at)) return;
            Map = _start.Clone();
            _why = null;
            if (SelectedRoom is not { } room) { Cancel(); return; }
            Vector2 grip = _grip ?? Vector2.Zero;
            Layout.ResizeRoom(Map, room, _edgeX, _edgeZ, at.X + grip.X, at.Z + grip.Y, RoomSteps);
            CheckRoom(room);
            InLineWith(room);
            Changed();
        }

        /// <summary>The mouse took these edges of a room; they stay as far from it as they were.</summary>
        private void PullEdge(RoomData room, int x, int z, float high, float mouseX, float mouseY)
        {
            (_edgeX, _edgeZ, _planeY) = (x, z, high);
            if (Picker.AtHeight(Eye.Place, Eye.Through(mouseX, mouseY), high, out Vector3 at)) _grip = new Vector2((x < 0 ? room.X : room.East) - at.X, (z < 0 ? room.Z : room.North) - at.Z);
        }

        /// <summary>With steps: shows with which other rooms it is in line.</summary>
        private void InLineWith(RoomData room)
        {
            if (_mode == PlaceMode.Snap && _why == null) RoomEdges.Guides(Map, Shape.Tiles(Map, room), _roomGuides);
            else _roomGuides.Clear();
        }

        /// <summary>Gives a room another size from its south-west corner, as if its east or north wall was pulled.</summary>
        /// <param name="wide">Null: as it is.</param>
        private void SizeRoom(RoomData room, float? wide, float? deep)
        {
            Begin(Act.Resize, true);
            Layout.ResizeRoom(Map, room, wide != null ? 1 : 0, deep != null ? 1 : 0, room.X + (wide ?? 0f), room.Z + (deep ?? 0f), RoomStep.Exact);
            CheckRoom(room);
            Confirm(false);
        }

        /// <summary>One step of 10 cm. Against another room that wall is pulled back at first: then it goes on until it comes loose, or is in the way.</summary>
        private void StepRoom(RoomData room, float wide, float deep)
        {
            var (w, d) = (room.Width, room.Depth);
            _messageTime = 0f;
            for (int n = 1; n <= 4; n++)
            {
                float toW = Round(w + wide * n * SizeStep), toD = Round(d + deep * n * SizeStep);
                if (n > 1 && (toW < Layout.MinRoom - 0.001f || toD < Layout.MinRoom - 0.001f || toW > Layout.MaxRoom + 0.001f || toD > Layout.MaxRoom + 0.001f)) return;
                int id = room.Id;
                SizeRoom(room, wide != 0f ? toW : null, deep != 0f ? toD : null);
                room = Map.Rooms.First(r => r.Id == id);
                if (_messageTime > 0f && _messageBad || MathF.Abs(room.Width - w) + MathF.Abs(room.Depth - d) > 0.005f) return;
            }

            static float Round(float value) => MathF.Round(value * 10f) / 10f;
        }
        private const float SizeStep = 0.1f;
    }
}
