using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// Everything in the map as a tree, like Unity's hierarchy: rooms with their doors and furniture, and furniture as a folder with
    /// what stands on it. Those folders are only for looking: they aren't in the map file. The game's systems are only named.
    /// </summary>
    public sealed partial class EditorSession
    {
        private readonly HashSet<int> _closed = new(); // rooms whose rows are folded away
        private readonly HashSet<int> _unfolded = new(); // furniture whose things are shown
        private readonly Folders _folders = new();
        private float _treeScroll;
        private List<Row> _tree;
        private (int edits, int floor, int closed, string find) _treeOf;
        private string _find = "";
        private int _foldings;
        /// <summary>Another number after every change of the map, but not when only the camera moved.</summary>
        private int _edits;

        private readonly record struct Row(int Id, int Deep, string Text, string Icon, bool Folds, bool Locked, bool Held = false, string Count = null, bool Open = false, string Asset = null);
        /// <summary>A row while something is searched for: found by its text and by what the thing is, not by its room or colour.</summary>
        private sealed record Named(Row Row, string Plain, string[] TagWords) : ISearched { public string Find => Plain; public string[] MoreWords => Array.Empty<string>(); }
        /// <summary>The row of the truck; it isn't in the map with the others.</summary>
        private const int TruckRow = int.MinValue;

        private float _treeAt;
        private const float WhileMoving = 0.25f;

        /// <summary>Made again only after something changed: a big house has hundreds of rows. While something moves that is every picture, so then only now and then.</summary>
        private List<Row> Rows()
        {
            if (_tree != null && _treeOf == (_edits, Floor, _foldings, _find)) return _tree;
            if (_tree != null && _act is Act.Move or Act.Turn && _treeOf.closed == _foldings && _treeOf.find == _find && _time - _treeAt < WhileMoving) return _tree;
            _treeAt = _time;
            _treeOf = (_edits, Floor, _foldings, _find);
            _tree = MakeRows();
            if (_find != "") _tree = Found(_tree, _find);
            return _tree;
        }

        /// <summary>A flat list of what fits, with the rules of the asset browser. Nothing is left out of the words here: a list of other things says nothing about this house.</summary>
        private static List<Row> Found(List<Row> rows, string find)
        {
            var all = rows.Where(r => !r.Locked).Select(r => new Named(r with { Deep = 0, Folds = false }, SearchWords.Plain(r.Text), Tags.Of(r.Asset, TagKind.Type).SelectMany(SearchWords.WordsOf).ToArray())).ToList();
            SearchWords words = SearchWords.For(find, all, out string left);
            return left != null ? new List<Row>() : all.Where(r => words.Fit(r) >= 0).Select(r => r.Row).ToList();
        }

        private void Find(string text)
        {
            if (_find == text) return;
            (_find, _treeScroll) = (text, 0f);
        }

        private List<Row> MakeRows()
        {
            // Only of the floor that is shown, but searching finds everything.
            MapData Map = _find == "" ? Here : this.Map;
            List<Thing> Things = _find == "" ? _nearThings : _allThings;
            var rows = new List<Row>();
            _folders.Find(Map.Items);
            var placed = new HashSet<int>();
            foreach (RoomData room in Map.Rooms.Where(r => r.PartOf == 0))
            {
                List<RoomData> tiles = Shape.Tiles(Map, room);
                bool open = _find != "" || !_closed.Contains(room.Id);
                rows.Add(new Row(room.Id, 0, room.Name, "room", true, false, Open: open));
                if (open) for (int n = 1; n < tiles.Count; n++) rows.Add(new Row(tiles[n].Id, 1, $"Part {n + 1}: {tiles[n].Width:0.##} x {tiles[n].Depth:0.##} m", "part", false, false));
                foreach (WallPart part in Map.WallParts)
                {
                    var (low, high) = Layout.Sides(Map, part);
                    if (!tiles.Contains(Layout.RoomOf(Map, part) ?? low ?? high)) continue;
                    placed.Add(part.Id);
                    if (open) rows.Add(new Row(part.Id, 1, part.Kind == WallKind.Door && (low == null || high == null) ? "Front door" : MapCheck.NameOf(part.Kind), IconOf(part.Kind), false, false));
                }
                if (open)
                {
                    Thing lamp = default;
                    int lamps = 0;
                    foreach (Thing own in Things)
                    {
                        if (!IsOwn(own) || own.Id != room.Id && !tiles.Exists(t => t.Id == own.Id)) continue;
                        if (own.Kind == ThingKind.Switch) rows.Add(new Row(NumberOf(own), 1, "Light switch (automatic)", "switch", false, false));
                        else if (lamps++ == 0) lamp = own;
                    }
                    if (lamps > 0) rows.Add(new Row(NumberOf(lamp), 1, lamps == 1 ? "Ceiling lamp (automatic)" : $"{lamps} ceiling lamps (automatic)", "lamp", false, false));
                }
                foreach (ItemData item in Map.Items)
                {
                    if (_folders.On(item) != null || !IsOn(tiles, item) && (tiles.Count == 1 || !tiles.Contains(Layout.RoomAt(Map, item))) || !placed.Add(item.Id)) continue;
                    if (open) Folder(rows, item, 1, "");
                }
            }
            foreach (WallPart part in Map.WallParts) if (!placed.Contains(part.Id)) rows.Add(new Row(part.Id, 0, MapCheck.NameOf(part.Kind) + " (no wall)", IconOf(part.Kind), false, false));
            foreach (ItemData item in Map.Items) if (_folders.On(item) == null && !placed.Contains(item.Id)) Folder(rows, item, 0, " (outside)");
            rows.Add(new Row(TruckRow, 0, "Truck", "truck", false, false));
            rows.Add(new Row(0, 0, "Game systems", "system", false, true));
            return rows;
        }

        /// <summary>A thing, and in it what stands on it when it is unfolded. When something is searched for, all of it.</summary>
        private void Folder(List<Row> rows, ItemData item, int deep, string behind)
        {
            List<ItemData> inside = _folders.In(item);
            bool open = inside != null && (_find != "" || _unfolded.Contains(item.Id));
            rows.Add(new Row(item.Id, deep, NameOf(item) + behind, IconOf(item), inside != null, false, item.Locked, inside == null ? null : _folders.Count(item).ToString(), open, item.Asset));
            if (open) foreach (ItemData one in inside) Folder(rows, one, deep + 1, "");
        }

        /// <summary>Folds or unfolds a room or a piece of furniture.</summary>
        private void Fold(int id)
        {
            HashSet<int> set = Map.Rooms.Exists(r => r.Id == id) ? _closed : _unfolded;
            if (!set.Remove(id)) set.Add(id);
            _foldings++;
        }

        private static bool IsOn(List<RoomData> tiles, ItemData item)
        {
            foreach (RoomData tile in tiles) if (tile.Contains(item)) return true;
            return false;
        }

        private static string NameOf(ItemData item) => item.Name ?? Catalog.Get(item.Asset)?.Name ?? $"Unknown: {item.Asset}";

        private static string IconOf(ItemData item) => Hideout.Is(item) ? "closet" : Barrier.Is(item) ? "barrier" : Wiring.IsLamp(item.Asset) ? "lamp" : "item";

        private const float RowH = 25f, ListTop = Tab + 40f;

        private void HierarchyPanel(DrawList d, Ui ui, EditorInput i, float x0)
        {
            float h = TreeBottom - Top;
            d.Fill(x0, Top, Left, h, Panel);
            Head(d, x0, Top, Left, "tree", "Hierarchy");
            TextField(d, ui, "find", x0 + 8f, Top + Tab + 6f, _find == "" ? Left - 16f : Left - 48f, 28f, _find, "Find...");
            if (_find != "" && ui.Button(x0 + Left - 36f, Top + Tab + 6f, 28f, 28f, "", false, true, Align.Middle, 0, 14, "close")) { StopTyping(); Find(""); }
            List<Row> rows = Rows();
            ui.List(x0 + 4f, Top + ListTop, Left - 8f, h - ListTop - 4f, RowH, rows.Count, ref _treeScroll, (n, y) =>
            {
                Row row = rows[n];
                float deep = 6f + MathF.Min(row.Deep, 6) * 14f, x = x0 + deep;
                bool over = !row.Locked && ui.Over(x0 + 4f, y, Left - 20f, RowH - 1f), on = row.Id == TruckRow ? TruckChosen : row.Id != 0 && (row.Id < 0 ? _ownLamp != 0 && row.Id / PerRoom == _ownLamp / PerRoom && OwnOf(row.Id).n > 0 : row.Id == _selected && _ownLamp == 0 || _also.Contains(row.Id));
                if (on || over) d.Fill(x0 + 4f, y, Left - 20f, RowH - 1f, on ? Theme.Blue : Theme.Raised, 4);
                bool fold = false;
                if (row.Folds)
                {
                    d.Icon(x + 2f, y + 6f, 12f, row.Open ? "down" : "right", on ? Theme.OnBlue : Dim);
                    fold = ui.LeftDownOver(x, y, 18f, RowH - 1f);
                }
                d.Icon(x + 19f, y + 4f, 16f, row.Icon, on ? Theme.OnBlue : row.Locked ? Theme.Faint : row.Folds && row.Count == null ? Theme.BlueText : Dim);
                bool held = row.Locked || row.Held;
                float room = Left - 20f - deep - 42f - (held ? 20f : 0f) - (row.Count != null ? 26f : 0f);
                d.Text(x + 41f, y, room, RowH - 1f, Ui.Cut(row.Text, room, 13, row.Folds && row.Count == null), 13, row.Locked ? Theme.Faint : on ? Theme.OnBlue : Ink, Align.Left, row.Folds && row.Count == null);
                if (row.Count != null) d.Text(x0 + Left - 56f, y, 34f - (held ? 18f : 0f), RowH - 1f, row.Count, 12, on ? Theme.OnBlue : Dim, Align.Right);
                if (held) d.Icon(x0 + Left - 36f, y + 6f, 13f, "lock", on ? Theme.OnBlue : Theme.Faint);
                if (over) HoverId = _act == Act.None && row.Id != TruckRow ? row.Id : 0;
                if (fold) Fold(row.Id);
                else if (over && i.LeftDown && row.Id == TruckRow) { SetTool(Tool.Select); _selected = 0; LetGo(); PickTruck(); }
                else if (over && i.LeftDown && _tool == Tool.Link && Linkable(row.Id)) Link(row.Id);
                else if (over && i.LeftDown && (i.Shift || i.Ctrl) && SelectedItem != null && Map.Items.Any(o => o.Id == row.Id)) AddOrDrop(row.Id);
                else if (over && i.LeftDown) { SetTool(Tool.Select); _ownLamp = 0; if (row.Id < 0) PickOwn(row.Id); else _selected = row.Id; }
            });
        }

        /// <summary>Something was clicked in the world: its row has to be there to see.</summary>
        private void OpenRowOf(int id)
        {
            RoomData room = Map.Items.FirstOrDefault(o => o.Id == id) is { } item ? Layout.RoomAt(Map, item) : Map.WallParts.FirstOrDefault(p => p.Id == id) is { } part ? Layout.RoomOf(Map, part) : null;
            room ??= Map.Rooms.FirstOrDefault(r => r.Id == id && r.PartOf != 0);
            if (room != null && _closed.Remove(Shape.KeyOf(room))) _foldings++;
            // And of everything it stands on.
            if (Map.Items.FirstOrDefault(o => o.Id == id) is { } thing)
            {
                _folders.Find(Map.Items);
                for (ItemData on = _folders.On(thing); on != null; on = _folders.On(on)) if (_unfolded.Add(on.Id)) _foldings++;
            }
            int row = Rows().FindIndex(r => r.Id == id), fit = (int)((TreeBottom - Top - ListTop - 4f) / RowH);
            if (row >= 0 && (row < _treeScroll || row >= _treeScroll + fit)) _treeScroll = MathF.Max(0f, row - fit / 2);
        }
    }
}
