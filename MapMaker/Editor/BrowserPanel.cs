using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>The asset browser at the bottom: groups on the left, cards with pictures on the right. A click hangs the thing on the mouse.</summary>
    public sealed partial class EditorSession
    {
        private const int OwnGroup = AssetList.Own, PaintGroup = AssetList.Looks;
        private const float LowBrowser = 200f, HighBrowser = 560f, FoldedBrowser = 36f, HeadH = 44f, GroupsW = 200f, CardsAt = 214f, SecondRow = 34f;
        private const float CardGap = 8f, PreviewSize = 260f, LeastWorld = 460f;
        /// <summary>The size of the pictures is a setting. Cards that are too small for all their lines only have a name.</summary>
        private float PictureSize => MathF.Round(104f * Prefs.Cards / 100f);
        private float CardW => PictureSize + 18f;
        private bool Brief => Prefs.Cards < 90;
        private float CardH => PictureSize + (Brief ? 41f : 76f);
        /// <summary>In the usual look the same as behind the pictures, so that they and their cards are one.</summary>
        private static uint CardBack => Theme.Card;

        private AssetList _cards;
        private Kept _kept;
        private int _group = AssetList.FirstGroup;
        private string _search = "", _map, _roomKind, _lookKind; // the filters: null shows all
        private SortBy _sort;
        private bool _folded, _menu;
        /// <summary>The tags that things must have, and the kinds that have a button: on a narrow screen only the first four.</summary>
        private readonly TagFilter _tags = new();
        private static readonly (AnyKind kind, string name)[] TagButtons = { (TagKind.Colour, "Colour"), (TagKind.Room, "Room"), (TagKind.Material, "Material"), (TagKind.Condition, "Condition"), (TagKind.Style, "Style"), (TagKind.Use, "Use") };
        /// <summary>The kinds that are together in the list of the button "More...".</summary>
        private static readonly (AnyKind kind, string name)[] MoreButtons = { (MoreKind.Size, "Size"), (MoreKind.CanDo, "Can do"), (MoreKind.Cost, "Cost"), (MoreKind.FoundIn, "Found in") };
        /// <summary>From how wide on there are more words and buttons; and narrower than this the buttons need two rows.</summary>
        private const float WideScreen = 1800f, LeastRow = 1152f;
        // The list that is open: below which button, how wide its columns are, and what is in it. "Of": the kind of tag, or null for the game's maps. Without "to" and count it is a head.
        private float _menuX, _menuWide;
        private readonly List<(AnyKind? of, string to, string text, string count)> _menuRows = new();
        // Texts of what is shown now; only made again when that changes.
        private List<Card> _countOf, _emptyOf, _leftOf;
        private bool _countWide;
        private string _countText = "", _countShort = "", _moreText = MoreWord, _leftText;
        private const string MoreWord = "More..."; // the inspector has a "More" of its own
        private int _moreOf = -1;
        private List<string> _emptyLines;
        private float _emptyWide;
        private Card _aboutOf;
        private List<string> _aboutName, _aboutLines;
        private readonly List<(AnyKind kind, string tag, string text, float x, float y, float w)> _aboutTags = new();
        // The big picture stays while the mouse goes up to it, so that its tags can be clicked: whose it is, where it is, and how long it still waits.
        private Card _big;
        private (float x, float y, float w, float h) _bigAt;
        private float _bigStays, _bigMouse;
        private const float BigStays = 0.35f;
        private float _browserHeight = 340f, _sizeFrom;
        private Scrolling _groupScroll, _cardScroll;
        private LookData _paint = Looks.Walls[0];
        private List<string> _ownRooms;
        private Card _hovered;
        private bool _readOne; // one file per frame is enough
        private float _hoveredX, _hoveredFor;

        /// <summary>Whether there is a picture with this id. Not known: assets have one, rooms and houses get a floor plan.</summary>
        public Func<string, bool> HasPicture { get; set; }

        /// <summary>Other assets to choose from, for tests.</summary>
        internal void Browse(IEnumerable<Asset> assets) => List.Use(assets);

        private Kept Marks => _kept ??= new Kept(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_maps.Folder)), "browser.txt"));
        private AssetList List => _cards ??= new AssetList(Catalog.All.Append(Barrier.Asset).Append(Hideout.Asset).Concat(Catalog.Outside.Where(a => !Catalog.IsWater(a))), Marks);
        private float BrowserHeight => _folded ? FoldedBrowser : Math.Clamp(_browserHeight, LowBrowser, MostBrowser);
        /// <summary>The picture of the house and the panels beside it need their part of a low screen.</summary>
        private float MostBrowser => Math.Clamp(High - LeastWorld, LowBrowser, HighBrowser);

        private string Filter
        {
            get => _search != "" ? _map : _group == AssetList.Rooms ? _roomKind : _group == PaintGroup ? _lookKind : _map;
            set
            {
                if (_search != "" || !AssetList.HasKinds(_group)) _map = value;
                else if (_group == PaintGroup) _lookKind = value;
                else _roomKind = value;
            }
        }

        private void Search(string text)
        {
            if (_search == text) return;
            _search = text;
            _cardScroll = default;
        }

        private void ChooseGroup(int group)
        {
            StopTyping();
            (_group, _search, _cardScroll) = (group, "", default);
        }

        private void FocusSearch()
        {
            if (_typing == "search") return;
            StopTyping();
            Cancel();
            (_folded, _typing, _text) = (false, "search", _search);
        }

        // ── The panel ───────────────────────────────────────────────────────────

        private void BrowserPanel(DrawList d, Ui ui, EditorInput i)
        {
            float x0 = BrowserX, end = BrowserEnd, width = end - x0;
            if (!_folded) ResizeBrowser(ui, i, x0, width);
            float top = High - BrowserHeight, head = top + 7f;
            d.Fill(x0, top, width, BrowserHeight, Theme.Page);
            Head(d, x0, top + 4f, 0f, "assets", "Assets");
            bool edge = !_folded && (ui.Holds("browser") || ui.Over(x0, top - 5f, width, 12f));
            d.Fill(x0, top, width, edge ? 3f : 1f, edge ? Theme.Blue : Theme.Edge);
            // Beside a panel that goes on to the bottom.
            if (x0 > 0f) d.Fill(x0, top, 1f, BrowserHeight, Theme.Edge);
            if (end < _width) d.Fill(end - 1f, top, 1f, BrowserHeight, Theme.Edge);
            if (!_folded) d.Fill(x0 + width / 2f - 30f, top + 3f, 60f, 3f, edge ? Theme.Blue : Theme.Edge, 1);
            Card before = _hovered;
            (_hovered, _readOne) = (null, false);
            bool tight = width < 1400f;
            float fold = tight && !_folded ? 30f : 104f;
            if (ui.Button(end - fold - 12f, _folded ? top + 4f : head, fold, _folded ? 28f : 30f, _folded ? "Open" : tight ? "" : "Fold away", false, true, Align.Middle, 0, 13, _folded ? "up" : "down", tight && !_folded ? "Fold away" : null)) { StopTyping(); _folded = !_folded; return; }
            if (_folded) return;

            // Between two high panels there is no place for all buttons beside each other: how to sort and the tags go below the rest.
            bool wide = width >= WideScreen, two = width < LeastRow;
            float field = wide ? 300f : tight ? 150f : 190f, maps = wide ? 190f : tight ? 116f : 150f, sort = wide ? 134f : two ? 112f : tight ? 116f : 124f, cardsX = x0 + CardsAt, headH = HeadH + (two ? SecondRow : 0f);
            TextField(d, ui, "search", cardsX, head, field, 30f, _search, "Search assets...");
            if (_search != "" && ui.Button(cardsX + field + 6f, head, 30f, 30f, "", false, true, Align.Middle, 0, 14, "close")) { StopTyping(); Search(""); }
            bool kinds = AssetList.HasKinds(_group) && _search == "";
            string filter = Filter;
            if (filter == AssetList.Loaded) TellLoaded();
            float x = cardsX + field + (wide ? 50f : 42f);
            if (ui.Button(x, head, maps, 30f, filter == AssetList.Loaded ? "Loaded maps" : filter ?? (kinds ? "All kinds" : "All maps"), filter != null, true, Align.Left, 0, 13)) OpenMaps(x);
            d.Icon(x + maps - 23f, head + 8f, 14f, "down", filter != null ? Theme.OnBlue : Dim);
            x += maps + 6f;
            var (after, row) = (x, head + (two ? SecondRow : 0f));
            if (two) x = x0 + 6f;
            if (ui.Button(x, row, sort, 30f, _sort switch { SortBy.Name => "By name", SortBy.Small => "Smallest first", _ => "Biggest first" }, false, true, Align.Middle, 0, 13, "sort"))
            {
                StopTyping();
                (_sort, _cardScroll) = ((SortBy)(((int)_sort + 1) % 3), default);
            }
            ReadOwnLists();
            x = TagRow(d, ui, x + sort + 6f, row, wide, two ? end - 6f : end - fold - 20f, two ? 0f : 34f);
            if (two) x = after;
            List<Card> cards = List.Show(_group, _search, filter, _sort, _tags);
            if (_countOf != cards || _countWide != wide) (_countOf, _countWide, _countText, _countShort) = (cards, wide, _search != "" ? $"{cards.Count} found" : wide ? $"{List.Groups[_group]}: {cards.Count}" : cards.Count.ToString(), cards.Count.ToString());
            float left = end - fold - 22f - x;
            string count = Ui.Wide(_countText, 13, false) <= left ? _countText : _countShort;
            if (Ui.Wide(count, 13, false) <= left) d.Text(x, head, left, 30f, count, 13, Dim);

            Groups(d, ui, i, x0, top + headH, BrowserHeight - headH);
            Cards(d, ui, i, cards, cardsX, top + headH, BrowserHeight - headH, width - CardsAt - 4f);
            _hoveredFor = _hovered == null ? 0f : before == null ? i.Time : _hoveredFor + i.Time;
        }

        /// <summary>The names of the player's own rooms and hiding spots, when they aren't known.</summary>
        private void ReadOwnLists()
        {
            if (_ownRooms == null)
            {
                try { _ownRooms = _rooms.Names(); } catch (Exception) { _ownRooms = new List<string>(); }
                List.UseOwn(_ownRooms);
            }
            OwnHideouts();
            OwnGroups();
        }

        /// <summary>The buttons to limit the list to a colour, a room and so on, and one to let all of that go. Gives where the next thing in the row can be.</summary>
        /// <param name="number">The width that stays free for how many there are.</param>
        private float TagRow(DrawList d, Ui ui, float x, float y, bool wide, float right, float number)
        {
            const float wideMore = 72f, clear = 76f, word = 80f; // the last: for the longest name
            int count = 0;
            // Very narrow: "More..." is only its icon, and there is no number.
            bool brief = (right - x - wideMore - 4f - clear - number) / 4f < word;
            float more = brief ? 32f : wideMore;
            right -= more + 4f + clear + (brief ? 0f : number);
            wide |= (right - x) / TagButtons.Length >= 100f;
            for (int n = 0; n < TagButtons.Length; n++) if (n < 4 || wide || _tags[TagButtons[n].kind] != null) count++;
            float w = MathF.Min(wide ? 102f : 98f, MathF.Floor((right - x) / count) - 4f);
            bool can = _search != "" || AssetList.HasTags(_group), arrows = w >= 90f; // with less the words need the place
            for (int n = 0; n < TagButtons.Length; n++)
            {
                var (kind, name) = TagButtons[n];
                string on = _tags[kind];
                if (n >= 4 && !wide && on == null) continue; // one that is on is always there, also when the screen got narrower
                if (ui.Button(x, y, w, 30f, Ui.Cut(on == null ? name : Capital(on), w - (on == null && arrows ? 28f : 14f), 13, false), on != null && can, can, Align.Left, 0, 13)) OpenMenu(kind, x);
                if (on == null && arrows) d.Icon(x + w - 20f, y + 9f, 12f, "down", can ? Dim : Theme.Faint);
                x += w + 4f;
            }
            if (_moreOf != _tags.Version)
            {
                _moreOf = _tags.Version;
                var chosen = MoreButtons.Where(b => _tags[b.kind] != null).Select(b => _tags[b.kind]).ToList();
                _moreText = chosen.Count == 0 ? MoreWord : chosen.Count == 1 ? Ui.Cut(Capital(chosen[0]), wideMore - 14f, 13, false) : $"{chosen.Count} more";
            }
            if (ui.Button(x, y, more, 30f, brief ? "" : _moreText, _moreText != MoreWord && can, can, Align.Left, 0, 13, brief ? "more" : null, "Size, what it can do, what it costs and where it is in the game")) OpenMore(x);
            if (_moreText == MoreWord && !brief) d.Icon(x + more - 16f, y + 9f, 12f, "down", can ? Dim : Theme.Faint);
            x += more + 4f;
            if (_tags.Any && ui.Button(x + 2f, y, 72f, 30f, "Clear", false, true, Align.Middle, 0, 13, "close")) ClearFilters();
            return x + (_tags.Any ? 82f : 8f);
        }

        /// <summary>All tags and the map; the words and the group stay.</summary>
        private void ClearFilters()
        {
            StopTyping();
            _tags.Clear();
            (_map, _cardScroll) = (null, default);
        }

        /// <summary>A tag with a capital, one text for each.</summary>
        private static string Capital(string tag)
        {
            if (!Capitals.TryGetValue(tag, out string text)) Capitals[tag] = text = char.ToUpperInvariant(tag[0]) + tag[1..];
            return text;
        }
        private static readonly Dictionary<string, string> Capitals = new(StringComparer.Ordinal);

        /// <summary>The upper edge can be pulled.</summary>
        private void ResizeBrowser(Ui ui, EditorInput i, float x, float w)
        {
            float top = High - BrowserHeight;
            if (ui.LeftDownOver(x, top - 5f, w, 12f)) { ui.Hold("browser"); _sizeFrom = i.Y - top; }
            if (ui.Holds("browser")) _browserHeight = Math.Clamp(High - i.Y + _sizeFrom, LowBrowser, MostBrowser);
        }

        private void Groups(DrawList d, Ui ui, EditorInput i, float x0, float y, float h)
        {
            const float row = 27f;
            string[] groups = List.Groups;
            ui.Scroll(x0 + 6f, y, GroupsW - 6f, h, groups.Length * row + 6f, 81f, ref _groupScroll);
            bool inside = ui.Over(x0 + 6f, y, GroupsW - 18f, h);
            int chosen = -1;
            d.Clip(x0 + 6f, y, GroupsW - 18f, h);
            for (int n = Math.Max(0, (int)(_groupScroll.At / row)); n < groups.Length; n++)
            {
                float ry = y + n * row - _groupScroll.At;
                if (ry >= y + h) break;
                bool on = _search == "" && _group == n, over = inside && ui.Over(x0 + 6f, ry, GroupsW - 18f, row - 1f);
                if (on || over) d.Fill(x0 + 6f, ry, GroupsW - 18f, row - 1f, on ? Theme.Blue : Theme.Raised, 4);
                int count = List.Count(n, _map, _tags);
                d.Text(x0 + 16f, ry, 132f, row - 1f, groups[n], 13, on ? Theme.OnBlue : count == 0 ? Theme.Faint : Ink);
                d.Text(x0 + 130f, ry, GroupsW - 150f, row - 1f, count.ToString(), 12, on ? Theme.OnBlue : Dim, Align.Right);
                if (over && i.LeftDown) chosen = n;
            }
            d.Unclip();
            d.Fill(x0 + GroupsW + 4f, y, 1f, h - 8f, Theme.Line);
            if (chosen >= 0) ChooseGroup(chosen);
        }

        private void Cards(DrawList d, Ui ui, EditorInput i, List<Card> cards, float x0, float y, float h, float w)
        {
            if (cards.Count == 0)
            {
                bool tagged = _tags.Any && (_search != "" || AssetList.HasTags(_group));
                if (_emptyOf != cards || _emptyWide != w) (_emptyOf, _emptyWide, _emptyLines) = (cards, w, Ui.Wrap(WhyEmpty(tagged), w - 8f, 15, false, 2));
                foreach (string line in _emptyLines) { d.Text(x0, y + 8f, w, 20f, line, 15, Dim); y += 20f; }
                if (tagged) { if (ui.Button(x0, y + 26f, 150f, 30f, "Clear the filters", false, true, Align.Middle, 0, 14)) ClearFilters(); }
                else if (_map != null && (_search != "" || _group >= AssetList.FirstGroup) && ui.Button(x0, y + 26f, 150f, 30f, "Show all maps", false, true, Align.Middle, 0, 14)) (_map, _cardScroll) = (null, default);
                return;
            }
            if (List.LeftOut != null)
            {
                if (_leftOf != cards) (_leftOf, _leftText) = (cards, Ui.Cut($"Nothing found for \"{_search}\". This is without \"{List.LeftOut}\":", w - 24f, 14, false));
                d.Text(x0, y, w - 18f, 22f, _leftText, 14, Ink);
                (y, h) = (y + 26f, h - 26f);
            }
            float high = CardH, wide = w - 18f, step = high + CardGap;
            int columns = Math.Max(1, (int)((wide + CardGap) / (CardW + CardGap))), rows = (cards.Count + columns - 1) / columns;
            float cw = MathF.Floor((wide + CardGap) / columns) - CardGap; // together they fill the whole row
            ui.Scroll(x0, y, w, h, rows * step + 4f, 110f, ref _cardScroll);
            bool inside = ui.Over(x0, y, wide, h);
            string hanging = (_newItem ?? SelectedItem)?.Asset;
            Card clicked = null;
            bool cornered = false;
            d.Clip(x0, y, wide, h);
            for (int row = Math.Max(0, (int)(_cardScroll.At / step)); row < rows; row++)
            {
                float cy = y + row * step - _cardScroll.At;
                if (cy >= y + h) break;
                for (int n = row * columns; n < Math.Min(cards.Count, (row + 1) * columns); n++)
                {
                    Card card = cards[n];
                    float cx = x0 + (n - row * columns) * (cw + CardGap);
                    bool over = inside && ui.Over(cx, cy, cw, high), corner = over && ui.Over(cx + cw - 28f, cy, 28f, 28f);
                    bool on = card.Asset != null ? card.Asset.Id == hanging : card.Room != null ? _newRoom == card.Room : card.Hides ? _newItem != null && Hideout.Is(_newItem) && _newItem.Name == card.Name : card.Cursed != null ? _tag >= 0 && Cursed.All[_tag] == card.Cursed : card.Look != null && _tool == Tool.Paint && _paint == card.Look;
                    DrawCard(d, card, cx, cy, cw, over, corner, on);
                    if (!over) continue;
                    (_hovered, _hoveredX) = (card, cx + cw / 2f);
                    if (i.LeftDown) (clicked, cornered) = (card, corner);
                }
            }
            d.Unclip();
            if (clicked == null) return;
            StopTyping();
            if (!cornered) Choose(clicked);
            else if (clicked.Own) RemoveOwn(clicked);
            else
            {
                Marks.Star(clicked.Key);
                if (_group == AssetList.Stars) List.Changed();
            }
        }

        private string WhyEmpty(bool tagged)
        {
            string map = _map == AssetList.Loaded ? " from the maps this house loads" : _map != null ? $" in {_map}" : "";
            if (tagged) return (_search != "" ? $"Nothing found for \"{_search}\" that is: " : $"{List.Groups[_group]}: there is nothing here that is: ") + _tags + map;
            return _search != "" ? $"Nothing found for \"{_search}\"" + map : _group switch
            {
                AssetList.Own => "Click \"Save all rooms as presets\" in the settings of the map, or, on Expert, \"Save this room as a preset\" under \"More\" of a room",
                AssetList.Grouped => "Choose several things, or one with things on it, and click \"Save as group\" in its settings",
                AssetList.Stars => "Click the star on a card to keep it here",
                AssetList.Recent => "What you use comes here",
                _ => "There is nothing of this kind" + map
            };
        }

        private void DrawCard(DrawList d, Card card, float x, float y, float w, bool over, bool corner, bool on)
        {
            if (card.CutAt != w) (card.CutAt, card.NameLines) = (w, Ui.Wrap(card.Name, w - 14f, 13, false, 2));
            d.Fill(x, y, w, CardH, CardBack, 6);
            float size = PictureSize, ty = y + size + 5f;
            Face(d, card, x + (w - size) / 2f, y + 4f, size);
            foreach (string line in card.NameLines) { d.Text(x + 7f, ty, w - 14f, 17f, line, 13, card.Problem != null ? Bad : Ink); ty += 16f; }
            if (!Brief)
            {
                d.Text(x + 7f, ty + 2f, w - 14f, 15f, card.Cursed == null ? card.Size : Cursed.IsOwn(Map, card.Cursed.Id) ? "Your place" : "By itself", 12, card.Cursed != null && Cursed.IsOwn(Map, card.Cursed.Id) ? Good : Dim);
                d.Text(x + 7f, ty + 17f, w - 14f, 15f, card.Asset != null ? card.Map : card.Look != null ? $"{card.Look.Kind}, {card.Look.Group.ToLowerInvariant()}" : card.Group, 12, Dim);
            }
            if (on || over) d.Outline(x, y, w, CardH, 2f, on ? Theme.Blue : Theme.Faint);
            if (card.Own && over) d.Icon(x + w - 23f, y + 6f, 16f, "remove", corner ? Bad : Ink);
            else if (card.Key != null && (over || Marks.HasStar(card.Key))) Star(d, x + w - 24f, y + 6f, corner ? Theme.White : Marks.HasStar(card.Key) ? Theme.Warn : Theme.Faint);
        }

        /// <summary>The picture of a card, or what comes closest to it.</summary>
        private void Face(DrawList d, Card card, float x, float y, float size)
        {
            if (card.Look != null) { Swatch(d, card.Look, x + size * 0.08f, y + size * 0.08f, size * 0.84f); return; }
            if (card.Cursed != null) { if (HasPicture == null || HasPicture(card.Cursed.Picture)) d.Picture(x, y, size, card.Cursed.Picture); else d.Icon(x + size * 0.2f, y + size * 0.2f, size * 0.6f, "ghost", Theme.Ice); return; }
            if (card.Asset is { } a)
            {
                if (a == Barrier.Asset || a == Hideout.Asset) { d.Icon(x + size * 0.2f, y + size * 0.2f, size * 0.6f, a == Barrier.Asset ? "barrier" : "closet", Theme.Ice); return; }
                if (HasPicture == null || HasPicture(a.Id)) { d.Picture(x, y, size, a.Id); return; }
                // No picture: how wide and high it is.
                float scale = size * 0.7f / MathF.Max(0.01f, MathF.Max(a.Width, a.Height)), w = MathF.Max(2f, a.Width * scale), h = MathF.Max(2f, a.Height * scale);
                d.Fill(x + (size - w) / 2f, y + size * 0.86f - h, w, h, Theme.Faint);
                return;
            }
            if (card.Hides)
            {
                if (card.Hideout == null && card.Problem == null && !_readOne) { _readOne = true; ReadHideout(card); }
                if (card.Picture != null && (HasPicture == null || HasPicture(card.Picture))) d.Picture(x, y, size, card.Picture); else d.Icon(x + size * 0.2f, y + size * 0.2f, size * 0.6f, "closet", Theme.Ice);
                return;
            }
            if (card.Grouped)
            {
                if (card.Things == null && card.Problem == null && !_readOne) { _readOne = true; ReadGroup(card); }
                if (card.Picture != null && (HasPicture == null || HasPicture(card.Picture))) d.Picture(x, y, size, card.Picture); else d.Icon(x + size * 0.2f, y + size * 0.2f, size * 0.6f, "item", Theme.Ice);
                return;
            }
            if (card.Room == null && card.Problem == null && !_readOne) { _readOne = true; ReadOwn(card); }
            if (card.Room == null) return;
            string picture = "room." + card.Name;
            if (!card.Own && HasPicture != null && HasPicture(picture)) d.Picture(x, y, size, picture);
            else FloorPlan.Draw(d, x + size * 0.05f, y + size * 0.05f, size * 0.9f, size * 0.9f, card.Room);
        }

        private void Swatch(DrawList d, LookData look, float x, float y, float size)
        {
            if (HasPicture != null && HasPicture(look.Key)) d.Picture(x, y, size, look.Key);
            else d.Fill(x, y, size, size, Rgba(look.Rgb));
        }

        /// <summary>From lines, because the game's letters may not have a star. Left and width on 9 rows of 2 units.</summary>
        private static void Star(DrawList d, float x, float y, uint color)
        {
            foreach (var (row, from, wide) in StarRows) d.Fill(x + from, y + row * 2f, wide, 2f, color);
        }
        private static readonly (int row, float from, float wide)[] StarRows = { (0, 8f, 2f), (1, 7f, 4f), (2, 6f, 6f), (3, 0f, 18f), (4, 2f, 14f), (5, 4f, 10f), (6, 4f, 10f), (7, 3f, 5f), (7, 10f, 5f), (8, 2f, 3f), (8, 13f, 3f) };

        // ── Choosing ────────────────────────────────────────────────────────────

        private void ReadOwn(Card card)
        {
            try
            {
                MapData room = _rooms.Load(card.Name);
                if (Shape.Mains(room).Count() != 1) throw new MapFileException("There is no room in it");
                (card.Room, card.Size, card.Area, card.CutAt) = (room, AssetList.SizeOf(room), AssetList.AreaOf(room), 0f);
            }
            catch (Exception ex) { card.Problem = ex.Message; }
        }

        private void Choose(Card card)
        {
            if (card.Hides) { if (card.Hideout == null && card.Problem == null) ReadHideout(card); }
            else if (card.Grouped) { if (card.Things == null && card.Problem == null) ReadGroup(card); }
            else if (card.Own && card.Room == null && card.Problem == null) ReadOwn(card);
            if (card.Problem != null) { Say($"{card.Name}: {card.Problem}", true); return; }
            if (card.Asset != null && PutInSlot(card.Asset)) { }
            else if (card.Asset != null) HangItem(new ItemData { Asset = card.Asset.Id, Control = Wiring.Usual(card.Asset.Id) });
            else if (card.Room != null) HangRoom(card.Room);
            else if (card.Hideout != null) HangHideout(card.Hideout);
            else if (card.Things != null) HangGroup(card.Things);
            else if (card.Look != null) PaintWith(card.Look);
            else if (card.Cursed != null) HangSpot(Array.IndexOf(Cursed.All, card.Cursed));
            if (card.Key != null) Marks.Used(card.Key);
        }

        private void PaintWith(LookData look) { SetTool(Tool.Paint); (_paint, _paintLook, _lookPicked) = (look, true, true); }

        private void RemoveOwn(Card card)
        {
            string name = card.Name;
            Cancel();
            try { (card.Hides ? HideoutStore : card.Grouped ? GroupStore : _rooms).Remove(name); Say($"\"{name}\" is moved to the folder \"removed\""); }
            catch (Exception ex) { Say(ex.Message, true); }
            if (card.Hides) _ownHideouts = null; else if (card.Grouped) _groupNames = null; else _ownRooms = null;
        }

        // ── Over the 3D picture ─────────────────────────────────────────────────

        /// <summary>The mouse is on the big picture, which then takes the clicks and not what is behind it.</summary>
        private bool OverBig(in EditorInput i) => _big != null && _act == Act.None && !Walking && !_folded && !_menu && !_help && !_searching && _pop == Pop.None && _dialog == Dialog.None && _held.What == null
            && i.X >= _bigAt.x && i.X < _bigAt.x + _bigAt.w && i.Y >= _bigAt.y && i.Y < _bigAt.y + _bigAt.h;

        /// <summary>Whose big picture is shown: of the card under the mouse. On its way up to the picture the mouse may go over other cards, and on the picture it stays.</summary>
        private Card Pictured(in EditorInput i)
        {
            bool up = i.Y < _bigMouse, on = OverBig(i);
            _bigMouse = i.Y;
            if (_big != null && _hovered != _big && _act == Act.None && !_folded && (on || !i.LeftDown && !i.RightDown))
            {
                _bigStays = up || on ? BigStays : i.Time <= 0f ? 0f : _bigStays - i.Time;
                if (_bigStays > 0f) return _big;
            }
            _bigStays = 0f;
            return _hovered is { } card && _hoveredFor >= 0.2f && (card.Room ?? card.Hideout ?? card.Things ?? (object)card.Asset ?? card.Look ?? (object)card.Cursed) != null ? card : null;
        }

        /// <summary>A tag of the big picture was clicked: only things with that are shown, or all again.</summary>
        private void FilterBy(AnyKind kind, string tag)
        {
            StopTyping();
            if (kind == MoreKind.Map) _map = _map == tag ? null : tag; else _tags[kind] = _tags[kind] == tag ? null : tag;
            _cardScroll = default;
        }

        /// <summary>The big picture of the card under the mouse, and the list of maps to choose from.</summary>
        private void BrowserOver(DrawList d, Ui ui, EditorInput i)
        {
            float top = High - BrowserHeight;
            if (_menu)
            {
                _big = null;
                // While it's open the rest is blocked; on the click that opens it, it isn't yet.
                bool open = ui.Blocked;
                ui.Blocked = false;
                FilterMenu(d, ui, i, top, open);
                return;
            }
            bool on = OverBig(i);
            if ((_big = Pictured(i)) is not { } card) return;
            if (on) ui.Blocked = false; // it was for all that is behind this
            const float w = PreviewSize + 24f;
            float room = top - Hint - 8f - (Top + 6f);
            if (_aboutOf != card) About(card, w - 28f);
            float text = 26f + _aboutName.Count * 22f + _aboutLines.Count * 20f + (_aboutTags.Count > 0 ? _aboutTags[^1].y + 26f : 0f), size = Math.Clamp(room - text, 80f, PreviewSize);
            float h = size + text, x = Math.Clamp(_hoveredX - w / 2f, BrowserX + 8f, BrowserEnd - w - 8f), y = top - Hint - 8f - h;
            if (card == _hovered) _bigAt = (x, y, w, h); else (x, y) = (_bigAt.x, _bigAt.y);
            d.Box(x, y, w, h, CardBack, Theme.Faint, 8);
            Face(d, card, x + (w - size) / 2f, y + 10f, size);
            y += size + 14f;
            foreach (string line in _aboutName) { d.Text(x + 14f, y, w - 28f, 22f, line, 17, Ink, Align.Left, true); y += 22f; }
            foreach (string line in _aboutLines) { d.Text(x + 14f, y, w - 28f, 20f, line, 14, Dim); y += 20f; }
            (AnyKind kind, string tag)? hit = null;
            foreach (var (kind, tag, says, tx, ty, tw) in _aboutTags)
            {
                bool chosen = (kind == MoreKind.Map ? _map : _tags[kind]) == tag, over = on && ui.Over(x + 14f + tx, y + 4f + ty, tw, 19f);
                d.Fill(x + 14f + tx, y + 4f + ty, tw, 19f, chosen ? Theme.Blue : over ? Theme.DeepOver : Theme.Deep, 4);
                d.Text(x + 14f + tx, y + 4f + ty, tw, 19f, says, 12, chosen ? Theme.OnBlue : over ? Theme.Text : Theme.BlueText, Align.Middle);
                if (!over) continue;
                (ui.Tip, ui.TipX, ui.TipY) = (chosen ? "Show the others again" : "Show only things with this", x + 14f + tx + tw / 2f, y + 23f + ty);
                if (i.LeftDown) hit = (kind, tag);
            }
            if (hit is { } click) FilterBy(click.kind, click.tag);
            else if (on && (i.LeftDown || i.RightDown)) _big = null; // beside its tags: it goes away
        }

        /// <summary>The texts below the big picture, once for each card that is pointed at.</summary>
        private void About(Card card, float w)
        {
            _aboutOf = card;
            _aboutName = Ui.Wrap(card.Name, w, 17, true, 2);
            _aboutTags.Clear();
            List<string> lines = _aboutLines = new List<string>();
            if (card.Asset is { } a)
            {
                if (a != Hideout.Asset) lines.Add(AssetList.SizeOf(a, true));
                if (a == Barrier.Asset) lines.Add("Any size; only seen in the editor");
                else if (a == Hideout.Asset) { lines.Add("An outline on the floor: put it down,"); lines.Add("scale it and drag things into it"); }
                else { lines.Add("From " + card.Map); lines.Add(AssetList.UseOf(a)); }
                if (Works.Text(a.Id) is { } does) lines.Add(does);
                if (a.Table) lines.Add("Things can stand on it");
                if (a.Loose) lines.Add("Can be picked up");
                float x = 0f, y = 0f;
                void Tag(AnyKind kind, string tag, string says)
                {
                    float wide = Ui.Wide(says, 12, false) + 14f;
                    if (x > 0f && x + wide > w) (x, y) = (0f, y + 23f);
                    _aboutTags.Add((kind, tag, says, x, y, wide));
                    x += wide + 4f;
                }
                // What it can do is already in the lines.
                foreach (string tag in MoreTags.Of(a, MoreKind.Map)) Tag(MoreKind.Map, tag, tag);
                foreach (string tag in MoreTags.Of(a, MoreKind.FoundIn)) Tag(MoreKind.FoundIn, tag, "found in: " + tag);
                foreach (string tag in MoreTags.Of(a, MoreKind.Size)) Tag(MoreKind.Size, tag, tag);
                foreach (string tag in Tags.Of(a.Id)) Tag(Tags.KindOf(tag), tag, tag);
            }
            else if (card.Room is { } room)
            {
                lines.Add($"{card.Size}, {room.Items.Count} {(room.Items.Count == 1 ? "thing" : "things")} in it");
                lines.Add($"{Looks.Wall(room.Rooms[0].Wall).Name}, {Looks.Ground(room.Rooms[0].Ground).Name.ToLowerInvariant()}");
            }
            else if (card.Hideout is { } own)
            {
                if (card.Own) lines.Add($"{card.Size}, {own.Items.Count(o => o.Only == HideState.Blocked)} only when it is blocked");
                else lines.Add($"{card.Size}. Turn its back to a wall");
                lines.Add(card.Own ? "Players can hide here: made by you" : "Players can hide behind this");
            }
            else if (card.Things != null) { lines.Add(card.Size); lines.Add("Made by you"); }
            else if (card.Cursed != null)
            {
                lines.Add("Click it, then click where it has to be");
                lines.Add("The game picks which one is in a match");
                if (card.Cursed.Id == Cursed.Circle) lines.Add($"Lies on the floor, {Layout.CircleRadius:0.0} m free around it");
            }
            else
            {
                lines.Add(card.Look.Kind == LookKind.Wall ? "Click a room, or Shift+click one wall" : $"Click a room to change its {card.Look.Kind.ToString().ToLowerInvariant()}");
                lines.Add("From " + card.Map);
            }
        }

        /// <summary>Opens a list to choose from, above its button. What is in it doesn't change while it is open.</summary>
        private void OpenList(float x, float wide)
        {
            StopTyping();
            (_menu, _menuX, _menuWide) = (true, x, wide);
            _menuRows.Clear();
        }

        /// <summary>The tags of one kind.</summary>
        private void OpenMenu(AnyKind kind, float x)
        {
            OpenList(x, 180f);
            _menuRows.Add((kind, null, "Any " + ((TagKind)kind.Slot).ToString().ToLowerInvariant(), ""));
            foreach (var (name, count) in List.Choices(kind, _group, _search, Filter, _tags)) _menuRows.Add((kind, name, Capital(name), count.ToString()));
        }

        /// <summary>The other kinds, each below its name.</summary>
        private void OpenMore(float x)
        {
            OpenList(x, 230f);
            foreach (var (kind, name) in MoreButtons)
            {
                var all = List.Choices(kind, _group, _search, Filter, _tags);
                if (all.Count == 0) continue;
                _menuRows.Add((kind, null, name, null));
                foreach (var (tag, count) in all) _menuRows.Add((kind, tag, Capital(tag), count.ToString()));
            }
            if (_menuRows.Count == 0) _menuRows.Add((null, null, "Nothing to choose", null));
        }

        /// <summary>The game's maps, or the kinds of rooms or looks.</summary>
        private void OpenMaps(float x)
        {
            bool kinds = AssetList.HasKinds(_group) && _search == "";
            OpenList(x, kinds ? 230f : 340f);
            var all = List.Filters(kinds ? _group : AssetList.All);
            _menuRows.Add((null, null, kinds ? "All kinds" : "All maps", all.Sum(f => f.count).ToString()));
            if (!kinds)
            {
                TellLoaded();
                _menuRows.Add((null, AssetList.Loaded, AssetList.Loaded, List.CountLoaded().ToString()));
            }
            foreach (var (name, count) in all) _menuRows.Add((null, name, name, count.ToString()));
        }

        private void FilterMenu(DrawList d, Ui ui, EditorInput i, float top, bool open)
        {
            const float row = 28f;
            // With more than fits above the browser it gets more columns.
            int fit = Math.Max(1, (int)((top + 4f - Top - 6f - 12f) / row)), columns = (_menuRows.Count + fit - 1) / fit, rows = Math.Min(fit, (_menuRows.Count + columns - 1) / columns);
            float cw = _menuWide, w = cw * columns, x = MathF.Max(8f, MathF.Min(_menuX, BrowserEnd - w - 8f)), h = rows * row + 12f, y = top + 4f - h;
            d.Box(x, y, w, h, Theme.Surface, Theme.Edge, 8);
            for (int n = 0; n < _menuRows.Count; n++)
            {
                var (of, to, text, count) = _menuRows[n];
                float rx = x + n / rows * cw, ry = y + 6f + n % rows * row, tx = rx + 16f;
                if (count == null) { d.Text(tx, ry, cw - 32f, row - 1f, text, 13, Theme.BlueText, Align.Left, true); continue; }
                bool on = (of is { } its ? _tags[its] : Filter) == to, over = ui.Over(rx + 6f, ry, cw - 12f, row - 1f);
                if (on || over) d.Fill(rx + 6f, ry, cw - 12f, row - 1f, on ? Theme.Blue : Theme.Raised, 4);
                if (of == TagKind.Colour && to != null)
                {
                    d.Box(tx, ry + 6f, 15f, 15f, Swatches.GetValueOrDefault(to, Theme.Raised), Theme.Faint, 3);
                    tx += 24f;
                }
                d.Text(tx, ry, rx + cw - 64f - tx, row - 1f, text, 13, on ? Theme.OnBlue : Ink);
                d.Text(rx + cw - 60f, ry, 46f, row - 1f, count, 12, on ? Theme.OnBlue : Dim, Align.Right);
                if (!open || !over || !i.LeftDown) continue;
                // The list of "More" has no "any": a second click lets go.
                if (of is { } kind) _tags[kind] = on ? null : to;
                else Filter = to;
                _cardScroll = default;
            }
            if (open && (i.LeftDown || i.Escape)) _menu = false;
        }

        /// <summary>The colours of the tags, as far as one colour can say it.</summary>
        private static readonly Dictionary<string, uint> Swatches = new(StringComparer.Ordinal)
        {
            ["red"] = 0xD03A34FF, ["orange"] = 0xEE8A2EFF, ["yellow"] = 0xF2CF3BFF, ["green"] = 0x4F9A4AFF, ["blue"] = 0x3D78D6FF, ["purple"] = 0x8452B8FF, ["pink"] = 0xEE8FB6FF, ["brown"] = 0x7E5233FF,
            ["beige"] = 0xDCC8A0FF, ["black"] = 0x15161AFF, ["grey"] = 0x8A8D92FF, ["white"] = 0xF5F5F5FF, ["gold"] = 0xC9A03AFF, ["clear"] = 0x3B4458FF
        };
    }
}
