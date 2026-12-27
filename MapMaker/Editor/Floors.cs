using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// The floor the player works on. Everything the editor points at and places is measured from that floor, the camera too:
    /// only what the 3D world shows (<see cref="Blocks"/>, <see cref="Things"/>, <see cref="Base"/>) has real heights.
    /// </summary>
    public sealed partial class EditorSession
    {
        private const float FloorsWide = 176f, FloorHigh = 30f;

        /// <summary>-1 the basement, 0 the ground floor, 1 and 2 above it. While walking: where the player is.</summary>
        public int Floor { get; private set; }
        /// <summary>How high that floor is in the world.</summary>
        public float Base => Layout.BaseOf(Floor);
        /// <summary>No rooms above the floor that is shown: the roof can be on it.</summary>
        public bool OnTop => Walking || !Map.Rooms.Exists(r => r.Floor > Floor);

        // Of this floor only, with heights from it.
        private List<Block> _near;
        private List<Thing> _nearThings, _allThings;
        private MapData _here, _hereOf;
        private int _hereAt, _hereFloor, _followed;

        /// <summary>What is on this floor. For looking only.</summary>
        private MapData Here
        {
            get
            {
                if (_here == null || _hereOf != Map || _hereAt != Version || _hereFloor != Floor) (_here, _hereOf, _hereAt, _hereFloor) = (Floors.On(Seen, Floor), Map, Version, Floor);
                return _here;
            }
        }

        private static List<Block> Near(List<Block> blocks, int floor)
        {
            if (floor == 0 && !blocks.Exists(b => b.Floor != 0)) return blocks;
            float down = Layout.BaseOf(floor);
            return blocks.FindAll(b => b.Floor == floor).ConvertAll(b => b with { Y0 = b.Y0 - down, Y1 = b.Y1 - down });
        }

        /// <summary>Of the floors below only what is seen of them from above: their building, and the stairs that come up here.</summary>
        private void ShowThings()
        {
            _edits++;
            _allThings = Shown.Things(Seen, _open);
            if (Floor == 0 && !_allThings.Exists(t => t.Floor != 0)) { Things = WithSpots(_nearThings = _allThings); return; }
            Things = Walking ? _allThings : _allThings.FindAll(t => t.Floor == Floor || t.Floor < Floor && (Floor > 0 && t.Floor >= 0 && t.Kind is ThingKind.Window or ThingKind.Door || t.Floor == Floor - 1 && Stairs.Is(t.Asset)));
            Things = WithSpots(Things);
            _nearThings = _allThings.FindAll(t => t.Floor == Floor).ConvertAll(t => t with { Y = t.Y - Base });
        }

        // ── Another floor ───────────────────────────────────────────────────────

        private int? FloorOf(int id) =>
            Map.Rooms.Find(r => r.Id == id)?.Floor ?? Map.Items.Find(i => i.Id == id)?.Floor ?? Map.WallParts.Find(p => p.Id == id)?.Floor;

        /// <summary>To another floor. What hangs on the mouse comes along; what is only chosen is let go.</summary>
        private void GoTo(int floor)
        {
            if (!Floors.Exists(floor) || floor == Floor) return;
            bool carries = _act == Act.Move && !_byDrag && (_newItem != null || SelectedItem != null || _newRoom != null || _newPart != null) || _act == Act.Spot && !_byDrag;
            if (_act != Act.None && !carries) { Say("Finish this first; then go to another floor", true); return; }
            StopTyping();
            Floor = floor;
            if (!carries) { _selected = 0; LetGo(); }
            if (floor != 0) _garden = false;
            Refloored();
        }

        private void Refloored()
        {
            ShowThings();
            ShowBlocks();
        }

        /// <summary>Something on another floor was chosen in a list, or came back with Undo: go and see it.</summary>
        private void FollowChosen()
        {
            if (_selected == _followed || Walking || _act != Act.None) return;
            _followed = _selected;
            if (_selected == 0 || FloorOf(_selected) is not { } floor || floor == Floor) return;
            Floor = floor;
            Refloored();
        }

        /// <summary>A piece of furniture with what stands on it, or a whole room, to the next floor up or down. The place stays the same.</summary>
        private void ToFloor(int by)
        {
            if (_act != Act.None || IsLocked()) return;
            int to = Floor + by;
            if (!Floors.Exists(to)) return;
            if (SelectedRoom is { } room)
            {
                List<RoomData> tiles = Shape.Tiles(Map, room);
                if (Map.Rooms.Find(r => tiles.Exists(t => r.Floor == to && r.X < t.East - 0.01f && t.X < r.East - 0.01f && r.Z < t.North - 0.01f && t.Z < r.North - 0.01f)) is { } other) { Say($"{other.Name} is in the way there", true); return; }
                Floors.Move(Map, room, to);
            }
            else if (SelectedItem is { } item)
            {
                foreach (ItemData i in With(Map.Items, item).Append(item)) i.Floor = to;
            }
            else return;
            Floor = to;
            Done();
            Say($"It is on the {Floors.NameOf(to).ToLowerInvariant()} now");
        }

        /// <summary>The same outline as the floor next to it: a start for the rooms here.</summary>
        private void CopyOutline(int from)
        {
            int made = Floors.CopyOutline(Map, from, Floor);
            if (made == 0) { Say("There is no place for more rooms", true); return; }
            Done();
            Say($"{made} room(s) with the walls of the {Floors.NameOf(from).ToLowerInvariant()}. Change or remove what you don't need.");
        }

        private void AddStairs()
        {
            if (Stairs.Fit(Map, Floors.Used(Map).Contains(Floor + 1) ? Floor : Floor - 1) is not { } item) { Say("No place found: stairs need about 2 x 6 m free, with rooms above each other", true); return; }
            item.Id = Map.TakeId();
            Map.Items.Add(item);
            Done();
            _selected = item.Id;
            Say("Stairs added: G moves them, R turns them");
        }

        private void RemoveFloor()
        {
            int rooms = Map.Rooms.RemoveAll(r => r.Floor == Floor);
            Map.Items.RemoveAll(i => i.Floor == Floor || i.Floor == Floor - 1 && Stairs.Is(i));
            Map.WallParts.RemoveAll(p => p.Floor == Floor);
            _selected = 0;
            Done();
            Say($"{rooms} room(s) removed. Undo brings them back.");
        }

        // ── The list of floors in the picture ───────────────────────────────────

        private int FloorRows => Floors.Highest - Floors.Lowest + 1 + (Map.Rooms.Count == 0 ? 0 : Map.Rooms.Exists(r => r.Floor == Floor) ? Floor == 0 ? 0 : 2 : 1);
        /// <summary>A click there isn't one on what is behind it.</summary>
        private bool OverFloors(in EditorInput i) => i.X >= Eye.ViewX + 10f && i.X < Eye.ViewX + 10f + FloorsWide && i.Y >= Eye.ViewY + 10f && i.Y < Eye.ViewY + 18f + FloorRows * FloorHigh;

        private void FloorList(DrawList d, Ui ui)
        {
            float x = Eye.ViewX + 10f, y = Eye.ViewY + 10f;
            d.Box(x, y, FloorsWide, 8f + FloorRows * FloorHigh, Theme.Glass, Theme.Line);
            (x, y) = (x + 4f, y + 4f);
            bool Row(string text, bool on, string icon, string tip, uint color = 0) { bool hit = ui.Button(x, y, FloorsWide - 8f, FloorHigh - 3f, text, on, true, Align.Left, color, 13, icon, tip); y += FloorHigh; return hit; }
            for (int floor = Floors.Highest; floor >= Floors.Lowest; floor--)
            {
                int rooms = 0;
                foreach (RoomData r in Map.Rooms) if (r.Floor == floor && r.PartOf == 0) rooms++;
                if (Row(rooms == 0 ? Floors.NameOf(floor) : $"{Floors.NameOf(floor)} ({rooms})", floor == Floor, rooms == 0 ? "add" : "floors", "Work on this floor (Home: up, End: down)")) GoTo(floor);
            }
            if (Map.Rooms.Count == 0) return;
            if (!Map.Rooms.Exists(r => r.Floor == Floor))
            {
                int from = Floor > 0 ? Floor - 1 : Floor + 1;
                if (Row(Floor > 0 ? "Rooms as below" : "Rooms as above", false, "copy", "Rooms with the same walls as on the floor next to this one", Theme.Blue)) { if (Map.Rooms.Exists(r => r.Floor == from)) CopyOutline(from); else Say("There are no rooms on the floor next to this one", true); }
                return;
            }
            if (Floor == 0) return;
            if (Row("Add stairs", false, "stairs", "Stairs to this floor, where there is place for them")) { Cancel(); AddStairs(); }
            if (Row("Remove floor", false, "remove", "Everything on this floor goes, and the stairs to it", Theme.Bad)) { Cancel(); RemoveFloor(); }
        }

        /// <summary>In the panel of a room or a thing: to the floor above or below.</summary>
        private void FloorButtons(Ui ui, float x, ref float y, float w)
        {
            float wide = (w - 6f) / 2f;
            if (ui.Button(x, y, wide, 30f, "One floor up", false, Floors.Exists(Floor + 1), Align.Middle, 0, 13, "up", "To the same place on the floor above")) { StopTyping(); ToFloor(1); }
            if (ui.Button(x + wide + 6f, y, wide, 30f, "One floor down", false, Floors.Exists(Floor - 1), Align.Middle, 0, 13, "down", "To the same place on the floor below")) { StopTyping(); ToFloor(-1); }
            y += 36f;
        }

        /// <summary>The walls of the floor below, as lines on this one.</summary>
        private void BelowLines(DrawList d)
        {
            if (Floor == 0 && !Map.Rooms.Exists(r => r.Floor < 0)) return;
            int below = Floor > Floors.Lowest ? Floor - 1 : Floor + 1;
            foreach (RoomData r in Map.Rooms)
                if (r.Floor == below) Square(d, r.X, r.Z, r.East, r.North, 0.02f, 1, Theme.Fade(Theme.BlueText, 0x60));
        }

        // ── Walking ─────────────────────────────────────────────────────────────

        private const float StepUp = 0.45f;

        /// <summary>How high somebody stands at a place, from this floor; null where there is nothing to stand on.</summary>
        private float? Surface(float x, float z)
        {
            float? high = null;
            bool hole = false;
            foreach (ItemData item in Map.Items)
            {
                if (item.Floor != Floor && item.Floor != Floor - 1 || !Stairs.Is(item)) continue;
                float up = Layout.BaseOf(item.Floor - Floor);
                if (Stairs.HeightAt(item, x, z) is { } steps && steps + up <= Eye.Feet + StepUp && !(high > steps + up)) high = steps + up;
                if (item.Floor < Floor) foreach (Area h in Stairs.Holes(item)) hole |= x > h.X0 && x < h.X1 && z > h.Z0 && z < h.Z1;
                // Beside or behind the steps on their own floor: they are in the way.
                else if (high == null && Stairs.HeightAt(item, x, z) != null) return null;
            }
            if (high != null || hole) return high;
            return Floor == 0 || Layout.RoomAt(Map, x, z, Floor) != null ? 0f : null;
        }

        /// <summary>After each step: up or down the stairs, and on to the next floor.</summary>
        private void ClimbStairs(float time)
        {
            if (Surface(Eye.Place.X, Eye.Place.Z) is not { } to) return;
            float most = MathF.Max(time, 0.001f) * 4f;
            Eye.Feet += Math.Clamp(to - Eye.Feet, -most, most);
            int now = Floors.At(Eye.Feet + Base);
            if (now == Floor) return;
            Eye.Feet += Layout.BaseOf(Floor - now);
            Floor = now;
            Refloored();
        }
    }
}
