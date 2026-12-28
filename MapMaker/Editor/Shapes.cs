using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>Rooms of more than one rectangle, how wide passages and missing walls are, and mirroring.</summary>
    public sealed partial class EditorSession
    {
        private const float TagWide = 74f, TagHigh = 20f;
        /// <summary>The room that a newly drawn rectangle becomes a part of, or 0.</summary>
        private int _drawFor;
        /// <summary>The missing wall under the mouse while the tool "No wall" is used: a click puts the wall back.</summary>
        private int _wallBack;
        /// <summary>What hangs on the mouse has left and right swapped since it was taken.</summary>
        private bool _mirrored;

        // ── After every change ──────────────────────────────────────────────────

        /// <summary>Makes the map right again where a change to one thing left another without its place.</summary>
        /// <param name="before">The map before the change, or null when it was just opened.</param>
        /// <returns>What to tell about it, or null.</returns>
        private static string PutRight(MapData map, MapData before)
        {
            Shape.ShareLooks(map, before);
            foreach (ItemData item in map.Items) if (Stairs.Is(item)) Stairs.Straighten(item);
            Wiring.Clean(map);
            Hideout.Tidy(map);
            int apart = Shape.Tidy(map), gone = Layout.Mend(map);
            string rooms = apart > 0 ? "A part that doesn't touch its room any more is a room of its own now" : null;
            string walls = gone > 0 ? $"{gone} passage(s) or missing wall(s) had no wall between two rooms any more and are gone" : null;
            return rooms != null && walls != null ? rooms + ". " + walls : rooms ?? walls;
        }

        // ── Rooms of several parts ──────────────────────────────────────────────

        /// <summary>Makes one room of the chosen one and another, or takes them apart again.</summary>
        private void Combine(RoomData other)
        {
            if (SelectedRoom is not { } room || other == null) { Say("Click a room", true); return; }
            if (other == room) { Say("Click another room, that touches this one", true); return; }
            if (Shape.Together(room, other))
            {
                Shape.Split(Map, other);
                Done();
                Say("They are two rooms again");
                return;
            }
            if (Shape.CantJoin(Map, room, other) is { } why) { Say(why, true); return; }
            string name = other.Name;
            Shape.Join(Map, room, other);
            Done();
            Say($"\"{name}\" is a part of \"{room.Name}\" now");
        }

        private void SplitOff(RoomData room)
        {
            Shape.Split(Map, room);
            Done();
            Say($"\"{SelectedRoom?.Name}\" is a room of its own now");
        }

        /// <summary>The next rectangle that is drawn belongs to the chosen room.</summary>
        private void AddPart(RoomData room)
        {
            int id = Shape.KeyOf(room);
            SetTool(Tool.Room);
            _drawFor = id;
        }

        /// <summary>A rectangle was drawn as a part of a room.</summary>
        /// <param name="another">Ctrl was held: the next one belongs to the same room.</param>
        private void JoinDrawn(bool another)
        {
            if (_drawFor == 0) return;
            RoomData main = Map.Rooms.FirstOrDefault(r => r.Id == _drawFor), drawn = SelectedRoom;
            if (!another) (_drawFor, _tool) = (0, Tool.Select);
            if (main == null || drawn == null || drawn == main) return;
            if (Shape.CantJoin(Map, main, drawn) == null) Shape.Join(Map, main, drawn);
            else Say($"It doesn't touch \"{main.Name}\" over at least {Shape.LeastShared:0.#} m, so it is a room of its own", true);
        }

        // ── Passages and missing walls ──────────────────────────────────────────

        private static Vector3 EndOf(WallPart part, int end)
        {
            float at = part.At + end * Layout.WidthOf(part) / 2f;
            return part.AlongZ ? new Vector3(part.Line, HandleY, at) : new Vector3(at, HandleY, part.Line);
        }

        /// <summary>Their names on the floor: without them nobody would see that there is something to click.</summary>
        private void OpenTags(DrawList d)
        {
            if (_tool == Tool.Join && SelectedRoom == null) _tool = Tool.Select; // it was removed
            if (_act is not (Act.None or Act.Press) || _tool is not (Tool.Select or Tool.Wall)) return;
            foreach (WallPart part in Here.WallParts)
            {
                if (!Layout.CanWiden(part.Kind)) continue;
                bool on = part.Id == _selected, over = part.Id == HoverId;
                uint color = on ? Accent : over ? 0xFFFFFFFFu : Theme.Fade(Theme.BlueText, 0xC0);
                Eye.Line(d, EndOf(part, -1), EndOf(part, 1), on ? 4 : 3, color);
                if (!Eye.OnScreen(EndOf(part, 0), out float x, out float y)) continue;
                d.Fill(x - TagWide / 2f, y - TagHigh / 2f, TagWide, TagHigh, on || over ? Theme.Fade(Theme.Glass, 0xF0) : Theme.Fade(Theme.Glass, 0xB0));
                d.Text(x - TagWide / 2f, y - TagHigh / 2f, TagWide, TagHigh, part.Kind == WallKind.Open ? "No wall" : "Passage", 13, color, Align.Middle, on);
                if (on) foreach (int end in Ends) if (Eye.OnScreen(EndOf(part, end), out x, out y)) { d.Fill(x - 8f, y - 8f, 16f, 16f, Theme.Page); d.Fill(x - 6f, y - 6f, 12f, 12f, color); }
            }
        }
        private static readonly int[] Ends = { -1, 1 };

        /// <summary>A name on the floor can be clicked, whatever is behind it.</summary>
        private Hit OverTags(Hit hit, EditorInput i)
        {
            foreach (WallPart part in Here.WallParts)
                if (Layout.CanWiden(part.Kind) && Eye.OnScreen(EndOf(part, 0), out float x, out float y) && MathF.Abs(x - i.X) < TagWide / 2f && MathF.Abs(y - i.Y) < TagHigh / 2f)
                    return new Hit(HitKind.Part, part.Id, EndOf(part, 0), Vector3.UnitY, 0.1f);
            return hit;
        }

        /// <summary>One of the blocks at both ends was clicked.</summary>
        private bool TakeEnd(EditorInput i)
        {
            if (SelectedPart is not { } part || !Layout.CanWiden(part.Kind)) return false;
            foreach (int end in Ends)
                if (Eye.OnScreen(EndOf(part, end), out float x, out float y) && MathF.Abs(x - i.X) < 12f && MathF.Abs(y - i.Y) < 12f)
                {
                    Begin(Act.Widen, true);
                    _edgeX = end;
                    return true;
                }
            return false;
        }

        /// <summary>One end follows the mouse, the other one stays.</summary>
        private void Widen(EditorInput i)
        {
            if (!_inside || !Picker.AtHeight(Eye.Place, _way, HandleY, out Vector3 to)) return;
            Map = _start.Clone();
            _why = null;
            if (SelectedPart is not { } part) { Cancel(); return; }
            if (Layout.SharedAt(Map, part.Floor, part.AlongZ, part.Line, part.At) is not var (from, last)) return;
            float stays = part.At - _edgeX * Layout.WidthOf(part) / 2f, at = part.AlongZ ? to.Z : to.X;
            if (!i.Alt) at = MathF.Round(at * 10f) / 10f;
            at = Math.Clamp(_edgeX > 0 ? MathF.Max(at, stays + Layout.LeastWide) : MathF.Min(at, stays - Layout.LeastWide), from, last);
            Layout.Fit(Map, part, MathF.Abs(at - stays), (at + stays) / 2f);
            if (Layout.Problem(Map, part) is { } problem) _why = $"{MapCheck.NameOf(part.Kind)} {problem}";
            Changed();
        }

        private void SizePart(WallPart part, float wider, float higher)
        {
            WallPart was = part.Clone();
            if (wider != 0f && !Layout.Fit(Map, part, MathF.Round((Layout.WidthOf(part) + wider * 0.2f) * 10f) / 10f, part.At)) { Say("There is no wall between two rooms here", true); return; }
            if (higher != 0f) part.Height = Math.Clamp(MathF.Round((Layout.HeightOf(part) + higher * 0.1f) * 10f) / 10f, Layout.LeastHigh, Layout.MostHigh) is var high && MathF.Abs(high - Layout.DoorHeight) < 0.01f ? 0f : high;
            if (Layout.Problem(Map, part) is { } problem)
            {
                (part.Width, part.Height, part.At) = (was.Width, was.Height, was.At);
                Say($"{MapCheck.NameOf(part.Kind)} {problem}", true);
                return;
            }
            Done();
        }

        // ── Mirroring ───────────────────────────────────────────────────────────

        private static bool CanMirror(ItemData item) => Mirroring.CanMirror(item);

        /// <summary>Left and right change places: of a room, of furniture, or of the side on which a door hangs.</summary>
        private void MirrorIt()
        {
            if (_piece != null) TakePiece();
            if (IsLocked()) return;
            if (SelectedPart is { } part)
            {
                if (part.Kind == WallKind.Window) { Windows.Mirror(part); Done(); return; }
                if (part.Kind != WallKind.Door || Doors.IsEven(part)) { Say("This is the same from both sides"); return; }
                part.Mirror = !part.Mirror;
                Done();
                Say(part.Mirror ? "Its hinge is on the other side now" : "Its hinge is on the usual side again");
                return;
            }
            if (SelectedRoom is { } room)
            {
                if (!Mirroring.Room(Map, room)) { Say("It would be in the room beside it then", true); return; }
                Done();
                return;
            }
            if (SelectedItem == null) { Say("Click a room, furniture or a door first; then M mirrors it", true); return; }
            if (Chosen().Any(o => !CanMirror(o))) { Say("Hiding places can't be mirrored: the game needs them as they are", true); return; }
            ChangeItem((item, _) =>
            {
                float looks = Placing.LooksTo(item);
                item.Mirror = !item.Mirror;
                item.Angle = Placing.Facing(item, looks);
            }, o => _also.Contains(o.Id) || o.Hide != 0 && (o.Hide == _selected || _also.Contains(o.Hide)));
        }

        private void MirrorHouse()
        {
            StopTyping();
            Cancel();
            Mirroring.House(Map);
            Done();
            Say("The house is mirrored. Its front stays where it was.");
        }

        /// <summary>The same for what hangs on the mouse.</summary>
        private void MirrorHeld()
        {
            if ((_newItem ?? SelectedItem) is { } item)
            {
                if (_also.Count > 0 || Hideout.Is(item) || !CanMirror(item)) { Say(_also.Count > 0 || Hideout.Is(item) ? "Put them down first; then M mirrors them" : "Hiding places can't be mirrored: the game needs them as they are", true); return; }
                // How the same front gets another angle.
                ItemData now = _newItem ?? _start.Items.First(o => o.Id == item.Id), a = now.Clone(), b = now.Clone();
                (a.Mirror, b.Mirror) = (now.Mirror ^ _mirrored, now.Mirror ^ !_mirrored);
                _hanging.Basis = Layout.Degrees(_hanging.Basis + Placing.Facing(b, 0f) - Placing.Facing(a, 0f));
            }
            else if (_newPart != WallKind.Door && SelectedPart?.Kind != WallKind.Door) return;
            _mirrored = !_mirrored;
        }
    }
}
