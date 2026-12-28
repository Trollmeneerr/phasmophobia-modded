using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// The map editor: what is in the world and on the screen, and what every click does. It knows nothing about the game
    /// or Unity; <see cref="Frame"/> gets the mouse and keyboard and answers with what to draw over the 3D picture.
    /// </summary>
    public sealed partial class EditorSession
    {
        private enum Tool { Select, Room, Wall, Paint, Link, Join, Pick }
        private enum Dialog { None, Open, Leave, TruckMap, Older, Settings, Pictures }

        private readonly MapStore _maps, _rooms;
        private readonly Func<float, float, bool> _blocked;
        private readonly List<MapData> _undo = new(), _redo = new();

        public MapData Map { get; private set; }
        /// <summary>Set when the player wants to play the map; the window clears it.</summary>
        public bool WantsPlay { get; set; }
        public bool WantsClose { get; set; }
        /// <summary>What the player is waiting for, like furniture that is being loaded; empty when nothing.</summary>
        public string Loading { get; set; } = "";

        // ── For the 3D world ──
        public Cameras Eye { get; } = new();
        public List<Block> Blocks { get; private set; }
        public List<Thing> Things { get; private set; }
        /// <summary>Goes up when Blocks or Things changed.</summary>
        public int Version { get; private set; }
        public int SelectedId => _ownLamp != 0 ? _ownLamp : _selected;
        public int HoverId { get; private set; }
        /// <summary>What is being moved can't stay where it is.</summary>
        public bool Wrong => _act != Act.None && _why != null;
        /// <summary>It can stay, but it's in a wall or in other furniture: a warning.</summary>
        public bool Doubtful => _act != Act.None && _doubt != null;
        /// <summary>The walls are as high as they are, so there can be a ceiling and a roof on them.</summary>
        public bool ShowsCeiling => Walking || _walls == WallView.Full;
        public bool Walking => Eye.Kind == CameraKind.Walk;
        /// <summary>The mouse is used to look around and has to stay in the window.</summary>
        public bool HoldsMouse => (Walking || Eye.Looking) && _dialog == Dialog.None;
        /// <summary>The 3D world draws outlines around objects; otherwise the editor draws boxes around them.</summary>
        public bool RealOutlines { get; set; }

        private readonly HashSet<int> _open = new(); // doors, for walking around
        private MapData _last;
        private string _lastText, _savedText, _savedAs, _askedReplace;
        private List<Block> _allBlocks;
        private List<Finding> _findings;
        private WallView _walls = WallView.Cut;
        private float _shownYaw;
        private Tool _tool;
        private WallKind _wallKind;
        private Dialog _dialog = Dialog.Open;
        private Hit _hit;
        private Vector3 _way;
        private bool _inside;
        private string _typing, _message = "";
        private readonly TextEdit _edit = new();
        /// <summary>What is being typed. Setting it selects all of it.</summary>
        private string _text { get => _edit.Text; set => _edit.Start(value); }
        public bool IsTyping => _typing != null;
        /// <summary>Text for the clipboard; the window takes it.</summary>
        public string Clipboard { get; set; }
        /// <summary>A number is being pulled: all of that is one step for Undo.</summary>
        private bool _pulled, _sameStep;
        private float _time;
        private float _messageTime;
        private bool _messageBad;
        private readonly Held _held = new();

        public EditorSession(MapStore maps, MapStore rooms)
        {
            (_maps, _rooms, _blocked) = (maps, rooms, Blocked);
            Use(Presets.Start(Presets.First), null);
        }

        // ── Changing the map ────────────────────────────────────────────────────

        private void Use(MapData map, string savedAs)
        {
            Map = map;
            ForgetKept();
            ClipToOtherMap();
            _savedAs = savedAs;
            _savedText = savedAs == null ? null : MapFile.Write(map);
            // A map of an older version can have parts that lost their wall.
            string repaired = PutRight(map, null);
            _last = map.Clone();
            _lastText = MapFile.Write(map);
            _undo.Clear();
            _redo.Clear();
            _open.Clear();
            _shut.Clear();
            _closed.Clear();
            _unfolded.Clear();
            Floor = 0;
            _aroundOn = false;
            LetGo();
            (_selected, _tool, _act, _typing, _askedReplace) = (0, Tool.Select, Act.None, null, null);
            if (repaired != null) Say(repaired);
            if (Walking) Eye.Choose(Eye.Before);
            Eye.ForgetWalk();
            Refresh();
            ShowAll();
        }

        private void ShowAll()
        {
            if (Map.Rooms.Count == 0) { Eye.Show(16f, 12f, 16f); return; }
            float x0 = Map.Rooms.Min(r => r.X), x1 = Map.Rooms.Max(r => r.East), z0 = Map.Rooms.Min(r => r.Z), z1 = Map.Rooms.Max(r => r.North);
            Eye.Show((x0 + x1) / 2f, (z0 + z1) / 2f, MathF.Max((x1 - x0) * 0.62f, z1 - z0) + 2f); // the picture is wider than high
        }

        /// <summary>The map looks different now; what has to be fixed is only worked out after a finished change.</summary>
        private void Changed()
        {
            // Putting furniture down changes no wall: with the same list the 3D world doesn't prepare the building again.
            List<Block> now = Layout.Blocks(Map);
            if (_allBlocks == null || !now.SequenceEqual(_allBlocks)) _allBlocks = now;
            ShowThings();
            ShowBlocks();
        }

        /// <summary>Only furniture was moved: the building is still the same.</summary>
        private void ItemsChanged()
        {
            ShowThings();
            Version++;
        }

        private void ShowBlocks()
        {
            _shownYaw = Eye.WayYaw;
            _peek = Peeks;
            _peekKey = PeekKey(_peek);
            Blocks = Shown.Blocks(Map, _allBlocks, _walls, _shownYaw, Walking ? null : Floor, _peek);
            _near = Near(Blocks, Floor);
            Version++;
        }

        private Peek? _peek;
        private ulong _peekKey;
        /// <summary>When the camera is so low that walls can stand between it and what it looks at.</summary>
        private Peek? Peeks => Eye.Low && _walls != WallView.Full ? new Peek(Eye.Place.X, Eye.Place.Z, Eye.Middle.X, Eye.Middle.Y) : null;

        /// <summary>Which walls those are, as one number: only when that changes other walls are shown.</summary>
        private ulong PeekKey(Peek? peek)
        {
            if (peek is not { } eye) return 0;
            ulong key = 1;
            for (int n = 0; n < _allBlocks.Count; n++) if (_allBlocks[n].Floor == Floor && eye.Hides(_allBlocks[n])) key = key * 1099511628211UL + (ulong)n + 1;
            return key;
        }

        /// <summary>Another one after every change of the building or of how its walls are shown.</summary>
        public (object, WallView, int) Building => (_allBlocks, _walls, Floor);

        /// <summary>Every piece of the building that is to be seen from some side.</summary>
        public IEnumerable<Block> FromAllSides() =>
            _walls != WallView.Cut ? Shown.Blocks(Map, _allBlocks, _walls, _shownYaw, Walking ? null : Floor) : Enumerable.Range(0, 8).SelectMany(n => Shown.Blocks(Map, _allBlocks, WallView.Cut, n * 45f, Floor)).Distinct();

        private void Refresh()
        {
            Changed();
            _findings = MapCheck.Run(Map);
        }

        /// <summary>After every finished change: one step that Undo can take back.</summary>
        private void Done()
        {
            if (_act == Act.Mix) { Shape.ShareLooks(Map, _start); Changed(); return; } // it is one when the colour is right
            if (PutRight(Map, _last) is { } told) Say(told);
            string now = MapFile.Write(Map);
            if (now != _lastText)
            {
                if (!_sameStep || _undo.Count == 0) _undo.Add(_last);
                if (_undo.Count > 100) _undo.RemoveAt(0);
                _redo.Clear();
                (_last, _lastText) = (Map.Clone(), now);
            }
            Refresh();
        }

        private void Step(List<MapData> from, List<MapData> to)
        {
            if (from.Count == 0) return;
            to.Add(_last);
            _last = from[^1];
            from.RemoveAt(from.Count - 1);
            Map = _last.Clone();
            LetGo();
            _lastText = MapFile.Write(Map);
            if (SelectedRoom == null && SelectedItem == null && SelectedPart == null) _selected = 0;
            _hideFollowed = -1; // what is chosen can be in or out of a hiding place now
            Refresh();
        }

        public bool Unsaved => _savedText != _lastText;

        private bool Save()
        {
            if (Map.Rooms.Count == 0) { Say("Draw a room first", true); return false; }
            if (_savedAs != Map.Name && _maps.Exists(Map.Name) && _askedReplace != Map.Name)
            {
                _askedReplace = Map.Name;
                Say($"There is already a map \"{Map.Name}\". Save again to replace it, or change the name.", true);
                return false;
            }
            KeepBefore(Map.Name);
            try { _maps.Save(Map); }
            catch (Exception ex) { Say("Saving failed: " + ex.Message, true); return false; }
            if (_savedAs != null && _savedAs != Map.Name) CopyPhotos(_savedAs, Map.Name);
            _savedText = _lastText;
            _savedAs = Map.Name;
            _askedReplace = null;
            ForgetKept();
            Say($"Saved \"{Map.Name}\"");
            return true;
        }

        public void Say(string text, bool bad = false) => (_message, _messageTime, _messageBad) = (text, 7f, bad);

        // Asked for many times in every picture, so without making anything for it.
        private RoomData SelectedRoom { get { if (_selectedId != 0) foreach (RoomData r in Map.Rooms) if (r.Id == _selectedId) return r; return null; } }
        private ItemData SelectedItem { get { if (_selectedId != 0) foreach (ItemData o in Map.Items) if (o.Id == _selectedId) return o; return null; } }
        private WallPart SelectedPart { get { if (_selectedId != 0) foreach (WallPart p in Map.WallParts) if (p.Id == _selectedId) return p; return null; } }

        private void Delete()
        {
            if (_tag >= 0) { ResetTag(); return; }
            if (_piece != null) { DropPiece(); return; }
            if (TruckChosen) { TruckBack(); return; }
            if (_selected == 0 || IsLocked() || !TakeLamp()) return;
            RoomData without = SelectedPart is { Kind: WallKind.Switch } hung && Layout.RoomOf(Map, hung) is { NoSwitch: true } its ? its : null;
            if (SelectedRoom is { } room)
            {
                var inside = Map.Items.Where(i => Layout.IsIn(Map, room, i)).ToHashSet();
                Map.Items.RemoveAll(inside.Contains);
                var own = Map.WallParts.Where(p => { var (a, b) = Layout.Sides(Map, p); return (a == room && b == null) || (b == room && a == null) || (Layout.Hangs(p.Kind) && Layout.RoomOf(Map, p) == room) || (Layout.CanWiden(p.Kind) && (a == room || b == room)); }).ToList();
                Map.WallParts.RemoveAll(own.Contains);
                Map.Rooms.Remove(room);
            }
            int around = HideId == _selected ? 0 : HideId;
            if (SelectedItem is { } item)
            {
                var gone = With(Map.Items, item);
                Map.Items.RemoveAll(i => i == item || gone.Contains(i));
            }
            bool wall = SelectedPart?.Kind == WallKind.Open;
            Map.WallParts.RemoveAll(p => p.Id == _selected);
            _selected = around; // the place it was a part of
            if (wall) Say("The wall is back");
            Done();
            if (without is { NoSwitch: false } && Map.Rooms.Contains(without)) Say("A room with lamps keeps one switch: the automatic one is back");
        }

        private void DropLoose()
        {
            int gone = Map.WallParts.RemoveAll(p => { var (a, b) = Layout.Sides(Map, p); return a == null && b == null; });
            if (gone > 0) Say($"{gone} door(s) or other wall part(s) lost their wall and were removed");
        }

        private void Raise(float by)
        {
            ChangeItem((item, _) => item.Y = Math.Clamp(MathF.Round((item.Y + by) * 100f) / 100f, 0f, Layout.Height - 0.1f));
        }

        /// <summary>Changes the selected item as one step, and takes along what stands on it.</summary>
        /// <param name="change">Gets the item and all others that aren't on it.</param>
        /// <param name="mirrored">What is mirrored with it, when it is.</param>
        private void ChangeItem(Action<ItemData, List<ItemData>> change, Func<ItemData, bool> mirrored = null)
        {
            if (SelectedItem is not { } item || _act != Act.None) return;
            if (IsLocked()) return;
            var riders = With(Map.Items, item);
            ItemData was = item.Clone();
            change(item, Seen.Items.Where(o => o != item && !riders.Contains(o)).ToList());
            Area garden = Surroundings.PlaceFor(Map, item);
            (item.X, item.Z) = (Math.Clamp(item.X, garden.X0, garden.X1), Math.Clamp(item.Z, garden.Z0, garden.Z1));
            Placing.Carry(riders, was, item, mirrored);
            CrossSpots(_last.Items);
            Done();
        }

        /// <summary>One small step on the screen: right and up, to the nearest direction of the map.</summary>
        private void Nudge(int right, int up, float step)
        {
            var (sin, cos) = MathF.SinCos(Eye.Quarter * MathF.PI / 180f);
            ChangeItem((item, _) => (item.X, item.Z) = (item.X + (right * cos + up * sin) * step, item.Z + (up * cos - right * sin) * step));
        }

        private (float x, float z, float size) PlaceOf(int id)
        {
            if (Map.Rooms.FirstOrDefault(r => r.Id == id) is { } room) return (room.MiddleX, room.MiddleZ, MathF.Max(room.Width, room.Depth) + 2f);
            if (Map.WallParts.FirstOrDefault(p => p.Id == id) is { } part) return (part.X, part.Z, 4f);
            if (Map.Items.FirstOrDefault(o => o.Id == id) is { } item) return (item.X, item.Z, 4f);
            return (16f, 12f, 16f);
        }

        /// <summary>The middle of a thing, wall part or room, and its longest side.</summary>
        private (Vector3 at, float size) MiddleOf(int id)
        {
            foreach (ItemData o in Map.Items)
                if (o.Id == id) { var (w, h, deep) = Layout.SizeOf(o); return (new Vector3(o.X, o.Y + h / 2f, o.Z), MathF.Max(h, MathF.Max(w, deep))); }
            foreach (WallPart p in Map.WallParts)
                if (p.Id == id) { Picker.Box box = Picker.BoxOf(Map, p); return (box.At + new Vector3(0f, box.Size.Y / 2f, 0f), MathF.Max(box.Size.Y, MathF.Max(box.Size.X, box.Size.Z))); }
            var (x, z, size) = PlaceOf(id);
            return (new Vector3(x, 0.7f, z), size);
        }

        /// <summary>F: what is chosen fills the picture.</summary>
        private void Closer()
        {
            if (_tag >= 0 && _tag < Spots().Count) { Eye.Closely(PlaceOf(Spots()[_tag], _tag), 0.4f); return; }
            if (_selected == 0) { Say("Click something first; then F shows it from close by", true); return; }
            if (SelectedRoom is { } room) { Eye.Show(room.MiddleX, room.MiddleZ, MathF.Max(room.Width, room.Depth) + 1f); return; }
            var (at, size) = MiddleOf(_selected);
            Eye.Closely(at, size);
        }

        private Vector3? UnderMouse(in EditorInput i) => Picker.Pick(Here, _near, Eye.Place, Eye.Through(i.X, i.Y), 0, Floor, _unseen) is { Kind: not HitKind.None } hit ? hit.At : null;

        // ── One frame ───────────────────────────────────────────────────────────

        /// <param name="width">The screen is <see cref="High"/> high; this is how wide that makes it.</param>
        public void Frame(DrawList d, EditorInput i, float width)
        {
            (_width, _mode) = (width, PlaceModes.ModeOf(i));
            // Something else was chosen, or there is nothing left to move.
            if (_aroundOn && _act == Act.None && (_selected != 0 || Surroundings.Get(Map.Surroundings) == Surroundings.None)) _aroundOn = false;
            Theme.Use(Prefs.Theme);
            if (_photo != null) { PhotoFrame(d, i, width); return; }
            if (Eye.Looking) (i.X, i.Y) = (Eye.HeldX, Eye.HeldY);
            Ui ui = new(d, i, _held);
            if (_held.What == null) _pulled = _sameStep = false;
            WatchMixing(ui, i);
            _blink += i.Time;
            _time += i.Time;
            KeepSafe();
            KeepOlder();
            WatchPublishing();
            bool helped = _help; // on the click or key that opens the list it isn't closed again
            Pop popped = _pop; // the same for the short menus and the search field
            bool searched = _searching, over = popped != Pop.None || searched;
            if (_dialog != Dialog.None || _menu || _help || over || OverBig(i)) ui.Blocked = true;
            (Eye.ViewX, Eye.ViewY, Eye.ViewW, Eye.ViewH) = Walking ? (0f, 0f, width, High) : (ViewX, Top + Bar, ViewWide, High - Top - Bar - Hint - BrowserHeight);
            PlaceNext(i.Time);
            _inside = !ui.Blocked && _held.What == null && !OverNext(i) && !OverCorner(i) && !OverStateBar(i) && (Walking || !OverFloors(i)) && i.X >= Eye.ViewX && i.X < Eye.ViewX + Eye.ViewW && i.Y >= Eye.ViewY && i.Y < Eye.ViewY + Eye.ViewH;
            if (_inside && (i.LeftDown || i.RightDown)) StopTyping();

            bool typed = _typing != null;
            if (typed || ui.Blocked) (i.Forward, i.Side, i.Rise, i.TurnLeft, i.TurnRight) = (0f, 0f, 0f, false, false);
            Eye.Take(_dialog == Dialog.None && !over ? i : default, _inside);
            if (!typed && i.FindAll && _dialog == Dialog.None && !_help && !Walking) { OpenSearch(); ui.Blocked = over = true; _inside = false; }
            else if (typed) Type(i);
            else if (!ui.Blocked) Keys(i);
            if (typed) i.Escape = false; // it only stopped the typing

            if (_dialog == Dialog.None)
            {
                bool free = _act is not (Act.Move or Act.Turn), wants = _inside && (free || i.Wheel == 0f) && Eye.WantsUnder(i);
                Eye.Update(i, _inside || Walking, free, wants ? UnderMouse(i) : null, wants && _selected != 0 && SelectedRoom == null && MiddleOf(_selected).at is var middle && Eye.OnScreen(middle, out _, out _) ? middle : null, _blocked);
                if (Walking) ClimbStairs(i.Time);
                else { FollowChosen(); FollowHideout(); }
                if (!Walking && (Eye.WayYaw != _shownYaw && _walls == WallView.Cut || PeekKey(Peeks) != _peekKey)) ShowBlocks();
            }
            if (!ReferenceEquals(SpotsShown ? Spots() : null, _spotsSeen)) ItemsChanged(); // the cursed items came, went or got other places
            Slip(i);
            if (Walking) (_pop, _searching) = (Pop.None, false);
            _way = Walking ? Eye.Ahead : Eye.Through(i.X + _slipX, i.Y + _slipY);
            _hit = _inside || Walking ? _act == Act.Move ? PickBehind(_way) : Picker.Pick(Here, _near, Eye.Place, _way, 0, Floor, _unseen) : default;
            if (_inside && !Walking && _act == Act.None && _tool == Tool.Select) _hit = OverSpotLines(OverSpots(OverTags(OverGarden(OverOwn(_hit)), i), i), i);
            else (_tagUnder, _pieceUnder) = (-1, null);
            _spotUnder = OnSpotHandle(i, out _spotX, out _spotZ);
            _ringUnder = !_spotUnder && OnRing(i);
            if (Walking) Walk(d, i, width);
            else
            {
                if (over) HoverId = 0; else Work(i); // what hangs on the mouse waits under an open menu
                Overlay(d, i);
                TurnRing(d, i);
                PlacingGuides(d);
                SlotLines(d);
                GhostLegend(d);
                StateBar(d, ui);
                FloorList(d, ui);
                NextCard(d, ui);
                ui.Bottom = TreeBottom;
                HierarchyPanel(d, ui, i, TreeX);
                ui.Bottom = SettingsBottom;
                PropertiesPanel(d, ui, i, SettingsX);
                ui.Bottom = float.MaxValue;
                BrowserPanel(d, ui, i);
                Corner(d, ui, i);
                HintBar(d, i);
                ModeLabel(d, i);
                TopBar(d, ui, width);
                BrowserOver(d, ui, i);
                if (_dialog != Dialog.Open) Tip(d, ui, i, width);
                if (!string.IsNullOrEmpty(Loading))
                {
                    float x = Eye.ViewX + Eye.ViewW / 2f - 330f, y = Eye.ViewY + 10f;
                    d.Fill(x, y, 660f, 32f, Theme.Glass, 6);
                    d.Text(x, y, 660f, 32f, Loading, 16, Accent, Align.Middle);
                }
                // Over all the rest, and they alone take the mouse.
                if (_pop != Pop.None && _dialog == Dialog.None) { ui.Blocked = false; PopMenu(d, ui, i, popped); }
                if (_searching && _dialog == Dialog.None) { ui.Blocked = false; SearchBox(d, ui, i, width, searched); }
            }
            ui.Blocked = false;
            if (_dialog == Dialog.Open) { OpenDialog(d, ui, i, width); Tip(d, ui, i, width); }
            else if (_dialog == Dialog.Leave) LeaveDialog(d, ui, width);
            else if (_dialog == Dialog.TruckMap) TruckMapDialog(d, ui, i, width);
            else if (_dialog == Dialog.Older) OlderDialog(d, ui, i, width);
            else if (_dialog == Dialog.Settings) SettingsDialog(d, ui, i, width);
            else if (_dialog == Dialog.Pictures) PicturesDialog(d, ui, i, width);
            else if (_help) HelpOver(d, ui, i, width, helped);
            WatchLamps();
        }

        private void Keys(EditorInput i)
        {
            if (Walking)
            {
                if (i.Escape) Look(Eye.Before);
                else if (i.View is 1 or 2) Look((CameraKind)(i.View - 1));
                return;
            }
            if (_mixing) { if (i.Escape) DropMix(); return; }
            if (i.Help) { _help = true; return; }
            if (_act == Act.Turn && TurnKeys(i)) return;
            if (i.Find) { FocusSearch(); return; }
            if (i.Names) Marks.Switch("names");
            if (i.View != 0) { Look((CameraKind)(i.View - 1)); return; }
            if (i.Focus) Closer();
            if (i.Floor != 0) { GoTo(Floor + i.Floor); return; }
            if (_act != Act.None) { ActKeys(i); return; }
            if (i.Pick) { PickUp(); return; }
            if (i.Other != 0) { NextAlike(i.Other); return; }
            if (i.Undo) Step(_undo, _redo);
            if (i.Redo) Step(_redo, _undo);
            if (i.Save) Save();
            if (i.Delete) Delete();
            else if (i.Grab) StartMove(false);
            else if (i.Turn) StartTurn();
            else if (i.Mirror) MirrorIt();
            if (i.Duplicate) Duplicate();
            if (i.SelectAll) ChooseAll();
            if (i.Copy || i.Cut) CopyThings(i.Cut);
            if (i.Paste != null) PasteThings();
            if (i.Higher) Raise(i.Shift || i.Alt ? 0.01f : 0.1f);
            if (i.Lower) Raise(i.Shift || i.Alt ? -0.01f : -0.1f);
            if (i.NudgeX != 0 || i.NudgeZ != 0) Nudge(i.NudgeX, i.NudgeZ, i.Shift ? 0.1f : 0.01f);
            if (i.Escape || Eye.RightClick && _tool != Tool.Select) { if (_tool != Tool.Select) _tool = Tool.Select; else if (ActiveSlot >= 0) _slotAt = -1; else if (_tag >= 0 || _piece != null || TruckChosen) LetGo(); else if (_aroundOn) _aroundOn = false; else if (_also.Count > 0) _also.Clear(); else _selected = HideId == _selected ? 0 : HideId; }
        }

        private void Type(EditorInput i)
        {
            if (i.SelectAll) _edit.All();
            if ((i.Copy || i.Cut) && _edit.Selected != "") Clipboard = _edit.Selected;
            if (i.Cut && _edit.Selected != "") _edit.Remove(-1, false);
            if (!string.IsNullOrEmpty(i.Paste)) _edit.Insert(i.Paste, MapFile.MaxName);
            bool finding = _typing == "all";
            if (finding && i.Row != 0)
            {
                if (_found.Count > 0) _foundAt = (_foundAt + i.Row + _found.Count) % _found.Count;
                (i.Home, i.End) = (false, false); // here the arrows go through what is found
            }
            if (i.Backspace) _edit.Remove(-1, i.Ctrl);
            if (i.Erase) _edit.Remove(1, i.Ctrl);
            if (!string.IsNullOrEmpty(i.Typed)) _edit.Insert(i.Typed, MapFile.MaxName);
            if (i.Caret != 0) _edit.Move(i.Caret, i.Ctrl, i.Shift);
            if (i.Home) _edit.Place(0, i.Shift);
            if (i.End) _edit.Place(_text.Length, i.Shift);
            if (i.Backspace || i.Erase || i.Caret != 0 || i.Home || i.End || !string.IsNullOrEmpty(i.Typed)) _blink = 0f;
            if (_typing == "search") Search(i.Escape ? "" : _text);
            if (_typing == "find") Find(i.Escape ? "" : _text);
            if (finding)
            {
                if (i.Escape) (_searching, _typing) = (false, null);
                else
                {
                    FindAll(_text);
                    if (i.Enter) Run(_foundAt);
                }
                return;
            }
            if (i.Escape) { if (_typing == HexField) DropMix(); _typing = null; }
            else if (i.Enter) StopTyping();
        }

        private void StopTyping()
        {
            if (_typing == null) return;
            string what = _typing;
            _typing = null;
            if (what == "all") _searching = false;
            if (what is "search" or "find" or "all") return;
            if (what == HexField) { SetHex(_text); return; }
            if (SetGroundField(what)) return;
            if (Fields.Contains(what)) { SetNumber(what); return; }
            if (what == "rename") { RenameMap(_text); return; }
            if (what == "maker") { SetMaker(_text); return; }
            if (what == "map") Map.Name = MapFile.CleanName(_text, Map.Name);
            else if (what == "item") { if (SelectedItem is { } item) item.Name = MapFile.CleanName(_text, "") is { Length: > 0 } own && own != Catalog.Get(item.Asset)?.Name ? own : null; }
            else if (what == "room" && SelectedRoom is { } room) room.Name = MapFile.CleanName(_text, room.Name);
            Done();
        }

        // ── Cameras and walking ─────────────────────────────────────────────────

        private void Look(CameraKind kind)
        {
            if (kind == Eye.Kind) return;
            if (kind == CameraKind.Walk)
            {
                Cancel();
                StopTyping();
                (_tool, HoverId) = (Tool.Select, 0);
                // In the chosen room, or else behind the truck, with the house in front.
                RoomData room = SelectedRoom ?? (SelectedItem is { } item ? Layout.RoomAt(Map, item) : null);
                Vector2 start = room == null ? BehindTruck : OpenPlace(room);
                Vector2 house = room != null || Map.Rooms.Count == 0 ? start : new Vector2(Map.Rooms.Average(r => r.MiddleX), Map.Rooms.Average(r => r.MiddleZ));
                Floor = room?.Floor ?? 0;
                Eye.Choose(kind, start, house);
            }
            else Eye.Choose(kind);
            Refloored();
        }

        private Vector2 OpenPlace(RoomData room)
        {
            var best = new Vector2(room.MiddleX, room.MiddleZ);
            float near = float.MaxValue;
            for (float x = room.X + 0.5f; x <= room.East - 0.45f; x += 0.25f)
                for (float z = room.Z + 0.5f; z <= room.North - 0.45f; z += 0.25f)
                {
                    float away = MathF.Abs(x - room.MiddleX) + MathF.Abs(z - room.MiddleZ);
                    if (away < near && !Blocked(x, z)) (best, near) = (new Vector2(x, z), away);
                }
            return best;
        }

        private void Walk(DrawList d, EditorInput i, float width)
        {
            WallPart door = _hit.Kind == HitKind.Part && _hit.Away < 3f ? Here.WallParts.FirstOrDefault(p => p.Id == _hit.Id && p.Kind is (WallKind.Door or WallKind.Closet)) : null;
            HoverId = door?.Id ?? 0;
            if (door != null && i.LeftDown && _dialog == Dialog.None)
            {
                if (!_open.Remove(door.Id)) _open.Add(door.Id);
                Changed();
            }
            d.Fill(width / 2f - 2f, High / 2f - 2f, 4f, 4f, door != null ? Accent : 0xFFFFFFC0);
            d.Fill(width / 2f - 330f, High - 46f, 660f, 32f, Theme.Glass, 6);
            d.Text(width / 2f - 330f, High - 46f, 660f, 32f, "WASD: walk   Click: open or close a door   Esc: build again", 16, Ink, Align.Middle);
        }

        /// <summary>Whether something stands in the way of a person at this place.</summary>
        private bool Blocked(float x, float z)
        {
            const float body = Cameras.BodyRadius;
            Area g = Layout.Ground;
            if (x < g.X0 + 1f || x > g.X1 - 1f || z < g.Z0 + 1f || z > g.Z1 - 1f) return true;
            bool In(float x0, float z0, float x1, float z1) => x > x0 - body && x < x1 + body && z > z0 - body && z < z1 + body;
            if (Floor == 0 && TruckPlace.Of(Map).Body is var truck && In(truck.X0, truck.Z0, truck.X1, truck.Z1)) return true;
            if (Surface(x, z) is not { } feet || MathF.Abs(feet - Eye.Feet) > StepUp) return true;
            foreach (Block b in _near) if (b.Kind == BlockKind.Wall && b.Y0 < 1f && In(b.X0, b.Z0, b.X1, b.Z1)) return true;
            foreach (WallPart p in Map.WallParts)
            {
                if (p.Floor != Floor || p.Kind is not (WallKind.Door or WallKind.Closet)) continue;
                float half = Layout.WidthOf(p) / 2f;
                bool Bar(float l0, float a0, float l1, float a1) => p.AlongZ ? In(p.Line + l0, p.At + a0, p.Line + l1, p.At + a1) : In(p.At + a0, p.Line + l0, p.At + a1, p.Line + l1);
                if (!_open.Contains(p.Id) && Bar(-0.05f, -half, 0.05f, half)) return true;
                if (p.Kind != WallKind.Closet) continue;
                float way = Layout.Sides(Map, p).high == null ? 1f : -1f, wide = Layout.ClosetWidth / 2f, deep = way * 0.7f;
                if (Bar(MathF.Min(deep, deep + way * 0.1f), -wide, MathF.Max(deep, deep + way * 0.1f), wide)
                    || Bar(MathF.Min(0f, deep), -wide - 0.05f, MathF.Max(0f, deep), -wide) || Bar(MathF.Min(0f, deep), wide, MathF.Max(0f, deep), wide + 0.05f)) return true;
            }
            foreach (ItemData item in Here.Items)
                if (!Hideout.Is(item) && !Stairs.Is(item) && !Handling.Goes(item) && item.Y < 1.5f && item.Y + Layout.SizeOf(item).height > 0.35f && (InOpening.MayBeAnywhere(item) ? Solid.Away(item, x, z) < body * 0.8f : Layout.Covers(item, x, z, body * 0.8f))) return true;
            return false;
        }
    }
}
