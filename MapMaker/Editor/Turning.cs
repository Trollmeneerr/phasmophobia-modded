using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// Turning: with R, or by pulling the ring around the chosen thing. Around it is a ring with marks, a line that shows its
    /// front, and how many degrees it is. A number can be typed, as in Blender: R, 90, Enter.
    /// </summary>
    public sealed partial class EditorSession
    {
        private const float TurnStep = 15f, Slowly = 0.2f, RingPixels = 58f, RingNear = 8f;
        private const int RingParts = 72; // one for every 5 degrees
        private static readonly Vector3[] Circle = Enumerable.Range(0, RingParts).Select(n => MathF.SinCos(n * 2f * MathF.PI / RingParts) is var (s, c) ? new Vector3(s, 0f, c) : default).ToArray();

        /// <summary>How far the mouse or the wheel turned it since the start, and what of that is really done.</summary>
        private float _turned, _turnBy, _lastAngle = float.NaN;
        private bool _wheeled, _onGround;
        private float _shutFrom;
        /// <summary>What is typed instead; empty: the mouse turns.</summary>
        private string _turnTyped = "";
        /// <summary>What it turns around, how wide the ring has to be for it, and the way its front looked.</summary>
        private Vector3 _turnAt;
        private float _turnWide, _turnFront;
        private bool _ringUnder;
        private string _turnText = "", _turnTextOf;
        private (float by, float front) _turnTextFor = (float.NaN, 0f);

        /// <summary>Numbers are typed without a text field.</summary>
        public bool TakesNumbers => _act == Act.Turn;

        private void StartTurn()
        {
            if (_tag >= 0) { BeginTurn(false); return; }
            if (HoldsGround) { ChangeGround(TruckChosen, 0f, 0f, 1); return; }
            if (_piece != null) TakePiece();
            if (_selected == 0) { Say("Click something first; then R turns it", true); return; }
            if (IsLocked()) return;
            if (SelectedPart is { } part)
            {
                if (part.Kind == WallKind.Window) { RotateWindow(part); return; }
                if (part.Kind is WallKind.Passage or WallKind.Closet or WallKind.Open) { Say("This has no other side"); return; }
                part.Flip = !part.Flip;
                if (Layout.Problem(Map, part) is { } problem) { part.Flip = !part.Flip; Say($"{MapCheck.NameOf(part.Kind)} {problem.Split(':')[0]}", true); return; }
                Done();
                return;
            }
            BeginTurn(false);
        }

        private void BeginTurn(bool byDrag)
        {
            Begin(Act.Turn, byDrag);
            (_turned, _turnBy, _lastAngle, _wheeled, _turnTyped, _onGround) = (0f, 0f, float.NaN, false, "", Eye.Pitch > 12f);
            if (_tag < 0 && SelectedItem is { } item) Hold(item);
            if (TurnsShut != null) Say("This is how it stands when the game blocks it");
            _shutFrom = TurnsShut?.Turned ?? 0f;
            FindRing();
            if (HoldsGround) StartGroundTurn();
        }

        /// <summary>The place and size of the ring for what is chosen.</summary>
        private bool FindRing()
        {
            if (_tag >= 0 && _tag < Spots().Count)
            {
                CursedSpot spot = Spots()[_tag];
                (_turnAt, _turnWide, _turnFront) = (PlaceOf(spot, _tag), 0.3f, spot.Angle);
                return true;
            }
            if (HoldsGround) { FindGroundRing(); return true; }
            if (TurnsShut is { } shut)
            {
                var (sw, _, sd) = Layout.SizeOf(shut);
                (_turnAt, _turnWide, _turnFront) = (new Vector3(shut.X, shut.Y + 0.02f, shut.Z), MathF.Sqrt(sw * sw + sd * sd) * 0.54f + 0.05f, Placing.LooksTo(shut) + (_act == Act.Turn ? _shutFrom : shut.Turned));
                return true;
            }
            if (SelectedItem is { } item)
            {
                Vector2 middle = _also.Count == 0 ? new Vector2(item.X, item.Z) : MiddleOf(Map.Items);
                (float wide, float low) = (0f, item.Y);
                foreach (ItemData o in Map.Items)
                {
                    if (o.Id != item.Id && !_also.Contains(o.Id)) continue;
                    var (w, _, d) = Layout.SizeOf(o);
                    wide = MathF.Max(wide, Vector2.Distance(middle, new Vector2(o.X, o.Z)) + MathF.Sqrt(w * w + d * d) / 2f);
                    low = MathF.Min(low, o.Y);
                }
                (_turnAt, _turnWide, _turnFront) = (new Vector3(middle.X, low + 0.02f, middle.Y), wide * 1.08f + 0.05f, Placing.LooksTo(item));
                return true;
            }
            if (SelectedRoom is not { } room) return false;
            (_turnAt, _turnWide, _turnFront) = (new Vector3(room.MiddleX, HandleY, room.MiddleZ), MathF.Min(room.Width, room.Depth) * 0.35f, 0f);
            return true;
        }

        /// <summary>The middle of all chosen things together.</summary>
        private Vector2 MiddleOf(List<ItemData> items)
        {
            float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            foreach (ItemData o in items)
            {
                if (o.Id != _selectedId && !_also.Contains(o.Id)) continue;
                var (w, d) = Layout.Footprint(o);
                (x0, x1, z0, z1) = (MathF.Min(x0, o.X - w / 2f), MathF.Max(x1, o.X + w / 2f), MathF.Min(z0, o.Z - d / 2f), MathF.Max(z1, o.Z + d / 2f));
            }
            return new Vector2((x0 + x1) / 2f, (z0 + z1) / 2f);
        }

        /// <summary>Never too small to grab, and never bigger than the picture.</summary>
        private float RingWide()
        {
            float pixel = MathF.Max(0.1f, Vector3.Dot(_turnAt - Eye.Place, Eye.Ahead)) * 2f * MathF.Tan(Cameras.Fov * MathF.PI / 360f) / Eye.ViewH;
            return Math.Clamp(_turnWide, RingPixels * pixel, MathF.Max(RingPixels, Eye.ViewH * 0.42f) * pixel);
        }

        /// <summary>The ring can be pulled when a thing is chosen and nothing else is going on. The outline of a hiding spot has blocks there; R turns it.</summary>
        private bool RingShown => _act == Act.None && _tool == Tool.Select && !Walking && !Eye.Looking && _tag < 0 && _ownLamp == 0 && ActiveSlot < 0 && (SelectedItem is { Locked: false } item && (!Hideout.Is(item) || TurnsShut != null) || HoldsGround);

        private bool OnRing(in EditorInput i)
        {
            // Where the ring goes behind the thing itself, the thing is what one points at.
            if (!_inside || !RingShown || _hit.Kind == HitKind.Item && _hit.Id == _selectedId || TruckChosen && _truckUnder || i.Ctrl || i.Shift || !FindRing()) return false;
            float wide = RingWide(), near = RingNear, x1 = 0f, y1 = 0f;
            // Over another thing only the knob counts, or that thing couldn't be clicked.
            if (_hit.Kind == HitKind.Item) return Eye.OnScreen(_turnAt + Toward(_turnFront) * wide, out float kx, out float ky) && MathF.Abs(kx - i.X) < near && MathF.Abs(ky - i.Y) < near;
            bool had = false;
            for (int n = 0; n <= RingParts; n += 2)
            {
                bool has = Eye.OnScreen(_turnAt + Circle[n % RingParts] * wide, out float x, out float y);
                if (has && had)
                {
                    float dx = x - x1, dy = y - y1, along = Math.Clamp(((i.X - x1) * dx + (i.Y - y1) * dy) / MathF.Max(0.01f, dx * dx + dy * dy), 0f, 1f);
                    if (MathF.Abs(x1 + dx * along - i.X) + MathF.Abs(y1 + dy * along - i.Y) < near) return true;
                }
                (x1, y1, had) = (x, y, has);
            }
            return false;
        }

        /// <returns>True when the key was for the number, or means nothing while turning.</returns>
        private bool TurnKeys(in EditorInput i)
        {
            if (!string.IsNullOrEmpty(i.Typed))
                foreach (char c in i.Typed)
                {
                    if (c == '-') _turnTyped = _turnTyped.StartsWith('-') ? _turnTyped[1..] : "-" + _turnTyped;
                    else if (_turnTyped.Length < 7 && (c is >= '0' and <= '9' || c is '.' or ',' && !_turnTyped.Contains('.'))) _turnTyped += c == ',' ? '.' : c;
                }
            if (i.Backspace && _turnTyped.Length > 0) _turnTyped = _turnTyped[..^1];
            return i.View != 0 || i.Other != 0;
        }

        private void Turn(EditorInput i)
        {
            if (i.Wheel != 0f && !Eye.Looking)
            {
                _turned += MathF.Sign(i.Wheel) * (HoldsGround ? 90f : _mode == PlaceMode.Precise ? 1f : SelectedRoom != null && _tag < 0 ? 90f : TurnStep);
                _wheeled = true;
            }
            if (MouseAngle(i) is { } angle)
            {
                if (!float.IsNaN(_lastAngle)) _turned += MathF.IEEERemainder(angle - _lastAngle, 360f) * (_mode == PlaceMode.Precise ? Slowly : 1f);
                _lastAngle = angle;
            }
            else _lastAngle = float.NaN;
            if (HoldsGround) { TurnGround(); return; }

            Map = _start.Clone();
            _why = null;
            bool typed = float.TryParse(_turnTyped, NumberStyles.Float, CultureInfo.InvariantCulture, out float number), snap = _mode == PlaceMode.Snap && !typed;
            float by = typed ? MathF.IEEERemainder(number, 720f) : MathF.Round(_turned);
            if (snap && !_wheeled && MathF.Abs(_turned) < 4f) by = 0f;
            if (_tag >= 0)
            {
                if (snap && by != 0f) by = MathF.Round((_turnFront + _turned) / TurnStep) * TurnStep - _turnFront;
                float mouse = _turned;
                (_turnBy, _turned) = (by, by);
                TurnSpot(true);
                _turned = mouse;
                return;
            }
            if (TurnsShut is { } shut)
            {
                // Only its blocked version, around its own middle.
                float base0 = shut.Angle + shut.Turned;
                if (snap && by != 0f) by = MathF.Round((base0 + _turned) / TurnStep) * TurnStep - base0;
                _turnBy = by;
                shut.Turned = Hideout.Turn(shut.Turned + by);
                _doubt = null;
                ItemsChanged();
                return;
            }
            if (SelectedItem is { } item)
            {
                ItemData was = _start.Items.First(o => o.Id == item.Id);
                List<ItemData> along = With(Map.Items, item);
                bool stairs = Stairs.Is(item) || along.Exists(Stairs.Is);
                float step = stairs ? 90f : TurnStep;
                if (stairs) by = MathF.Round(by / 90f) * 90f;
                else if (snap && by != 0f) by = _also.Count > 0 ? MathF.Round(_turned / step) * step : MathF.Round((was.Angle + _turned) / step) * step - was.Angle;
                _turnBy = by;
                if (_also.Count > 0) TurnAll(along, item, MiddleOf(_start.Items), by);
                else
                {
                    item.Angle = by == 0f ? was.Angle : Layout.Degrees(was.Angle + by);
                    // Not into the wall it stands against, or over the edge.
                    RoomData around = Layout.RoomAt(Map, item);
                    if (_mode == PlaceMode.Precise || by == 0f) { }
                    else if (Placing.WallOf(Map, _hanging.At, item) is { } wall) { Placing.Flush(item, wall, wall.Along(item.X, item.Z)); }
                    else if (_hanging.At.Kind != HoldKind.Shelf && around != null && !Placing.IsFlat(item)) Placing.KeepIn(Map, item, around);
                    Placing.Carry(along, was, item);
                }
                _doubt = Placing.Doubt(Map, _others, item);
                ItemsChanged();
                return;
            }
            if (SelectedRoom is not { } room) { Cancel(); return; }
            int quarters = ((int)MathF.Round(by / 90f) % 4 + 4) % 4;
            _turnBy = MathF.Round(by / 90f) * 90f;
            for (int n = 0; n < quarters; n++) Layout.TurnRoom(Map, room);
            CheckRoom(room);
            Changed();
        }

        /// <summary>Where the mouse is around the thing, like the hand of a clock that lies on the ground. Null when it's too close to the middle to say.</summary>
        private float? MouseAngle(in EditorInput i)
        {
            if (!_inside || Eye.Looking || !Eye.OnScreen(_turnAt, out float x, out float y) || MathF.Abs(i.X - x) + MathF.Abs(i.Y - y) < 14f) return null;
            if (!_onGround) return MathF.Atan2(i.X - x, y - i.Y) * 180f / MathF.PI;
            return Picker.AtHeight(Eye.Place, Eye.Through(i.X, i.Y), _turnAt.Y, out Vector3 at) ? MathF.Atan2(at.X - _turnAt.X, at.Z - _turnAt.Z) * 180f / MathF.PI : null;
        }

        /// <summary>Turns things together around a place, as if they stood on a disc.</summary>
        private static void TurnAll(List<ItemData> along, ItemData first, Vector2 middle, float by)
        {
            if (by == 0f) return;
            var before = new ItemData { X = middle.X, Z = middle.Y };
            var after = new ItemData { X = middle.X, Z = middle.Y, Angle = by };
            along.Add(first);
            Placing.Carry(along, before, after);
            along.Remove(first);
        }

        // ── What is seen of it ──────────────────────────────────────────────────

        private void TurnRing(DrawList d, in EditorInput i)
        {
            bool turns = _act == Act.Turn;
            if (!turns && (!RingShown || !FindRing())) return;
            float wide = RingWide();
            uint color = turns || _ringUnder ? Theme.Ice : Theme.Fade(Theme.Ice, 0x70);
            for (int n = 0; n < RingParts; n++) Eye.Line(d, _turnAt + Circle[n] * wide, _turnAt + Circle[(n + 1) % RingParts] * wide, turns || _ringUnder ? 3 : 2, color);
            float front = _turnFront + (turns ? _turnBy : 0f);
            Vector3 to = Toward(front);
            if (!turns)
            {
                // A knob where its front is, to see that it can be pulled.
                if (Eye.OnScreen(_turnAt + to * wide, out float kx, out float ky)) d.Fill(kx - 6f, ky - 6f, 12f, 12f, _ringUnder ? Theme.White : Theme.Ice, 6);
                return;
            }
            for (int n = 0; n < RingParts; n += 3)
                Eye.Line(d, _turnAt + Circle[n] * wide, _turnAt + Circle[n] * wide * (n % 18 == 0 ? 0.82f : n % 9 == 0 ? 0.88f : 0.94f), n % 9 == 0 ? 2 : 1, color);
            Eye.Line(d, _turnAt, _turnAt + Toward(_turnFront) * wide, 1, 0xFFFFFF90);
            Eye.Line(d, _turnAt, _turnAt + to * wide * 1.12f, 3, Theme.White);
            if (_turnTextFor != (_turnBy, front) || !ReferenceEquals(_turnTextOf, _turnTyped))
            {
                (_turnTextFor, _turnTextOf) = ((_turnBy, front), _turnTyped);
                string way = _turnBy.ToString("+0.#;-0.#;0", CultureInfo.InvariantCulture) + "°";
                _turnText = _turnTyped != "" ? _turnTyped + "°   (Enter)" : _tag < 0 && SelectedItem is { } item && _also.Count == 0 && TurnsShut == null ? $"{way}   now {item.Angle.ToString("0.#", CultureInfo.InvariantCulture)}°" : way;
            }
            MouseLabel(d, i, _turnText, Theme.Text, 0f);
        }

        private static Vector3 Toward(float angle) { var (s, c) = MathF.SinCos(angle * MathF.PI / 180f); return new Vector3(s, 0f, c); }

        /// <summary>A few words beside the mouse, inside the picture.</summary>
        private void MouseLabel(DrawList d, in EditorInput i, string text, uint color, float down)
        {
            if (!_inside) return;
            float w = Ui.Wide(text, 13, true) + 18f, x = MathF.Min(i.X + 20f, Eye.ViewX + Eye.ViewW - w - 4f), y = Math.Clamp(i.Y + 18f + down, Eye.ViewY + 4f, Eye.ViewY + Eye.ViewH - 28f);
            d.Fill(x, y, w, 24f, Theme.Fade(Theme.Glass, 0xE8), 5);
            d.Text(x, y, w, 24f, text, 13, color, Align.Middle, true);
        }

        private string _speedText = "";
        private float _speedOf;

        /// <summary>Which way of placing is on, or how fast the camera flies.</summary>
        private void ModeLabel(DrawList d, in EditorInput i)
        {
            if (Eye.Flying)
            {
                if (_speedOf != Eye.Speed) (_speedOf, _speedText) = (Eye.Speed, Eye.Speed.ToString("0.#", CultureInfo.InvariantCulture) + " m/s");
                MouseLabel(d, i, _speedText, Theme.Text, 0f);
            }
            else if (_mode != PlaceMode.Free && _act is Act.Move or Act.Turn or Act.Spot or Act.Widen or Act.Carry or Act.NewRoom or Act.Resize) MouseLabel(d, i, _mode == PlaceMode.Snap ? "Snap" : "Precise", Accent, _act == Act.Turn ? 28f : 0f);
        }
    }
}
