using System;
using System.Linq;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// X, Y and Z while something is moved: it only goes west and east, south and north, or up and down, from where it was.
    /// For the player Z is up, as in Blender. In the map file and in Unity that is Y, so a lock on Z changes a thing's Y.
    /// The same key again lets it go free, another one changes the direction.
    /// </summary>
    public sealed partial class EditorSession
    {
        private const int AxisX = 1, AxisY = 2, AxisZ = 3;
        /// <summary>0: free.</summary>
        private int _lock;
        /// <summary>Where it was, and how it was turned then.</summary>
        private Vector3 _lockFrom;
        private float _lockAngle, _lockTurn;
        private WallPart _lockPart, _lockLast;
        /// <summary>How far the mouse was already when the lock began (not a number: still to be measured), how far it went, and what the wheel gave.</summary>
        private float _lockSlack, _lockWent, _lockRise;
        /// <summary>How the item hung on the mouse when it was taken.</summary>
        private float _heldLift, _heldTurn;
        private Hold _heldAt;

        private static Vector3 Along(int axis) => axis switch { AxisX => Vector3.UnitX, AxisZ => Vector3.UnitY, _ => Vector3.UnitZ };
        private static uint ColorOf(int axis) => axis switch { AxisX => Theme.AxisX, AxisZ => Theme.AxisZ, _ => Theme.AxisY };

        private void FreeAxis() => (_lock, _lockPart, _lockLast, _lockRise, _lockWent) = (0, null, null, 0f, 0f);

        private void LockAxis(int axis)
        {
            if (axis == _lock) { FreeAxis(); _carryAs = null; _spotAt = null; return; }
            WallPart part = null;
            (Vector3 from, float slack) = (Vector3.Zero, axis == AxisZ ? float.NaN : 0f);
            if (_act == Act.Carry)
            {
                if (axis == AxisZ) { Say("This stays on the ground: X or Y", true); return; }
                if (_carryTruck) { TruckPlace truck = TruckPlace.Of(_start); from = new Vector3(truck.X, 0f, truck.Z); }
                else { Shift shift = Shift.Of(_start); from = new Vector3(shift.X, 0f, shift.Z); }
            }
            else if (_act == Act.Spot)
            {
                if (axis == AxisZ) { Say("This stays on what is under it: X or Y", true); return; }
                from = _spotFrom;
            }
            else if (_act != Act.Move) return;
            else if (_newRoom != null || SelectedRoom != null)
            {
                if (axis == AxisZ) { Say("Rooms stay on the ground: X or Y", true); return; }
                if (SelectedRoom is not { } room) { Say("Point at the ground first", true); return; }
                from = new Vector3(room.MiddleX, 0f, room.MiddleZ);
            }
            else if (_newItem != null || SelectedItem != null)
            {
                if (SelectedItem is not { } now || _newItem != null && _aim == null) { Say("Point at a place first", true); return; }
                if (axis == AxisZ && (Stairs.Is(now) || Hideout.Is(now))) { Say("This stays on the floor: X or Y", true); return; }
                _lockTurn = _hanging.Basis + _hanging.Turn;
                if (_newItem != null)
                {
                    // It is held where it is now.
                    if (_lock == 0) (from, _lockAngle) = (new Vector3(now.X, now.Y, now.Z), now.Angle); else (from, _lockAngle) = (_lockFrom, now.Angle);
                    slack = float.NaN;
                }
                else
                {
                    ItemData was = _start.Items.Find(o => o.Id == _selected);
                    from = new Vector3(was.X, was.Y, was.Z);
                    _lockAngle = _lock != 0 ? now.Angle : _hanging.At == _heldAt ? was.Angle + _lockTurn - _heldTurn : was.Angle; // turned by hand it stays so, turned by a wall not
                }
            }
            else
            {
                part = (_newPart == null ? _start.WallParts.Find(p => p.Id == _selected) : _lockPart ?? SelectedPart)?.Clone();
                if (part == null || _wallBack != 0) { Say("Point at a wall first", true); return; }
                if (axis == AxisZ && part.Kind is not (WallKind.Window or WallKind.Switch)) { Say("This can't go up or down", true); return; }
                if (axis != AxisZ && axis == AxisX == part.AlongZ) { Say($"This stays in its wall: {(part.AlongZ ? "Y" : "X")} goes along it", true); return; }
                from = new Vector3(part.X, 1f, part.Z);
            }
            FreeAxis();
            (_lock, _lockFrom, _lockSlack, _lockPart, _carryAs, _spotAt) = (axis, from, slack, part, null, null);
        }

        /// <summary>How far the mouse is along the axis, seen from the place where the thing was.</summary>
        /// <param name="eye">Where the look comes from, for a thing that was grabbed beside its middle.</param>
        private float Went(Vector3 from, Vector3 eye)
        {
            if (!_inside) return _lockWent;
            Vector3 to = from - eye;
            float went;
            if (_lock == AxisZ)
            {
                // Only how high the mouse is in the picture counts. From high above that would be metres for a small move, so there it goes slower.
                float ahead = Vector3.Dot(_way, Eye.Ahead), slope = Vector3.Dot(_way, Eye.Up) / MathF.Max(ahead, 0.01f);
                went = (slope * MathF.Max(Vector3.Dot(to, Eye.Ahead), 0.1f) - Vector3.Dot(to, Eye.Up)) / MathF.Max(Eye.Up.Y - slope * Eye.Ahead.Y, 0.35f);
            }
            else
            {
                // The place on the axis that is nearest to the line of sight; looking along the axis itself says little, so there it goes slower.
                Vector3 axis = Along(_lock);
                float same = Vector3.Dot(axis, _way);
                went = (Vector3.Dot(axis, to) * -1f + same * Vector3.Dot(_way, to)) / MathF.Max(1f - same * same, 0.05f);
            }
            if (float.IsNaN(_lockSlack)) _lockSlack = went;
            return _lockWent = Math.Clamp(went - _lockSlack, -HowFar, HowFar);
        }

        private float InSteps(float at)
        {
            float step = _mode == PlaceMode.Snap ? 0.05f : 0.01f;
            return _mode == PlaceMode.Free && _lock != AxisZ ? at : MathF.Round(at / step) * step;
        }

        /// <summary>Puts the item on the line: it keeps its height, or its place when it goes up and down.</summary>
        private void PutOnAxis(ItemData item)
        {
            Vector3 from = _lockFrom;
            if (_lock != AxisZ && _newItem == null) from.Y = _byDrag || !IsWide(item) ? from.Y - _heldLift : 0f; // see how it is grabbed
            float went = Went(from, _lock == AxisZ || _grab is not { } grab ? Eye.Place : Eye.Place - grab);
            _hanging.Guides.Clear();
            (item.X, item.Z, item.Angle) = (_lockFrom.X, _lockFrom.Z, Layout.Degrees(_lockAngle + _hanging.Basis + _hanging.Turn - _lockTurn));
            if (Stairs.Is(item)) Stairs.Straighten(item);
            if (_lock == AxisX) item.X = InSteps(item.X + went);
            else if (_lock == AxisY) item.Z = InSteps(item.Z + went);
            if (_lock != AxisZ && _mode != PlaceMode.Precise && !InOpening.MayBeAnywhere(item) && Layout.RoomAt(Map, item) is { } room)
            {
                // Up to the wall, as without the lock, but never aside.
                var (x, z) = (item.X, item.Z);
                Placing.KeepIn(Map, item, room);
                if (_lock == AxisX) item.Z = z; else item.X = x;
            }
            if (Stairs.Is(item) || Hideout.Is(item)) { item.Y = 0f; return; }
            float high = _lockFrom.Y + _lockRise + (_lock == AxisZ ? went : 0f);
            item.Y = Math.Clamp(_lock == AxisZ ? InSteps(high) : high, 0f, Layout.Height - 0.1f);
        }

        /// <summary>Up and down: a window or a switch in its wall.</summary>
        private void RaisePart(WallPart part)
        {
            float went = Went(_lockFrom, Eye.Place);
            if (part.Kind == WallKind.Switch)
            {
                float high = Math.Clamp(InSteps(Layout.HeightOfSwitch(part) + went), Layout.LeastSwitch, Layout.MostSwitch);
                part.Sill = MathF.Abs(high - Layout.UsualSwitch) < 0.005f ? 0f : high;
            }
            else if (Windows.SizeOf(part) is var size) Windows.Resize(part, size with { Sill = InSteps(size.Sill + went) });
        }

        /// <summary>The nearest place in the wall where it was; never in one around the corner.</summary>
        private WallPart InSameWall(WallPart to)
        {
            if (_lock == AxisZ) return _lockPart;
            if (to != null && to.AlongZ == _lockPart.AlongZ && MathF.Abs(to.Line - _lockPart.Line) < 0.01f) _lockLast = to;
            return _lockLast ?? _lockPart;
        }

        /// <summary>A line through the thing in the colour of the axis.</summary>
        private void AxisGuide(DrawList d)
        {
            if (_lock == 0) return;
            Vector3 at = _lockFrom;
            if (_act == Act.Carry && !_carryTruck) (at.X, at.Z) = (at.X + Shift.Middle, at.Z + Shift.Middle);
            if (_lock == AxisZ) Eye.Line(d, new Vector3(at.X, 0f, at.Z), new Vector3(at.X, Layout.Height, at.Z), 2, Theme.AxisZ);
            else Eye.Line(d, at + new Vector3(0f, 0.02f, 0f) - Along(_lock) * HowFar, at + new Vector3(0f, 0.02f, 0f) + Along(_lock) * HowFar, 2, ColorOf(_lock));
        }

        private string AxisHint() => _lock switch
        {
            0 => null,
            AxisX => _byDrag ? "Only west and east   X: free again   Let go to put it down" : "Only west and east   X: free again   Click: put it down",
            AxisZ => _byDrag ? "Only up and down   Z: free again   Let go to put it down" : "Only up and down   Z: free again   Click: put it down",
            _ => _byDrag ? "Only south and north   Y: free again   Let go to put it down" : "Only south and north   Y: free again   Click: put it down"
        };
    }
}
