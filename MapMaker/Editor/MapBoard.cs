using System;
using System.Collections.Generic;
using MapMaker.Net;

namespace MapMaker.Editor
{
    /// <summary>
    /// The list behind the "Custom maps" pin in the lobby: a card for every map, a click votes for it. Like the editor it
    /// only says what to draw.
    /// </summary>
    public sealed class MapBoard
    {
        /// <param name="Status">What is going on while everybody gets ready; empty: nothing.</param>
        /// <param name="Problem">Why a custom map can't be started now; null: it can.</param>
        /// <param name="Damaged">Published maps of this player that can't be read.</param>
        public sealed record View(List<MapTable.Card> Cards, string Status, string Problem, bool Host, int Players, int Damaged)
        {
            /// <summary>How it goes with the maps of the private server; empty: well, null: there is no server.</summary>
            public string Server { get; init; }
        }

        private const float Wide = 1240f, High = 900f, Picture = 262f, CardW = 278f, CardH = 372f, Gap = 14f;
        private readonly Held _held = new();
        private Scrolling _scroll;
        private bool _voted; // only maps with votes are shown
        private List<MapTable.Card> _all, _withVotes;

        public bool IsOpen { get; private set; }
        /// <summary>The name of a picture of a map, or null while there is none.</summary>
        public Func<string, string> PictureOf = _ => null;
        public Action<string, bool> Vote = (_, _) => { };
        public Action Stop = () => { };
        /// <summary>The cards that were drawn last, and those of the next row: only these need a picture.</summary>
        public readonly List<MapTable.Card> Near = new();

        public void Open() => (IsOpen, _scroll, _voted) = (true, default, false);
        public void Close() { IsOpen = false; Near.Clear(); (_all, _withVotes) = (null, null); }

        public void Frame(DrawList d, EditorInput i, float width, View view)
        {
            var ui = new Ui(d, i, _held);
            if (!IsOpen) return;
            float x = (width - Wide) / 2f, y = (1080f - High) / 2f;
            d.Fill(0f, 0f, width, 1080f, 0x000000B0);
            d.Box(x, y, Wide, High, Theme.Surface, Theme.Edge, 12);
            d.Icon(x + 28f, y + 23f, 24f, "pin", Theme.BlueText);
            d.Text(x + 62f, y + 18f, 300f, 34f, "Custom maps", 22, Theme.Text, Align.Left, true);
            d.Text(x + 28f, y + 54f, Wide - 56f, 24f, view.Host ? "Vote for one or more maps, then get ready and start as with any other contract." : "Vote for one or more maps, then get ready. The host starts.", 15, Theme.Muted);
            if (ui.Button(x + Wide - 120f, y + 18f, 92f, 34f, "Close", false, true, Align.Middle, 0, 14, "close") || i.Escape) { Close(); return; }

            if (!string.IsNullOrEmpty(view.Server)) d.Text(x + 620f, y + 54f, Wide - 648f, 24f, Ui.Cut(view.Server, Wide - 648f, 15, false), 15, Theme.BlueText, Align.Right);

            if (!ReferenceEquals(_all, view.Cards)) (_all, _withVotes) = (view.Cards, view.Cards.FindAll(c => c.Votes > 0));
            // Among many maps those that the others voted for would be hard to find.
            if (_withVotes.Count == 0) _voted = false;
            else if ((_voted || view.Cards.Count > 8) && ui.Button(x + Wide - 290f, y + 18f, 156f, 34f, _voted ? "All maps" : "Maps with votes", _voted)) (_voted, _scroll) = (!_voted, default);
            List<MapTable.Card> cards = _voted ? _withVotes : view.Cards;
            Near.Clear();

            string say = view.Status != "" ? view.Status : view.Problem ?? (view.Damaged > 0 ? $"{view.Damaged} of your published maps can't be read: publish them again in the editor." : view.Players > 1 ? "Everybody here can play custom maps." : "");
            float foot = y + High - 52f;
            d.Text(x + 28f, foot, Wide - 200f, 34f, Ui.Cut(say, Wide - 200f, 15, false), 15, view.Status != "" ? Theme.BlueText : view.Problem != null ? Theme.Bad : view.Damaged > 0 ? Theme.Bad : Theme.Good);
            if (view.Status != "" && view.Host && ui.Button(x + Wide - 120f, foot, 92f, 34f, "Stop")) Stop();

            float left = x + 28f, top = y + 92f, wide = Wide - 56f, high = High - 92f - 64f;
            if (cards.Count == 0)
            {
#if OFFLINE
                d.Text(left, top + 20f, wide, 30f, view.Server != null ? "There are no maps yet. Open one of yours in the Map Editor on the main menu and choose Publish." : "There are no published maps yet. Open one of yours in the Map Editor on the main menu and choose Publish.", 17, Theme.Muted);
#else
                d.Text(left, top + 20f, wide, 30f, view.Server != null ? "There are no maps here or on the server yet. Open one of yours in the Map Editor on the main menu and choose Publish." : "There are no published maps yet. Open one of yours in the Map Editor on the main menu and choose Publish.", 17, Theme.Muted);
#endif
                return;
            }
            int columns = (int)((wide - 18f + Gap) / (CardW + Gap)), rows = (cards.Count + columns - 1) / columns;
            ui.Scroll(left, top, wide, high, rows * (CardH + Gap) - Gap, 150f, ref _scroll);
            bool inside = ui.Over(left, top, wide - 18f, high), busy = view.Status != "";
            MapTable.Card clicked = null;
            d.Clip(left, top, wide - 18f, high);
            for (int n = (int)(_scroll.At / (CardH + Gap)) * columns; n < cards.Count; n++)
            {
                float cx = left + n % columns * (CardW + Gap), cy = top + n / columns * (CardH + Gap) - _scroll.At;
                if (cy >= top + high + CardH + Gap) break;
                Near.Add(cards[n]);
                if (cy >= top + high) continue;
                bool over = inside && !busy && ui.Over(cx, cy, CardW, CardH);
                Card(d, cards[n], cx, cy, over);
                if (over && i.LeftDown) clicked = cards[n];
            }
            d.Unclip();
            if (clicked != null) Vote(clicked.Offer.Hash, !clicked.Mine);
        }

        private void Card(DrawList d, MapTable.Card card, float x, float y, bool over)
        {
            MapOffer map = card.Offer;
            d.Fill(x, y, CardW, CardH, Theme.Raised, 8);
            if (PictureOf(map.Hash) is { } picture) d.Picture(x + 8f, y + 8f, Picture, picture);
            else d.Text(x + 8f, y + 8f, Picture, Picture, card.Map == null ? $"Getting it: {card.Percent}%" : "", 15, Theme.Muted, Align.Middle);
            if (card.FromServer)
            {
                d.Fill(x + 14f, y + 14f, 58f, 22f, Theme.Glass, Theme.Round);
                d.Text(x + 14f, y + 14f, 58f, 22f, "Server", 13, Theme.BlueText, Align.Middle);
            }
            float w = CardW - 20f, ty = y + Picture + 14f;
            d.Text(x + 10f, ty, w, 26f, Ui.Cut(map.Name, w, 18, true), 18, Theme.Text, Align.Left, true);
            d.Text(x + 10f, ty + 26f, w, 20f, $"{map.Rooms} {(map.Rooms == 1 ? "room" : "rooms")}, {map.Floors} {(map.Floors == 1 ? "floor" : "floors")}", 14, Theme.Muted);
            d.Text(x + 10f, ty + 46f, w, 20f, Ui.Cut(string.IsNullOrEmpty(map.Maker) ? "" : "Made by " + map.Maker, w, 14, false), 14, Theme.Muted);
            d.Text(x + 10f, ty + 68f, w, 22f, card.Votes == 0 ? "Click to vote" : $"{card.Votes} {(card.Votes == 1 ? "vote" : "votes")}{(card.Mine ? ", also yours" : "")}", 15, card.Votes == 0 ? Theme.Muted : Theme.BlueText, Align.Left, card.Votes > 0);
            if (card.Mine) d.Outline(x, y, CardW, CardH, 3f, Theme.Blue);
            else if (over) d.Outline(x, y, CardW, CardH, 2f, Theme.Edge);
        }
    }
}
