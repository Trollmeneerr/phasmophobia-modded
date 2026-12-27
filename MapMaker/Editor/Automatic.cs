using System;
using System.Linq;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// The light switch and ceiling lamps a room gets by itself. They aren't in the map, so they have a number below zero
    /// here. As soon as one is taken hold of it becomes a real one in the same place, that can do all that others can.
    /// </summary>
    public sealed partial class EditorSession
    {
        private const int PerRoom = 100, SwitchNumber = 99;
        /// <summary>The automatic ceiling lamp that was clicked, or 0. Its room is what is selected.</summary>
        private int _ownLamp;

        private static int NumberOf(in Thing t) => -(t.Id * PerRoom + (t.N < 0 ? SwitchNumber : t.N));
        /// <returns>The room, and the number of the thing in it as in <see cref="Thing.N"/>.</returns>
        public static (int room, int n) OwnOf(int number) => (-number / PerRoom, -number % PerRoom is var n && n == SwitchNumber ? -1 : n);

        private static bool IsOwn(in Thing t) => t.N != 0;

        private static Picker.Box BoxOf(in Thing t)
        {
            if (t.Kind == ThingKind.Lamp) return new Picker.Box(new Vector3(t.X, Layout.Height - 0.35f, t.Z), new Vector3(0.45f, 0.35f, 0.45f), 0f);
            bool alongZ = MathF.Abs(MathF.Sin(t.Turn * MathF.PI / 180f)) < 0.5f; // its plate looks east or west
            return new Picker.Box(new Vector3(t.X, Shown.SwitchHeight - 0.11f, t.Z), alongZ ? new Vector3(0.08f, 0.22f, 0.16f) : new Vector3(0.16f, 0.22f, 0.08f), 0f);
        }

        /// <summary>Whether one of them is in front of what is under the mouse. Without a ceiling the lamps are only dots, of the chosen room.</summary>
        private Hit OverOwn(Hit hit, EditorInput i)
        {
            foreach (Thing t in _nearThings)
            {
                if (!IsOwn(t)) continue;
                if (t.Kind == ThingKind.Lamp && !ShowsLamps)
                {
                    if (t.Id != _selected || !Eye.OnScreen(new Vector3(t.X, t.Y, t.Z), out float x, out float y) || MathF.Max(MathF.Abs(x - i.X), MathF.Abs(y - i.Y)) > 13f) continue;
                    return new Hit(HitKind.Own, NumberOf(t), new Vector3(t.X, t.Y, t.Z), Vector3.UnitY, 0.1f);
                }
                if (Picker.Through(BoxOf(t), Eye.Place, _way, out float away, out Vector3 normal) && away < hit.Away + 0.02f) hit = new Hit(HitKind.Own, NumberOf(t), Eye.Place + _way * away, normal, away);
            }
            return hit;
        }

        private bool FindOwn(int number, out Thing thing)
        {
            foreach (Thing t in _nearThings) if (IsOwn(t) && NumberOf(t) == number) { thing = t; return true; }
            thing = default;
            return false;
        }

        /// <summary>One of them was clicked. A switch becomes a real one at once, as nothing changes by that; a lamp only when it is moved.</summary>
        private void PickOwn(int number)
        {
            var (id, n) = OwnOf(number);
            if (Map.Rooms.FirstOrDefault(r => r.Id == id) is not { } room) return;
            if (n < 0) { TakeSwitch(room); return; }
            _selected = room.Id;
            (_ownLamp, _roomLamps, _roomFill, _lampPictures) = (number, true, false, true);
        }

        private bool TakeSwitch(RoomData room)
        {
            _selected = room.Id;
            if (Map.WallParts.Count >= MapFile.MaxWallParts) { Say("This map is full", true); return false; }
            WallSpot spot = Layout.Switch(Map, room);
            bool alongZ = spot.Facing is 1 or 3, flip = spot.Facing is 0 or 1;
            var part = new WallPart { Floor = room.Floor, Kind = WallKind.Switch, AlongZ = alongZ, Flip = flip };
            (part.Line, part.At) = alongZ ? (flip ? room.X : room.East, spot.Z) : (flip ? room.Z : room.North, spot.X);
            if (Layout.Problem(Map, part) != null || Layout.RoomOf(Map, part) != room) { Say("There is no place on the walls to hang it by hand", true); return false; }
            part.Id = Map.TakeId();
            Map.WallParts.Add(part);
            room.NoSwitch = true;
            _selected = part.Id;
            Changed();
            return true;
        }

        /// <summary>The automatic lamp that was clicked is about to be moved, copied or removed: from now on the lamps of its room are furniture.</summary>
        private bool TakeLamp()
        {
            if (_ownLamp == 0) return true;
            var (id, n) = OwnOf(_ownLamp);
            _ownLamp = 0;
            return Map.Rooms.FirstOrDefault(r => r.Id == id) is { } room && LampsToFurniture(room, n);
        }

        /// <summary>Dots for the lamps of the chosen room, as they can't be seen without its ceiling.</summary>
        private void OwnLamps(DrawList d)
        {
            if (ShowsLamps || _act != Act.None || _tool != Tool.Select || SelectedRoom == null) return;
            foreach (Thing t in _nearThings)
                if (t.Kind == ThingKind.Lamp && t.Id == _selected && Eye.OnScreen(new Vector3(t.X, t.Y, t.Z), out float x, out float y))
                {
                    int number = NumberOf(t);
                    d.Fill(x - 9f, y - 9f, 18f, 18f, Theme.Glass);
                    d.Fill(x - 7f, y - 7f, 14f, 14f, number == _ownLamp ? Accent : number == HoverId ? Theme.White : 0xFFE9A8FFu);
                }
        }
    }
}
