using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Data;
using MapMaker.Net;

namespace MapMaker.Editor
{
    /// <summary>The start screen: ready-made houses on the left and the player's own maps on the right, each with a floor plan.</summary>
    public sealed partial class EditorSession
    {
        private sealed class MapCard
        {
            public string Name, About = "", Size = "", Problem;
            public Func<MapData> Read;
            /// <summary>One of the player's maps that is only on the private server; null: it is on this PC.</summary>
            public MapOffer There;
            public MapData Map;
            public bool Done;
        }

        private const float PlanH = 150f, MapCardH = 246f, MapGap = 14f;
        private List<MapCard> _houses, _ownMaps;
        private Scrolling _houseScroll, _mapScroll;
        private string _renaming;

        private void ShowMaps() => (_dialog, _ownMaps, _houseScroll, _mapScroll, _renaming) = (Dialog.Open, null, default, default, null);

        private void OpenDialog(DrawList d, Ui ui, EditorInput i, float width)
        {
            d.Fill(0f, 0f, width, High, 0x000000B0);
            float w = MathF.Min(width - 80f, 1760f), h = High - 90f, x = (width - w) / 2f, y = 45f;
            d.Box(x, y, w, h, Panel, Theme.Edge, 12);
            d.Icon(x + 28f, y + 23f, 24f, "maps", Theme.BlueText);
            d.Text(x + 62f, y + 18f, 260f, 34f, "Map Maker", 22, Theme.Text, Align.Left, true);
            bool lose = Unsaved && (_savedAs != null || _undo.Count > 0);
            if (_messageTime > 0f) { _messageTime -= MathF.Max(i.Time, 0.001f); d.Text(x + 210f, y + 18f, w - 360f, 34f, Ui.Cut(_message, w - 360f, 15, false), 15, _messageBad ? Bad : Good); }
            else if (lose) d.Text(x + 210f, y + 18f, w - 360f, 34f, $"\"{Map.Name}\" has changes that aren't saved. Go back to save it first.", 15, Bad);
            if (ui.Button(x + w - 120f, y + 18f, 92f, 34f, "Back", false, true, Align.Middle, 0, 14, "close") || i.Escape) { StopTyping(); _dialog = Dialog.None; return; }

            _houses ??= Presets.Starts.Select(s => new MapCard { Name = s.Name, About = s.Description, Read = () => Presets.Start(s.Name) }).ToList();
            if (_ownMaps == null) TakeInShared();
            if (_ownMaps == null)
                try { _ownMaps = _maps.Names().Select(n => new MapCard { Name = n, Read = () => _maps.Load(n) }).ToList(); }
                catch (Exception ex) { _ownMaps = new List<MapCard>(); Say(ex.Message, true); }

            List<MapCard> mine = MyCards();
            bool lost = LostMap(d, ui, x + 28f, y + 64f, w - 56f);
            if (_dialog != Dialog.Open) return;
            float down = lost ? 52f : 0f, top = y + 104f + down, high = h - 124f - down, part = MathF.Round(w * (w < 1300f ? 0.5f : 0.6f)), middle = x + part;
            d.Text(x + 28f, y + 68f + down, 500f, 26f, $"Start a new map ({_houses.Count})", 14, Dim, Align.Left, true);
            d.Text(middle + 20f, y + 68f + down, 400f, 26f, $"My maps ({mine.Count})", 14, Dim, Align.Left, true);
            d.Fill(middle, y + 68f + down, 1f, h - 88f - down, Theme.Line);
            SharingBar(d, ui, middle + 170f, y + 66f + down, w - part - 198f);
            if (mine.Count == 0) d.Text(middle + 20f, top, w - part - 40f, 30f, "Nothing saved yet. Choose a house to start with.", 16, Dim);

            bool read = false; // one per frame, so that the screen is there at once
            MapCard house = MapCards(d, ui, i, _houses, x + 28f, top, middle - x - 42f, high, ref _houseScroll, false, ref read, out _);
            MapCard own = MapCards(d, ui, i, mine, middle + 20f, top, x + w - middle - 40f, high, ref _mapScroll, true, ref read, out string button);
            if (!i.LeftDown || house == null && own == null) return;
            StopTyping();
            if (house != null)
            {
                Use(house.Read(), null);
                _dialog = Dialog.None;
                if (Map.Rooms.Count == 0) { _tool = Tool.Room; Say("Drag over the ground to draw your first room"); }
                return;
            }
            if (own.There != null)
            {
                if (button == "Take off") TakeOff(own.There);
                else GetBack(own.There);
                return;
            }
            try
            {
                switch (button)
                {
                    case "Rename": (_renaming, _typing, _text) = (own.Name, "rename", own.Name); break;
                    case "Older": ShowOlder(own.Name); break;
                    case "Copy": CopyMap(own.Name); break;
                    case "Remove": RemoveMap(own.Name); break;
                    case "Unpublish": Unpublish(own.Name); break;
                    default: Use(_maps.Load(own.Name), own.Name); _dialog = Dialog.None; break;
                }
            }
            catch (Exception ex) { Say($"{own.Name}: {ex.Message}", true); }
        }

        /// <returns>The card that was clicked, or null; "button" is the one on it, or null.</returns>
        private MapCard MapCards(DrawList d, Ui ui, EditorInput i, List<MapCard> cards, float x, float y, float w, float h, ref Scrolling scroll, bool own, ref bool read, out string button)
        {
            button = null;
            MapCard clicked = null;
            float wide = w - 18f, step = MapCardH + MapGap;
            int columns = Math.Max(1, (int)((wide + MapGap) / (226f + MapGap))), rows = (cards.Count + columns - 1) / columns;
            float cw = MathF.Floor((wide + MapGap) / columns) - MapGap;
            ui.Scroll(x, y, w, h, rows * step - MapGap, 130f, ref scroll);
            bool inside = ui.Over(x, y, wide, h);
            string tip = ui.Tip;
            d.Clip(x, y, wide, h);
            for (int n = Math.Max(0, (int)(scroll.At / step)) * columns; n < cards.Count; n++)
            {
                MapCard card = cards[n];
                float cx = x + n % columns * (cw + MapGap), cy = y + n / columns * step - scroll.At, ty = cy + PlanH;
                if (cy >= y + h) break;
                if (!card.Done && !read)
                {
                    read = card.Done = true;
                    try
                    {
                        card.Map = card.Read();
                        card.Size = card.Map.Rooms.Count == 0 ? "" : $"{card.Map.Rooms.Count} {(card.Map.Rooms.Count == 1 ? "room" : "rooms")}, {card.Map.Rooms.Sum(r => r.Width * r.Depth):0} m2";
                    }
                    catch (Exception ex) { card.Problem = ex.Message; }
                }
                bool over = inside && ui.Over(cx, cy, cw, MapCardH);
                d.Fill(cx, cy, cw, MapCardH, CardBack, 8);
                string picture = "house." + card.Name;
                if (!own && HasPicture != null && HasPicture(picture)) d.Picture(cx + (cw - PlanH + 8f) / 2f, cy + 4f, PlanH - 8f, picture);
                else if (card.Map != null) FloorPlan.Draw(d, cx + 14f, cy + 14f, cw - 28f, PlanH - 24f, card.Map);
                if (card.Map?.Rooms.Count == 0) { d.Fill(cx + cw / 2f - 22f, cy + PlanH / 2f - 2f, 44f, 4f, Dim); d.Fill(cx + cw / 2f - 2f, cy + PlanH / 2f - 22f, 4f, 44f, Dim); }
                if (own && _renaming == card.Name && _typing == "rename") TextField(d, ui, "rename", cx + 6f, ty, cw - 12f, 26f, card.Name);
                else d.Text(cx + 12f, ty, cw - 24f, 26f, Ui.Cut(card.Name, cw - 24f, 16, true), 16, Ink, Align.Left, true);
                d.Text(cx + 12f, ty + 26f, cw - 24f, 20f, card.Problem != null ? Ui.Cut(card.Problem, cw - 24f, 13, false) : card.Size, 13, card.Problem != null ? Bad : Dim);
                if (card.There != null)
                {
                    float bw = (cw - 24f - 6f) / 2f;
                    d.Icon(cx + cw / 2f - 24f, cy + PlanH / 2f - 24f, 48f, "download", Theme.BlueText);
                    d.Fill(cx + 8f, cy + 8f, cw - 16f, 24f, Theme.Glass, Theme.Round);
#if OFFLINE
                    d.Text(cx + 14f, cy + 8f, cw - 28f, 24f, Ui.Cut("", cw - 28f, 13, false), 13, Theme.Warn);
#else
                    d.Text(cx + 14f, cy + 8f, cw - 28f, 24f, Ui.Cut("Only on the server", cw - 28f, 13, false), 13, Theme.Warn);
#endif
                    if (ui.Button(cx + 12f, ty + 56f, bw, 28f, _getting != null ? "Getting it..." : "Get it back", false, _getting == null, Align.Middle, 0, 13, null, "Puts your map back on this PC, so that you can change it") && inside) button = "Get it back";
                    bool sure = _askedTakeOff == card.There.Hash;
#if OFFLINE
                    if (ui.Button(cx + 18f + bw, ty + 56f, bw, 28f, sure ? "Sure?" : "Take off", false, true, Align.Middle, Bad, 13, null, null) && inside) button = "Take off";
#else
                    if (ui.Button(cx + 18f + bw, ty + 56f, bw, 28f, sure ? "Sure?" : "Take off", false, true, Align.Middle, Bad, 13, null, "Off the private server for everybody. It isn't on this PC, so then it is gone.") && inside) button = "Take off";
#endif
                }
                else if (own)
                {
                    float bw = (cw - 24f - 12f) / 3f;
                    int b = 0;
                    if (ui.Button(cx + cw - 72f, ty + 25f, 60f, 24f, "Older", false, true, Align.Middle, 0, 13, null, "How this map was before") && inside) button = "Older";
                    foreach (string text in new[] { "Rename", "Copy", "Remove" })
                        if (ui.Button(cx + 12f + b++ * (bw + 6f), ty + 56f, bw, 28f, text, false, true, Align.Middle, text == "Remove" ? Bad : 0, 13) && inside) button = text;
                }
                else
                {
                    float ly = ty + 48f;
                    foreach (string line in Ui.Wrap(card.About, cw - 24f, 13, false, 2)) { d.Text(cx + 12f, ly, cw - 24f, 18f, line, 13, Dim); ly += 18f; }
                }
                if (over) d.Outline(cx, cy, cw, MapCardH, 2f, Theme.Blue);
                if (own && card.There == null && PublishedMark(d, ui, card.Name, card.Map, cx, cy, cw) && inside) button = "Unpublish";
                bool typing = own && _renaming == card.Name && _typing == "rename" && ui.Over(cx, ty, cw, 26f);
                if (over && i.LeftDown && !typing) clicked = card;
            }
            d.Unclip();
            if (!inside) ui.Tip = tip; // of a button that is scrolled out of sight
            return clicked;
        }

        // ── Own maps ────────────────────────────────────────────────────────────

        private void CopyMap(string name)
        {
            MapData map = _maps.Load(name);
            for (int n = 2; _maps.Exists(map.Name); n++)
            {
                string end = $" ({n})";
                map.Name = name[..Math.Min(name.Length, MapFile.MaxName - end.Length)] + end;
            }
            _maps.Save(map);
            CopyPhotos(name, map.Name);
            _ownMaps = null;
            Say($"The copy is called \"{map.Name}\"");
        }

        private void RemoveMap(string name)
        {
            if (StillPublishing()) return;
            _maps.Remove(name);
            bool stays = PublishedFollows(name, null);
            if (IsFile(_savedAs, name)) _savedAs = _savedText = null; // what is open has no file any more
            _ownMaps = null;
#if OFFLINE
            Say($"\"{name}\" is moved to the folder \"removed\"");
#else
            Say($"\"{name}\" is moved to the folder \"removed\"" + (stays ? ". It is still on the private server: you can get it back here." : ""));
#endif
        }

        /// <summary>A map called "A/B" is in the file "A_B", and that is the name in the list.</summary>
        private static bool IsFile(string map, string file) => map != null && MapStore.FileName(map) == file;

        private void RenameMap(string text)
        {
            string from = _renaming, to = MapFile.CleanName(text, from);
            _renaming = null;
            if (from == null || to == from || StillPublishing()) return;
            try { _maps.Rename(from, to); }
            catch (Exception ex) { Say(ex.Message, true); return; }
            PublishedFollows(from, to);
            try { Older.Rename(from, to); } catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
            _ownMaps = null;
            Say($"\"{from}\" is now called \"{to}\"");
            if (!IsFile(_savedAs, from)) return;
            // It is the map that is open: that one follows, also when a change is undone later.
            bool saved = !Unsaved;
            foreach (MapData map in _undo.Concat(_redo).Append(_last).Append(Map)) if (IsFile(map.Name, from)) map.Name = to;
            _lastText = MapFile.Write(_last);
            if (saved) _savedText = _lastText;
            _savedAs = to;
        }
    }
}
