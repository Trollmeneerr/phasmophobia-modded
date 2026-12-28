using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>At the side: what is selected and can be changed about it, and what still has to be fixed.</summary>
    public sealed partial class EditorSession
    {
        private float _findScroll, _panelHigh, _moreAt = -1f;
        private Scrolling _panelScroll;
        private (int, bool, bool, bool, WallKind?) _panelOf;
        private string _choosing; // whose looks are all shown

        private float _pullFrom;

        private void PropertiesPanel(DrawList d, Ui ui, EditorInput i, float x0)
        {
            const float top = Top + Tab;
            float bottom = SettingsBottom;
            d.Fill(x0, Top, Right, bottom - Top, Panel);
            Head(d, x0, Top, Right, "inspect", "Inspector");
            ExpertSwitch(ui, x0);
            // What there is to choose scrolls when it is longer than its place; what has to be fixed stays below it.
            ListIssues();
            bool issues = Marks.IsOff(IssuesPart);
            float least = !issues ? 34f : _issues.Count == 0 && _issuesHidden == 0 ? 72f : MathF.Max(1f, MathF.Min(_issues.Count, 3)) * FindingH + 46f + (IssueTools ? 30f : 0f);
            float split = !issues ? bottom - least : MathF.Max(MathF.Min(Top + 420f, bottom - least), MathF.Min(top + _panelHigh + 10f, bottom - least));
            var about = (_selected != 0 ? _selected : _piece != null ? -1 : _tag >= 0 ? -2 : TruckChosen ? -3 : _tool == Tool.Paint ? -4 : 0, _roomLamps, _roomFill, _lampPictures, _newPart);
            if (about != _panelOf) (_panelOf, _panelScroll) = (about, default);
            ui.Scroll(x0, top, Right - 3f, split - top, _panelHigh, 80f, ref _panelScroll);
            float wasBottom = ui.Bottom;
            (ui.Above, ui.Bottom) = (top, split);
            d.Clip(x0, top, Right - 12f, split - top);
            float x = x0 + 14f, y = top + 10f - _panelScroll.At, w = Right - 32f;

            void Line(string text, uint color = 0) { d.Text(x, y, w, 21f, Ui.Cut(text, w, 13, false), 13, color == 0 ? Dim : color); y += 21f; }

            // The name of what is chosen, with its icon.
            void Title(string icon, string text)
            {
                d.Box(x, y, 32f, 32f, Theme.Deep, Theme.DeepEdge);
                d.Icon(x + 7f, y + 7f, 18f, icon, Theme.BlueText);
                if (text != null) { d.Text(x + 42f, y, w - 42f, 32f, Ui.Cut(text, w - 42f, 16, true), 16, Theme.Text, Align.Left, true); y += 40f; }
            }

            // Like a component in Unity: a bar that folds what is under it.
            bool Section(string icon, string text, bool shut = false)
            {
                bool open = Marks.IsOff(text) == shut, over = ui.Over(x0, y, Right - 12f, 28f);
                y += 4f;
                d.Fill(x0, y, Right - 12f, 28f, over ? Theme.Over : Theme.Line);
                d.Fill(x0, y, Right - 12f, 1f, Theme.Edge);
                d.Icon(x - 4f, y + 7f, 14f, open ? "down" : "right", Dim);
                d.Icon(x + 14f, y + 6f, 16f, icon, Theme.BlueText);
                d.Text(x + 37f, y, w - 40f, 28f, text, 13, Theme.Text, Align.Left, true);
                if (over && i.LeftDown) { StopTyping(); Marks.Switch(text); }
                y += open ? 37f : 28f;
                return open;
            }

            // What is seldom needed: closed until somebody opens it, and then it stays open.
            bool More()
            {
                bool was = Marks.IsOff(MorePart);
                float at = y;
                bool open = Section("more", MorePart, true);
                // Just opened: brought in sight, also when it is at the bottom. That can only when it is known how long it is.
                if (open && _moreAt == JustOpened) _moreAt = at + _panelScroll.At - top;
                else if (!was && Marks.IsOff(MorePart)) _moreAt = JustOpened;
                return open;
            }

            // The name can be pulled sideways, as in Unity; the value can be typed when there is a field for it.
            float Number(string text, string value, string field = null, uint axis = 0)
            {
                float change = 0f;
                string hold = field ?? text; // there can be more with the same name
                bool pulls = ui.Holds(hold), over = ui.Over(x, y, 112f, 28f);
                if (over && i.LeftDown && _act == Act.None) { StopTyping(); ui.Hold(hold); _pullFrom = i.X; }
                else if (pulls && (int)((i.X - _pullFrom) / PullStep) is var steps && steps != 0)
                {
                    change = steps;
                    _pullFrom += steps * PullStep;
                    (_sameStep, _pulled) = (_pulled, true);
                }
                if (axis != 0) d.Fill(x - 7f, y + 5f, 3f, 18f, axis, 1);
                d.Text(x, y, 112f, 28f, text, 13, pulls || over ? Theme.BlueText : Ink);
                if (pulls || over) d.Text(x + 74f, y, 34f, 28f, "<  >", 12, Theme.BlueText, Align.Right);
                if (field == null)
                {
                    d.Box(x + 114f, y, 122f, 28f, Panel, Theme.Line);
                    d.Text(x + 123f, y, 104f, 28f, value, 14, Theme.Text);
                }
                else TextField(d, ui, field, x + 114f, y, 122f, 28f, value);
                if (ui.Button(x + 240f, y, 32f, 28f, "-", false, true, Align.Middle, 0, 16)) { StopTyping(); change = -1f; }
                if (ui.Button(x + 276f, y, 32f, 28f, "+", false, true, Align.Middle, 0, 16)) { StopTyping(); change = 1f; }
                y += 32f;
                return _act == Act.None ? change : 0f;
            }

            bool Wide(string text, bool on = false, bool enabled = true, string icon = null, uint color = 0)
            {
                bool hit = ui.Button(x, y, w, 30f, text, on, enabled, Align.Middle, color, 13, icon);
                y += 35f;
                return hit && _act == Act.None;
            }

            if (SelectedRoom is { } room)
            {
                Title("room", null);
                TextField(d, ui, "room", x + 40f, y, w - 40f, 32f, room.Name);
                y += 41f;
                Buttons(true, true);
                int tab = _roomFill ? 2 : _roomLamps ? 1 : 0;
                if (ui.Button(x, y, 84f, 30f, "Room", tab == 0, true, Align.Middle, 0, 13, "room")) { StopTyping(); _roomLamps = _roomFill = false; }
                if (ui.Button(x + 89f, y, 133f, 30f, "Ceiling lamps", tab == 1, true, Align.Middle, 0, 13, "lamp")) { StopTyping(); (_roomLamps, _roomFill) = (true, false); }
                if (ui.Button(x + 227f, y, w - 227f, 30f, "Fill", tab == 2, true, Align.Middle, 0, 13, "item", "Let furniture and small things come by themselves")) { StopTyping(); _roomFill = true; }
                y += 36f;
                if (_roomFill) FillPart(d, ui, x, ref y, w, room);
                else if (_roomLamps)
                {
                    if (Section("lamp", "Lamps and light")) LampsOfRoom(d, ui, i, x, ref y, w, room, (text, value, field) => Number(text, value, field));
                }
                else
                {
                    if (Section("ruler", "Size and shape"))
                    {
                        float wide = Number("Width", $"{room.Width:0.00} m", "wide"), deep = Number("Depth", $"{room.Depth:0.00} m", "deep");
                        if (wide != 0f || deep != 0f) StepRoom(room, wide, deep);
                        if (Wide("Mirror (M)", icon: "mirror")) { StopTyping(); MirrorIt(); }
                    }
                    if (Section("paint", LooksPart))
                    {
                        int side = WhichWall(ui, x, ref y, w, room);
                        Choose(side < 0 ? "Walls" : WallNames[side], Looks.Walls, side < 0 ? room.Wall : room.WallOn(side), id => OwnWalls.Look(Map, room, side, id));
                        Colour(side >= 0 ? room.WallTintOn(side) : HasOwnTints(room) ? Several : room.WallTint, id => OwnWalls.Tint(Map, room, side, id));
                        Texture("wallSize", side < 0 ? TextureSize.Of(room.WallSize) : room.WallSizeOn(side), side < 0 && room.SideSizes != null);
                        if (side >= 0 && Wide("As the room", enabled: room.Sides?[side] != null || room.SideTints?[side] != null || room.SideSizes?[side] is > 0f, icon: "undo")) { StopTyping(); OwnWalls.AsRoom(Map, room, side); Done(); }
                        Choose("Floor", Looks.Grounds, room.Ground, id => room.Ground = id);
                        Colour(room.GroundTint, id => room.GroundTint = id);
                        Texture("groundSize", TextureSize.Of(room.GroundSize));
                        Choose("Ceiling", Looks.Ceilings, room.Ceiling ?? Looks.Ceilings[0].Id, id => room.Ceiling = id);
                        Colour(room.CeilingTint, id => room.CeilingTint = id);
                        Texture("ceilingSize", TextureSize.Of(room.CeilingSize));
                        if (Map.Rooms.Exists(r => r != room && r.Floor == room.Floor) && Wide("Same look for all rooms here", icon: "paint")) LookEverywhere(room);
                    }
                    if (Expert && More())
                    {
                        bool joined = Shape.IsJoined(Map, room);
                        if (joined) Line($"One of {Shape.Tiles(Map, room).Count} parts of this room.");
                        bool Shaping(int n, string text, bool on) => ui.Button(x + n * (w + 6f) / 3f, y, (w - 12f) / 3f, 30f, text, on, true, Align.Middle, 0, 13) && _act == Act.None;
                        if (Shaping(0, "Add a part", false)) AddPart(room);
                        if (Shaping(1, "Combine...", _tool == Tool.Join)) { StopTyping(); _tool = _tool == Tool.Join ? Tool.Select : Tool.Join; }
                        if (joined && Shaping(2, "Split off", false)) { StopTyping(); SplitOff(room); }
                        y += 36f;
                        FloorButtons(ui, x, ref y, w);
                        if (Wide("Save this room as a preset", icon: "save")) SaveRoom(room);
                    }
                }
            }
            else if (SelectedItem is { } item)
            {
                Asset asset = Catalog.Get(item.Asset);
                Title(Wiring.IsLamp(item.Asset) ? "lamp" : Barrier.Is(item) ? "barrier" : Hideout.Is(item) ? "closet" : "item", null);
                TextField(d, ui, "item", x + 40f, y, w - 128f, 32f, NameOf(item));
                if (ui.Button(x + w - 82f, y, 82f, 32f, item.Locked ? "Locked" : "Lock", item.Locked, true, Align.Middle, 0, 13, item.Locked ? "lock" : "unlock", "Clicks in the picture go past a locked thing") && _act == Act.None) SetLock(!item.Locked);
                y += 38f;
                if (_also.Count > 0) Line($"{_also.Count + 1} things together", Accent);
                if (asset?.Hides == true) Line(AssetList.UseOf(asset));
                else if (Works.IsBand(item.Asset)) { FindBand(item); Line(_bandText, _bandJoined ? Good : Dim); }
                else if (Works.Text(item.Asset) is { } does) Line(does, Good);
                y += 4f;
                Buttons(true, true);
                HandlingPart(d, ui, i, x, ref y, w, item);
                if (_also.Count == 0 && TableSet.Can(item) && CanLayAgain(item) is var again && Wide(again ? "Another set" : "Lay the table", icon: again ? "turn" : "add")) LayTable(item, again);
                if (CanGroup && Wide("Save as group", icon: "save")) SaveGroup();
                bool barrier = Barrier.IsBox(item);
                if (Hideout.Is(item) && Section("closet", "Hiding spot")) HideoutPart(d, ui, x, ref y, w, item);
                if (item.Hide != 0 && Section("closet", "Part of a hiding spot")) HidePart(d, ui, x, ref y, w, item);
                if (Expert && _also.Count > 0 && Section("ruler", "Line them up")) LinePart(ui, x, ref y, w);
                if (Barrier.Is(item) && Section("barrier", "Invisible wall")) BarrierPart(item);
                if (Hideout.Is(item) && Section("ruler", "Size of the outline")) BoxPart(item);
                if (!Expert && !barrier && !Stairs.Is(item) && Section("ruler", "Size"))
                {
                    float size = Number("Size", $"{item.Size * 100f:0} %", "size");
                    if (size != 0f) ChangeItem((o, others) => Placing.Resize(Map, others, o, MathF.Round(o.Size * 20f + size) / 20f));
                }
                if (Expert && Section("move", "Place and size"))
                {
                    // From the west and south walls of its room, like the numbers in the files of ready-made rooms.
                    var (left, low) = CornerOf(item);
                    float east = Number("From west", $"{item.X - left:0.00} m", "x", Theme.AxisX), north = Number("From south", $"{item.Z - low:0.00} m", "z", Theme.AxisY), up = Number("Height", $"{item.Y:0.00} m", "height", Theme.AxisZ),
                        turn = Number("Angle", $"{item.Angle:0.#}", "angle"), size = barrier ? 0f : Number("Size", $"{item.Size * 100f:0} %", "size");
                    if (east != 0f || north != 0f) ChangeItem((o, _) => (o.X, o.Z) = (o.X + east * 0.05f, o.Z + north * 0.05f));
                    if (up != 0f) Raise(up * 0.05f);
                    if (turn != 0f) TurnItem(MathF.Round(item.Angle / 15f + turn) * 15f);
                    if (size != 0f) ChangeItem((o, others) => Placing.Resize(Map, others, o, MathF.Round(o.Size * 20f + size) / 20f));
                }
                if (HasSlots(item) && Section("item", SlotsPart)) SlotsOf(d, ui, i, x, ref y, w, item);
                if (Wiring.IsLamp(item.Asset) && Section("lamp", "Light")) LightOf();
                if (Expert && !barrier && Section("paint", "Colour")) Colour(item.Tint, id => { foreach (ItemData o in Chosen()) if (!Barrier.IsBox(o)) o.Tint = id; });
                if (item.Hide == 0 && Hideout.CantJoin(item) == null && Section("closet", "Hiding"))
                    if (Wide("Make hiding spot", icon: "add")) MakeHideout();
                bool alike = Alike.To(item.Asset).Count > 1;
                if (!Expert && alike && Section("item", "Another one like it")) AlikePart(d, ui, i, x, ref y, w, item);
                if (Expert && More())
                {
                    if (asset != null) { var (sw, sh, sd) = Layout.SizeOf(item); Line($"{sw:0.00} x {sd:0.00} m, {sh:0.00} m high"); }
                    y += 3f;
                    bool Pair(int n, int of, string text) { float bw = (w - (of - 1) * 6f) / of; return ui.Button(x + n * (bw + 6f), y, bw, 30f, text, false, true, Align.Middle, 0, 13) && _act == Act.None; }
                    if (Pair(0, 3, "Against wall")) { StopTyping(); ChangeItem((o, others) => { if (!Placing.ToWall(Map, others, o)) Say("There is no wall beside it", true); }); }
                    if (Pair(1, 3, "Face room")) { StopTyping(); ChangeItem((o, _) => { if (!Placing.FaceRoom(Map, o)) Say("It isn't in a room", true); }); }
                    if (Pair(2, 3, "Mirror (M)")) { StopTyping(); MirrorIt(); }
                    y += 35f;
                    if (Pair(0, 4, "+45")) { StopTyping(); TurnItem(item.Angle + 45f); }
                    if (Pair(1, 4, "+90")) { StopTyping(); TurnItem(item.Angle + 90f); }
                    if (Pair(1, 2, asset?.Stands is Stands.Wall or Stands.Ceiling ? "Usual height" : "On floor/table")) { StopTyping(); ChangeItem((o, others) => Placing.PutDown(others, o)); }
                    y += 36f;
                    FloorButtons(ui, x, ref y, w);
                    if (alike) { d.Text(x, y, w, 22f, "Another one like it", 13, Theme.Text, Align.Left, true); y += 24f; AlikePart(d, ui, i, x, ref y, w, item); }
                }

                void LightOf()
                {
                    float bright = Number("Brightness", $"{item.Glow.Times * 100f:0} %");
                    if (bright != 0f) { foreach (ItemData lamp in Chosen().Where(o => Wiring.IsLamp(o.Asset))) lamp.Bright = Brighter(lamp.Bright, bright); Done(); }
                    Tints(d, ui, i, x, ref y, "Its own", item.Colour, id => { foreach (ItemData lamp in Chosen().Where(o => Wiring.IsLamp(o.Asset))) lamp.Colour = id; });
                    if (Expert) ControlOf();
                    if (Wiring.IsCeilingLamp(item.Asset)) ChangeLamp(d, ui, i, x, ref y, w, item);
                }

                // Which switches it listens to.
                void ControlOf()
                {
                    LampControl now = item.Asset == Wiring.Always && item.Control == LampControl.Room ? LampControl.Own : item.Control;
                    var ways = new[] { (LampControl.Room, "Room's switch"), (LampControl.Own, "Own click"), (LampControl.Switches, "Switches...") }.Where(c => c.Item1 != LampControl.Room || item.Asset != Wiring.Always).ToArray();
                    float bw = (w - (ways.Length - 1) * 6f) / ways.Length;
                    for (int n = 0; n < ways.Length; n++)
                        if (ui.Button(x + n * (bw + 6f), y, bw, 30f, ways[n].Item2, now == ways[n].Item1, true, Align.Middle, 0, 13) && _act == Act.None) { StopTyping(); SetControl(item, ways[n].Item1); }
                    y += 33f;
                    Line(LinkText(), _tool == Tool.Link ? Accent : Dim);
                }
            }
            else if (TruckChosen)
            {
                Title("truck", "Truck");
                EnvironmentPart(d, ui, x, ref y, w);
            }
            else if (_newPart == WallKind.Door)
            {
                Title("door", "New door");
                DoorChoice(d, ui, i, x, ref y, w, SelectedPart);
                if (Expert) Paintbox(d, ui, i, x, ref y, ref _doorTint); // the one on the mouse takes it in the next picture
            }
            else if (_newPart == WallKind.Switch)
            {
                Title("switch", "New light switch");
                SwitchChoice(d, ui, i, x, ref y, w, SelectedPart);
            }
            else if (_newPart == WallKind.Breaker)
            {
                Title("breaker", "New fuse box");
                BreakerChoice(d, ui, i, x, ref y, w, SelectedPart);
            }
            else if (_newPart == WallKind.Window)
            {
                Title("window", "New window");
                WindowChoice(d, ui, i, x, ref y, w, SelectedPart);
                if (Section("curtain", "Curtain")) CurtainChoice(d, ui, i, x, ref y, w, SelectedPart);
            }
            else if (SelectedPart is { } part)
            {
                Title(IconOf(part.Kind), MapCheck.NameOf(part.Kind));
                if (part.Kind == WallKind.Switch) Line(LinkText());
                else if (part.Kind == WallKind.Open) Line("Remove this to put the wall back.");
                Buttons(true, part.Kind is WallKind.Door or WallKind.Window || Layout.Hangs(part.Kind));
                if (part.Kind == WallKind.Window)
                {
                    if (Section("ruler", "Size"))
                    {
                        WindowSize size = Windows.SizeOf(part);
                        float wider = Number("Width", $"{size.Width:0.00} m"), higher = Number("Height", $"{size.Height:0.00} m"), up = Number("Above floor", $"{size.Sill:0.00} m");
                        if (wider != 0f || higher != 0f || up != 0f) SizeWindow(part, new WindowSize(size.Width + wider * WindowStep, size.Height + higher * WindowStep, size.Sill + up * WindowStep));
                    }
                    if (Section("window", "Window")) WindowChoice(d, ui, i, x, ref y, w, part);
                    if (Section("curtain", "Curtain")) CurtainChoice(d, ui, i, x, ref y, w, part);
                    if (Expert && More())
                    {
                        if (Wide("Inside out", part.Back, icon: "window")) { StopTyping(); TurnWindowAround(part); }
                        if (Wide("Mirror (M)", part.Mirror, icon: "mirror")) { StopTyping(); MirrorIt(); }
                        if (Wide("Size as in the game", enabled: part.Width + part.Height + part.Sill > 0f)) SizeWindow(part, Windows.Usual(part));
                    }
                }
                if (Layout.CanWiden(part.Kind) && Section("ruler", "Size"))
                {
                    float wider = Number("Width", $"{Layout.WidthOf(part):0.0} m"), higher = part.Kind == WallKind.Passage ? Number("Height", $"{Layout.HeightOf(part):0.0} m") : 0f;
                    if (wider != 0f || higher != 0f) SizePart(part, wider, higher);
                    if (part.Kind == WallKind.Open && Wide("As wide as the whole wall")) SizePart(part, Layout.MaxRoom / 0.2f, 0f);
                }
                if (part.Kind == WallKind.Door && Section("door", "Door"))
                {
                    if (Expert && !Doors.IsEven(part) && Wide("Hinge on the other side (M)", part.Mirror, icon: "mirror")) { StopTyping(); MirrorIt(); }
                    DoorChoice(d, ui, i, x, ref y, w, part);
                }
                if (part.Kind == WallKind.Door && Expert && Section("paint", "Colour")) Colour(part.Tint, id => part.Tint = _doorTint = id);
                if (part.Kind == WallKind.Closet && Section("paint", "Colour of its doors")) Colour(part.Tint, id => part.Tint = id, true);
                if (part.Kind == WallKind.Closet && Section("closet", "Inside")) InsidePart(part);
                if (part.Kind == WallKind.Breaker && Section("breaker", "Fuse box")) BreakerChoice(d, ui, i, x, ref y, w, part);
                if (part.Kind == WallKind.Switch && Section("switch", "Light switch"))
                {
                    if (Expert)
                    {
                        float high = Number("Height", $"{Layout.HeightOfSwitch(part):0.00} m", "hang");
                        if (high != 0f) SetSwitchHeight(part, Layout.HeightOfSwitch(part) + high * SwitchStep);
                    }
                    SwitchChoice(d, ui, i, x, ref y, w, part);
                }
                if (part.Kind == WallKind.Switch && Section("lamp", "Lamps"))
                {
                    if (Expert && Wide(_tool == Tool.Link ? "Ready" : "Choose its lamps", _tool == Tool.Link)) { if (_tool == Tool.Link) _tool = Tool.Select; else _tool = Tool.Link; }
                    if (Wide("Add another switch", icon: "add")) HangPart(WallKind.Switch);
                }
            }
            else if (_tag >= 0 && _tag < Spots().Count) SpotPanel();
            else if (_piece is { } piece)
            {
                Title("tree", Surroundings.Piece(piece.Asset).Name);
                Buttons(true, true);
            }
            else if (_tool == Tool.Paint) PaintPart(d, ui, i, x, ref y, w);
            else
            {
                Title("map", Map.Name);
                int rooms = Map.Rooms.Count(r => r.PartOf == 0);
                Line($"{rooms} {(rooms == 1 ? "room" : "rooms")}, {Map.Rooms.Sum(r => r.Width * r.Depth):0} m2, {Map.Items.Count} pieces of furniture");
                Line($"{Map.WallParts.Count(p => p.Kind == WallKind.Door)} doors, {Hiding.Count(Map)} hiding places");
                CountMap();
                // Numbers for tinkerers; everybody sees the limit when it comes near.
                if (Expert || _views > MapCheck.MaxViews * 0.8f) Line($"{_views} of {MapCheck.MaxViews} network IDs");
                if (Expert) Line(_blockText);
                y += 3f;
                if (Map.Rooms.Count > 0 && Wide("Fill all empty rooms", icon: "item")) FillAll();
                if (Map.Rooms.Count > 0 && Wide("Mirror the house", icon: "mirror")) MirrorHouse();
                if (Map.Rooms.Count > 0 && Wide("Save all rooms as presets", icon: "save")) SaveAllRooms();
                if (_savedAs != null && Wide("Older versions...", icon: "undo")) { ShowOlder(_savedAs); }
                if (Section("list", "How full it is", true)) BudgetPart(ui, x, ref y, w, text => Line(text));
                if (Section("lamp", "Light"))
                {
                    float whole = Number("Brightness", $"{RoomLight.Whole(Map) * 100f:0} %");
                    if (whole != 0f) { Map.Bright = MathF.Round(Math.Clamp(RoomLight.Whole(Map) + whole * 0.05f, RoomLight.LeastWhole, RoomLight.MostWhole) * 20f) / 20f is var all && all == RoomLight.UsualWhole ? null : all; Done(); }
                    float night = Number("Night light", $"{(Map.Night ?? RoomLight.UsualNight) * 100f:0} %");
                    if (night != 0f) { Map.Night = MathF.Round(Math.Clamp((Map.Night ?? RoomLight.UsualNight) + night * 0.05f, 0f, RoomLight.MostNight) * 20f) / 20f is var left && left == RoomLight.UsualNight ? null : left; Done(); }
                    y += 3f;
                    NightButton(ui, x, ref y, w);
                }
                if (Section("ghost", "Cursed items"))
                {
                    if (Wide(SpotsShown ? "Hide the cursed items" : "Cursed items: show and move", SpotsShown)) ShowSpots(!SpotsShown);
                    if (SpotsShown) SpotList();
                }
                if (Section("house", "Outside of the house"))
                {
                    Choose("Outer walls", Looks.Shells, Map.Shell ?? "", id => { Map.Shell = id == "" ? null : id; if (id == "") Map.ShellSize = 0f; });
                    if (Map.Shell != null) Texture("shellSize", TextureSize.Of(Map.ShellSize));
                    var (roof, tiles) = Roof.Parts(Map.Roof);
                    Choose("Roof", Looks.RoofKinds, roof, id => Map.Roof = id == "" ? null : id is Roof.Flat ? id : $"{id} {tiles}");
                    if (roof is Roof.Hip or Roof.Gable) Choose("Tiles", Looks.RoofTiles, tiles, id => Map.Roof = $"{roof} {id}");
                }
                if (Section("tree", "Surroundings"))
                {
                    for (int n = 0; n < Surroundings.All.Length; n++)
                    {
                        Data.Theme theme = Surroundings.All[n];
                        float half = (w - 6f) / 2f;
                        if (ui.Button(x + n % 2 * (half + 6f), y + n / 2 * 29f, half, 26f, theme.Name, Surroundings.Get(Map.Surroundings) == theme, true, Align.Middle, 0, 13) && _act == Act.None && Surroundings.Get(Map.Surroundings) != theme) { Surroundings.Choose(Map, theme.Id); Done(); }
                    }
                    y += (Surroundings.All.Length + 1) / 2 * 29f + 5f;
                    if (Surroundings.Get(Map.Surroundings) != Surroundings.None)
                    {
                        float plants = Number("Plants", $"{(Map.Plants ?? 1f) * 100f:0} %");
                        if (plants != 0f) { Map.Plants = Math.Clamp(MathF.Round(((Map.Plants ?? 1f) + plants * 0.25f) * 4f) / 4f, 0f, Surroundings.MostPlants) is var many && many == 1f ? null : many; Done(); }
                    }
                    EnvironmentPart(d, ui, x, ref y, w);
                    if (Wide(_garden ? "Ready with the garden" : "Change trees and garden", _garden, icon: "tree")) { StopTyping(); OpenGarden(!_garden); }
                    if (_garden) { Line("Click anything around the house, also a house or"); Line("mountain, to move or remove it."); Line(NewOnesBelow); }
                    if (Map.Without is { Count: > 0 } gone && Wide($"Put back what I took away ({gone.Count})")) { Map.Without = null; Done(); }
                }
            }

            _panelHigh = y + _panelScroll.At - top + 4f;
            if (_pickerLow > 0f) { _panelScroll.To = MathF.Max(_panelScroll.To, _panelScroll.At + _pickerLow - split); _pickerLow = 0f; }
            if (_moreAt >= 0f) (_panelScroll.To, _moreAt) = (_moreAt, -1f);
            d.Unclip();
            (ui.Above, ui.Bottom) = (float.MinValue, wasBottom);
            ToFix(d, ui, i, x0, split, bottom);

            // Only for experts, so that the usual settings stay short.
            void Colour(string now, Action<string> set, bool easy = false, [CallerLineNumber] int box = 0)
            {
                if (!Expert && !easy || !Paintbox(d, ui, i, x, ref y, ref now, box) || _act is not (Act.None or Act.Mix)) return;
                set(now);
                Done();
            }

            void Texture(string field, float now, bool differ = false)
            {
                if (!Expert) return;
                float steps = Number("Texture size", differ ? "different" : $"{now * 100f:0} %", field);
                if (steps != 0f) SetTexture(field, TextureSize.Next(now, steps));
            }

            // Of a closet: as its room, until something else is chosen.
            void InsidePart(WallPart closet)
            {
                var now = Layout.InsideOf(Map, closet);
                Choose("Inside walls", Looks.Walls, now.Wall, id => closet.InWall = id);
                Colour(now.WallTint, id => TintWall(closet, id));
                Texture("inWallSize", Layout.SizesIn(Map, closet).wall);
                Choose("Inside floor", Looks.Grounds, now.Ground, id => closet.InGround = id);
                Colour(now.GroundTint, id => TintGround(closet, id));
                Texture("inGroundSize", Layout.SizesIn(Map, closet).ground);
                if (!Wide("Same as the room", enabled: (closet.InWall ?? closet.InWallTint ?? closet.InGround ?? closet.InGroundTint) != null || closet.InWallSize + closet.InGroundSize > 0f, icon: "undo")) return;
                StopTyping();
                (closet.InWall, closet.InWallTint, closet.InGround, closet.InGroundTint) = (null, null, null, null);
                closet.InWallSize = closet.InGroundSize = 0f;
                Done();
            }

            void BoxPart(ItemData wall)
            {
                float[] box = Barrier.BoxOf(wall);
                float wide = Number("Width", $"{box[0]:0.0#} m", "box0"), high = Barrier.Is(wall) || Expert ? Number("How high", $"{box[1]:0.0#} m", "box1") : 0f, deep = Number(Barrier.Is(wall) ? "Thickness" : "Depth", $"{box[2]:0.0#} m", "box2");
                if (wide != 0f || high != 0f || deep != 0f) SizeBarrier(box[0] + wide * 0.1f, box[1] + high * 0.1f, box[2] + deep * 0.1f);
            }

            void BarrierPart(ItemData wall)
            {
                BoxPart(wall);
                d.Text(x, y, w, 22f, "It stops", 13, Ink);
                y += 24f;
                for (int n = 0; n < Barrier.Ways.Length; n++)
                {
                    var (id, name) = Barrier.Ways[n];
                    float bw = (w - 12f) / 3f;
                    if (ui.Button(x + n * (bw + 6f), y, bw, 30f, name, wall.Stops == id, true, Align.Middle, 0, 13) && _act == Act.None) { StopTyping(); foreach (ItemData o in Chosen().Where(o => o.Asset == Catalog.Barrier)) o.Stops = id; Done(); }
                }
                y += 35f;
                Line("You only see it here, not in a match.");
                y += 4f;
            }

            void SpotPanel()
            {
                CursedSpot spot = Spots()[_tag];
                Title("ghost", spot.Kind.Name);
                Line(spot.Own ? "You chose this place." : "This place was chosen by itself.");
                Line("The game decides which cursed item is there.");
                if (spot.Kind.Id == Cursed.Circle) Line($"It needs {Layout.CircleRadius:0.0} m around it: {spot.Free:0.0} m free.", spot.Free < Layout.CircleRadius ? Doubt : Dim);
                y += 6f;
                if (ui.Button(x, y, (w - 6f) / 2f, 32f, "Move (G)", false, true, Align.Middle, 0, 13, "move") && _act == Act.None) StartMove(false);
                if (ui.Button(x + (w + 6f) / 2f, y, (w - 6f) / 2f, 32f, "Turn (R)", false, true, Align.Middle, 0, 13, "turn") && _act == Act.None) StartTurn();
                y += 38f;
                if (Wide("By itself again", enabled: spot.Own) && _act == Act.None) ResetTag();
                y += 6f;
                SpotList();
            }

            void SpotList()
            {
                List<CursedSpot> spots = Spots();
                for (int n = 0; n < spots.Count; n++)
                {
                    if (ui.Button(x, y, w, 26f, spots[n].Kind.Name + (spots[n].Own ? ": your place" : ": by itself"), _tag == n, true, Align.Left, 0, 13) && _act == Act.None)
                    {
                        StopTyping();
                        _selected = 0;
                        if (spots[n].Floor != Floor) GoTo(spots[n].Floor);
                        LetGo();
                        _tag = n;
                        Eye.Show(spots[n].X, spots[n].Z, 6f);
                    }
                    y += 29f;
                }
                if (spots.Count == 0) return;
                y += 4f;
                if (spots.Exists(s => !s.Own) && Wide("Keep them all where they are now")) KeepSpots(true);
                if (Map.Places != null && Wide("All by themselves again")) KeepSpots(false);
                y += 6f;
            }

            void Choose(string text, LookData[] looks, string now, Action<string> set)
            {
                const float side = 36f;
                bool few = looks.Length <= 7, open = few || _choosing == text;
                LookData chosen = looks.FirstOrDefault(l => l.Id == now), over = null;
                float ty = y;
                if (!few)
                {
                    if (chosen != null) Swatch(d, chosen, x, y, 30f);
                    if (ui.Button(x + w - 74f, y, 74f, 30f, open ? "Fold" : "Change", open, true, Align.Middle, 0, 13)) _choosing = open ? null : text;
                }
                y += few ? 24f : 35f;
                if (open)
                {
                    int perRow = (int)((w + 4f) / (side + 4f));
                    for (int n = 0; n < looks.Length; n++)
                    {
                        float bx = x + n % perRow * (side + 4f), by = y + n / perRow * (side + 4f);
                        Swatch(d, looks[n], bx, by, side);
                        bool at = ui.Over(bx, by, side, side);
                        if (looks[n] == chosen || at) d.Outline(bx, by, side, side, looks[n] == chosen ? 3f : 2f, looks[n] == chosen ? Accent : 0xFFFFFFFFu);
                        if (!at) continue;
                        over = looks[n];
                        if (!i.LeftDown || _act != Act.None) continue;
                        set(looks[n].Id);
                        Done();
                    }
                    y += (looks.Length + perRow - 1) / perRow * (side + 4f) + 4f;
                }
                string name = $"{text}: {(over ?? chosen)?.Name ?? now}";
                float room = few ? w : w - 118f;
                d.Text(few ? x : x + 38f, ty, room, few ? 22f : 30f, Ui.Cut(name, room, 13, false), 13, over != null ? Accent : Ink);
            }

            void Buttons(bool copy, bool turn)
            {
                // As wide as their words ask for, and together the whole width.
                int count = 2 + (turn ? 1 : 0) + (copy ? 1 : 0);
                float Need(string text) => Ui.Wide(text, 13, false) + 24f;
                float bx = x, spare = (w - (count - 1) * 5f - Need("Move") - Need("Remove") - (turn ? Need("Turn") : 0f) - (copy ? Need("Copy") : 0f)) / count;
                bool Next(string text, string icon, string tip, uint color = 0) { float bw = Need(text) + spare; bool hit = ui.Button(bx, y, bw, 32f, text, false, true, Align.Middle, color, 13, icon, tip); bx += bw + 5f; return hit && _act == Act.None; }
                if (Next("Move", "move", "Move it with the mouse (G)")) StartMove(false);
                if (turn && Next("Turn", "turn", "Turn it with the mouse (R)")) StartTurn();
                if (copy && Next("Copy", "copy", "Another one on the mouse (Ctrl+D)")) Duplicate();
                if (Next("Remove", "remove", "Take it away (T or Delete)", Bad)) Delete();
                y += 39f;
            }
        }

        private const string MorePart = "More";
        private const float JustOpened = -2f;
        private static readonly string NewOnesBelow = $"New ones are below, in \"{Catalog.OutsideGroup}\".";
        private const float PullStep = 8f, FindingH = 34f;

        private static string IconOf(WallKind kind) => kind switch { WallKind.Door => "door", WallKind.Passage => "passage", WallKind.Window => "window", WallKind.Open => "nowall", WallKind.Closet => "closet", WallKind.Switch => "switch", _ => "breaker" };

        /// <summary>The number fields of an item, and how high a light switch hangs.</summary>
        private static readonly string[] Fields = { "x", "z", "height", "angle", "size", "box0", "box1", "box2", "hang", "wide", "deep", "wallSize", "groundSize", "ceilingSize", "inWallSize", "inGroundSize", "shellSize" };

        private (float x, float z) CornerOf(ItemData item) => Layout.RoomAt(Map, item) is { } room ? (room.X, room.Z) : (0f, 0f);

        /// <summary>The width or depth of a room was typed. Close to another room its wall goes onto that one's, so it can differ a little.</summary>
        private void TypeSize(string field)
        {
            string text = _text.Replace(',', '.').Trim(' ', 'm');
            if (text == "" || SelectedRoom is not { } room) return;
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value)) { Say($"\"{_text}\" isn't a number", true); return; }
            float asked = value;
            value = Math.Clamp(MathF.Round(value * 100f) / 100f, Layout.MinRoom, Layout.MaxRoom);
            int id = room.Id;
            _messageTime = 0f;
            SizeRoom(room, field == "wide" ? value : null, field == "deep" ? value : null);
            if (_messageTime > 0f && _messageBad || Map.Rooms.FirstOrDefault(r => r.Id == id) is not { } now) return;
            float got = field == "wide" ? now.Width : now.Depth;
            if (MathF.Abs(asked - value) > 0.006f) Say($"A room is {Layout.MinRoom:0.0} to {Layout.MaxRoom:0} m, from wall to wall");
            else if (MathF.Abs(got - value) > 0.006f) Say($"It is {got:0.00} m now: its wall went onto that of the room beside it");
        }

        /// <summary>How big a pattern is was typed, in percents.</summary>
        private void TypeTexture(string field)
        {
            string text = _text.Replace(',', '.').Trim(' ', '%');
            if (text == "" || text == "different") return;
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value)) { Say($"\"{_text}\" isn't a number", true); return; }
            float size = TextureSize.Clean(MathF.Max(value / 100f, TextureSize.Least));
            SetTexture(field, size);
            if (MathF.Abs(size * 100f - value) > 0.6f) Say($"A texture is {TextureSize.Least * 100f:0} to {TextureSize.Most * 100f:0} % of its usual size");
        }

        private void SetTexture(string field, float size)
        {
            if (_act != Act.None) return;
            if (field == "shellSize") Map.ShellSize = TextureSize.Whole(size);
            else if (SelectedRoom is { } room)
            {
                if (field == "wallSize") OwnWalls.Size(Map, room, _wallSideOf == room.Id ? _wallSide : -1, size);
                else if (field == "groundSize") room.GroundSize = TextureSize.Whole(size);
                else if (field == "ceilingSize") room.CeilingSize = TextureSize.Whole(size);
                else return;
            }
            else if (SelectedPart is { Kind: WallKind.Closet } closet)
            {
                // As its room again when that has the same.
                if (field == "inWallSize") { closet.InWallSize = 0f; if (Layout.SizesIn(Map, closet).wall != size) closet.InWallSize = size; }
                else if (field == "inGroundSize") { closet.InGroundSize = 0f; if (Layout.SizesIn(Map, closet).ground != size) closet.InGroundSize = size; }
                else return;
            }
            else return;
            Done();
        }

        /// <summary>What was typed in a number field; a comma is fine too.</summary>
        private void SetNumber(string field)
        {
            if (field is "wide" or "deep") { TypeSize(field); return; }
            if (field.EndsWith("Size")) { TypeTexture(field); return; }
            string text = _text.Replace(',', '.').Trim(' ', '%', 'm');
            if (text == "" || (field == "hang" ? SelectedPart is not { Kind: WallKind.Switch } : SelectedItem == null)) return;
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value)) { Say($"\"{_text}\" isn't a number", true); return; }
            value = Math.Clamp(value, -10000f, 10000f);
            if (field == "hang") SetSwitchHeight(SelectedPart, value);
            else if (field == "angle") TurnItem(value);
            else if (field.StartsWith("box"))
            {
                float[] box = Barrier.BoxOf(SelectedItem);
                box[field[3] - '0'] = value;
                SizeBarrier(box[0], box[1], box[2]);
            }
            else ChangeItem((item, others) =>
            {
                if (field == "x") item.X = CornerOf(item).x + value;
                else if (field == "z") item.Z = CornerOf(item).z + value;
                else if (field == "height") item.Y = Math.Clamp(value, 0f, Layout.Height - 0.1f);
                else Placing.Resize(Map, others, item, value / 100f);
            });
        }

        /// <summary>To another angle, but not into the wall it stands against.</summary>
        private void TurnItem(float angle)
        {
            if (_also.Count == 0) { TurnOne(angle); return; }
            // Several things turn together around their middle, as with the ring.
            if (SelectedItem is not { } item || _act != Act.None || IsLocked()) return;
            List<ItemData> along = With(Map.Items, item);
            float by = MathF.IEEERemainder(angle - item.Angle, 360f);
            if (along.Exists(Stairs.Is) || Stairs.Is(item)) by = MathF.Round(by / 90f) * 90f;
            TurnAll(along, item, MiddleOf(Map.Items), by);
            Done();
        }

        private void TurnOne(float angle) => ChangeItem((item, others) =>
        {
            Hold at = Placing.HeldAs(Map, others, item).At;
            item.Angle = Layout.Degrees(angle);
            if (Placing.WallOf(Map, at, item) is { } wall) Placing.Flush(item, wall, wall.Along(item.X, item.Z));
        });

        /// <param name="only">Only this is added, for the "next step" card; null: all that is missing.</param>
        private void FinishForMe(Need? only = null, int room = 0)
        {
            Cancel();
            var added = Helper.Finish(Map, only, room);
            Done();
            bool left = _findings.Any(f => f.Fault);
            if (only != null) Say(added.Count == 0 ? "I can't do this one for you: see the list on the right" : "Added: " + string.Join(", ", added), added.Count == 0);
            else Say(added.Count == 0 ? (left ? "I can't fix the rest: see the list on the right" : "Nothing is missing") : "Added: " + string.Join(", ", added), added.Count == 0 && left);
        }

        private void SaveRoom(RoomData room)
        {
            StopTyping();
            Cancel();
            try
            {
                MapData preset = Presets.FromRoom(Map, room);
                string name = preset.Name;
                for (int n = 2; _rooms.Exists(preset.Name) || Presets.Rooms.Any(r => r.Name == preset.Name); n++) preset.Name = $"{name} ({n})";
                _rooms.Save(preset);
                (_ownRooms, _group, _search, _folded) = (null, OwnGroup, "", false);
                Say($"\"{preset.Name}\" is now with \"My rooms\" below");
            }
            catch (Exception ex) { Say("Saving the room failed: " + ex.Message, true); }
        }

        /// <summary>Every room gets a preset with its name and that of the map; those of the last time are replaced.</summary>
        private void SaveAllRooms()
        {
            StopTyping();
            Cancel();
            int saved = 0;
            string problem = null;
            foreach (MapData preset in Presets.AllRooms(Map))
            {
                try { _rooms.Save(preset); saved++; }
                catch (Exception ex) { problem ??= $"{preset.Name}: {ex.Message}"; }
            }
            (_ownRooms, _group, _search, _folded, _cardScroll) = (null, OwnGroup, "", false, default);
            if (problem != null) Say($"{saved} room(s) saved, but not all: {problem}", true);
            else Say($"{saved} room(s) saved. They are with \"My rooms\" below");
        }
    }
}
