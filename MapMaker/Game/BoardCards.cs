using System;
using System.Collections.Generic;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MapMaker.Game
{
    /// <summary>A page of polaroids on one of the game's corkboards, each with a picture, a name and a click. Hidden until <see cref="Shown"/> is set.</summary>
    internal sealed class BoardCards
    {
        internal sealed record Entry(string Id, string Name, string Under, Func<Texture2D> Picture, bool Chosen, Action Click)
        {
            /// <summary>The mouse came on the card.</summary>
            public Action Hover { get; init; }
            /// <summary>A plus sign instead of a picture.</summary>
            public bool Plus { get; init; }
        }

        private sealed class Card
        {
            public GameObject Root;
            public RectTransform Area, Shadow, Edge, Paper, Photo, Name, Under;
            public RawImage Picture;
            public GameObject Plus;
            public TextMeshProUGUI NameText, UnderText;
            public Entry Entry;
        }

        // Texts are a thousand times larger and scaled back, as the game does it. Closer to the player is -z.
        private const float TextScale = 0.001f, Front = -0.0015f, BarHeight = 0.0125f, High = 1.27f, Ask = 0.5f;
        private static readonly Color White = new(0.96f, 0.95f, 0.91f), Cream = new(0.90f, 0.85f, 0.70f), Ink = new(0.12f, 0.11f, 0.13f),
            Soft = new(0.32f, 0.31f, 0.34f), NoPicture = new(0.55f, 0.55f, 0.55f), Blank = new(0.80f, 0.79f, 0.75f), Mark = new(0.80f, 0.13f, 0.10f), Dark = new(0f, 0f, 0f, 0.35f);

        private readonly List<Card> _cards = new();
        private readonly Vector2 _size;
        private readonly int _columns, _rows;
        private readonly TextMeshProUGUI _emptyText, _pageText;
        private readonly GameObject _emptyPaper;
        private readonly Button _previous, _next;
        private IReadOnlyList<Entry> _entries = Array.Empty<Entry>();
        private int _page;
        private float _askAt;
        private string _empty = "";

        /// <param name="centre">From the middle of the parent, in its own units, like the size.</param>
        /// <param name="paper">For the cards; null: plain white.</param>
        public BoardCards(Transform parent, string name, Vector2 centre, Vector2 size, int columns, int rows, TMP_FontAsset font, Sprite paper)
        {
            (_size, _columns, _rows) = (size, columns, rows);
            Root = new GameObject(name);
            Root.SetActive(false);
            Root.layer = parent.gameObject.layer;
            RectTransform area = Root.AddComponent<RectTransform>();
            area.SetParent(parent, false);
            area.sizeDelta = size;
            area.anchoredPosition3D = new Vector3(centre.x, centre.y, Front);

            for (int i = 0; i < columns * rows; i++) _cards.Add(NewCard(i, font, paper));

            Image note = Picture(area, "Empty", null, White, false);
            note.rectTransform.sizeDelta = new Vector2(size.x * 0.7f, size.y * 0.24f);
            _emptyPaper = note.gameObject;
            _emptyText = Text(note.transform, "Text", font, Ink, 6f);
            _emptyText.enableWordWrapping = true;
            Place(_emptyText.rectTransform, Vector2.zero, new Vector2(size.x * 0.66f, size.y * 0.2f));

            // The arrows of the game's own pages, with the number between them.
            Tapes tapes = Tapes.Find();
            RectTransform bar = Part(area, "Pages");
            bar.sizeDelta = new Vector2(size.x, BarHeight);
            bar.anchoredPosition = new Vector2(0f, (BarHeight - size.y) / 2f);
            var arrow = new Vector2(BarHeight * 1.15f, BarHeight);
            _previous = TextButton(bar, "Previous", new Vector2(-0.021f, 0f), arrow, "<", tapes.Font ?? font, tapes.Tan, () => Turn(-1)).root.GetComponent<Button>();
            _next = TextButton(bar, "Next", new Vector2(0.021f, 0f), arrow, ">", tapes.Font ?? font, tapes.Tan, () => Turn(1)).root.GetComponent<Button>();
            Image strip = Picture(bar, "Page", tapes.Black, tapes.Black != null ? Color.white : Ink, false);
            strip.rectTransform.sizeDelta = new Vector2(0.024f, BarHeight * 0.72f);
            _pageText = Text(strip.transform, "Text", tapes.Font ?? font, Color.white, 6f);
            Place(_pageText.rectTransform, Vector2.zero, new Vector2(0.022f, BarHeight * 0.72f));
            Lay();
            Show();
        }

        public GameObject Root { get; }

        public bool Shown
        {
            get => Root != null && Root.activeSelf;
            set
            {
                if (Root == null || Root.activeSelf == value) return;
                _askAt = 0f;
                Root.SetActive(value);
            }
        }

        /// <summary>The text when there are no cards.</summary>
        public string Empty
        {
            get => _empty;
            set
            {
                if (_empty == value) return;
                _empty = value ?? "";
                if (_emptyText != null) _emptyText.text = _empty;
            }
        }

        /// <summary>Only when something changed. The page stays the same when it can.</summary>
        public void Set(IReadOnlyList<Entry> entries)
        {
            _entries = entries ?? Array.Empty<Entry>();
            if (Root != null) Show();
        }

        /// <summary>Asks again for the pictures that weren't there yet.</summary>
        public void Update()
        {
            if (Time.unscaledTime < _askAt || !Shown) return;
            _askAt = Time.unscaledTime + Ask;
            foreach (Card card in _cards)
                if (card.Entry != null && card.Picture.texture == null) Fetch(card);
        }

        public void Destroy()
        {
            if (Root != null) Object.Destroy(Root);
            _cards.Clear();
            _entries = Array.Empty<Entry>();
        }

        private int Pages => Math.Max(1, (_entries.Count + _cards.Count - 1) / Math.Max(1, _cards.Count));

        private void Turn(int by)
        {
            _page = (_page + by + Pages) % Pages;
            Show();
        }

        private void Show()
        {
            int pages = Pages;
            _page = Math.Clamp(_page, 0, pages - 1);
            _previous.interactable = _next.interactable = pages > 1;
            _pageText.text = $"{_page + 1} / {pages}";
            _emptyPaper.SetActive(_entries.Count == 0);
            for (int i = 0; i < _cards.Count; i++)
            {
                int at = _page * _cards.Count + i;
                Fill(_cards[i], at < _entries.Count ? _entries[at] : null);
            }
        }

        private void Lay()
        {
            float cellWide = _size.x / _columns, cellHigh = (_size.y - BarHeight) / _rows;
            float wide = Mathf.Min(cellWide * 0.92f, cellHigh * 0.95f / High), high = wide * High, photo = wide * 0.88f;
            for (int i = 0; i < _cards.Count; i++)
            {
                Card card = _cards[i];
                var size = new Vector2(wide, high);
                card.Area.sizeDelta = size;
                card.Area.anchoredPosition = new Vector2((i % _columns + 0.5f) * cellWide - _size.x / 2f, _size.y / 2f - (i / _columns + 0.5f) * cellHigh);
                card.Shadow.sizeDelta = card.Paper.sizeDelta = size;
                card.Shadow.anchoredPosition = new Vector2(wide * 0.02f, -wide * 0.03f);
                card.Edge.sizeDelta = size + new Vector2(wide, wide) * 0.08f;
                card.Photo.sizeDelta = new Vector2(photo, photo);
                card.Photo.anchoredPosition = new Vector2(0f, (high - photo) / 2f - wide * 0.06f);
                // What is left under the picture: the name and the smaller line.
                float bottom = high - photo - wide * 0.06f;
                Place(card.Name, new Vector2(0f, -high / 2f + bottom * 0.66f), new Vector2(photo, bottom * 0.58f));
                Place(card.Under, new Vector2(0f, -high / 2f + bottom * 0.24f), new Vector2(photo, bottom * 0.36f));
                Fit(card.NameText, bottom * 0.58f);
                Fit(card.UnderText, bottom * 0.36f);
            }
        }

        private static void Fit(TextMeshProUGUI text, float high)
        {
            text.fontSizeMax = high / TextScale * 0.9f;
            text.fontSizeMin = text.fontSizeMax * 0.45f;
        }

        private static void Fill(Card card, Entry entry)
        {
            Entry old = card.Entry;
            card.Entry = entry;
            if (card.Root.activeSelf != (entry != null)) card.Root.SetActive(entry != null);
            if (entry == null) { card.Picture.texture = null; return; }
            if (old?.Name != entry.Name) card.NameText.text = entry.Name ?? "";
            if (old?.Under != entry.Under) card.UnderText.text = entry.Under ?? "";
            if (card.Plus.activeSelf != entry.Plus) card.Plus.SetActive(entry.Plus);
            if (card.Edge.gameObject.activeSelf != entry.Chosen) card.Edge.gameObject.SetActive(entry.Chosen);
            Fetch(card);
        }

        private static void Fetch(Card card)
        {
            Texture2D picture = null;
            try { picture = card.Entry.Picture?.Invoke(); }
            catch (Exception ex) { Core.Warn($"No picture for \"{card.Entry.Name}\": {ex.Message}"); card.Entry = card.Entry with { Picture = null }; }
            bool there = picture != null;
            card.Picture.texture = there ? picture : null;
            card.Picture.color = there ? Color.white : card.Entry.Plus ? Blank : NoPicture;
            if (!there) return;
            // The middle of a picture that isn't square.
            float shape = (float)picture.width / picture.height;
            card.Picture.uvRect = shape > 1f ? new Rect((1f - 1f / shape) / 2f, 0f, 1f / shape, 1f) : new Rect(0f, (1f - shape) / 2f, 1f, shape);
        }

        private Card NewCard(int index, TMP_FontAsset font, Sprite paper)
        {
            RectTransform area = Part(Root.transform, "Card " + (index + 1));
            area.localRotation = Quaternion.Euler(0f, 0f, (index * 7 % 5 - 2) * 0.6f); // not all as straight
            var card = new Card { Root = area.gameObject, Area = area };
            card.Shadow = Picture(area, "Shadow", null, Dark, false).rectTransform;
            card.Edge = Picture(area, "Chosen", null, Mark, false).rectTransform;
            Image sheet = Picture(area, "Paper", paper, paper != null ? Color.white : White, true);
            card.Paper = sheet.rectTransform;
            card.Photo = Part(area, "Picture");
            card.Picture = card.Photo.gameObject.AddComponent<RawImage>();
            card.Picture.raycastTarget = false;
            card.Picture.color = NoPicture;
            // In parts of the picture, so it has its size.
            RectTransform plus = Part(card.Photo, "Plus");
            Fill(plus, Vector2.zero, Vector2.one);
            Fill(Picture(plus, "Across", null, Soft, false).rectTransform, new Vector2(0.22f, 0.44f), new Vector2(0.78f, 0.56f));
            Fill(Picture(plus, "Up", null, Soft, false).rectTransform, new Vector2(0.44f, 0.22f), new Vector2(0.56f, 0.78f));
            card.Plus = plus.gameObject;
            card.Plus.SetActive(false);
            card.NameText = Text(area, "Name", font, Ink, 5f);
            card.UnderText = Text(area, "Under", font, Soft, 3f);
            (card.Name, card.Under) = (card.NameText.rectTransform, card.UnderText.rectTransform);
            card.Edge.gameObject.SetActive(false);
            area.gameObject.SetActive(false);
            Clickable(area.gameObject, sheet, () => card.Entry?.Click?.Invoke());
            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enter.callback.AddListener((UnityAction<BaseEventData>)(_ =>
            {
                try { card.Entry?.Hover?.Invoke(); }
                catch (Exception ex) { Core.Fail("Pointing at a card went wrong: " + ex); }
            }));
            area.gameObject.AddComponent<EventTrigger>().triggers.Add(enter);
            return card;
        }

        private static void Fill(RectTransform area, Vector2 from, Vector2 to) => (area.anchorMin, area.anchorMax, area.offsetMin, area.offsetMax) = (from, to, Vector2.zero, Vector2.zero);

        /// <summary>The tape and the letters that the game uses for its own boards; null for what isn't there.</summary>
        internal readonly record struct Tapes(Sprite Black, Sprite Tan, TMP_FontAsset Font)
        {
            private const string Canvases = "---------- UI -----------/UI Canvases/";

            public static Tapes Find()
            {
                Transform root = GameObject.Find("---------- Systems ---------")?.transform;
                Transform title = root?.Find(Canvases + "Standalone Corkboard/Contract Selection UI Canvas/Title tape");
                Transform next = root?.Find(Canvases + "Wall Corkboard/Main Menu UI Canvas - DISABLE FOR BAKE/Server Browser/Next page");
                if (title == null || next == null) Core.Warn("CHECK BAD the game's tape for the boards isn't there; plain colours are used");
                return new Tapes(title?.GetComponent<Image>()?.sprite, next?.GetComponent<Image>()?.sprite, title?.Find("Text (TMP)")?.GetComponent<TextMeshProUGUI>()?.font);
            }
        }

        /// <summary>A strip of tape with a text that can be clicked.</summary>
        public static (GameObject root, Action<string> setText) TextButton(Transform parent, string name, Vector2 centre, Vector2 size, string text, TMP_FontAsset font, Sprite paper, Action click, bool white = false)
        {
            var root = new GameObject(name);
            root.SetActive(false);
            root.layer = parent.gameObject.layer;
            RectTransform area = root.AddComponent<RectTransform>();
            area.SetParent(parent, false);
            area.sizeDelta = size;
            area.anchoredPosition = centre;
            Image tape = root.AddComponent<Image>();
            tape.sprite = paper;
            tape.color = paper != null ? Color.white : white ? Ink : Cream;
            TextMeshProUGUI words = Text(area, "Text", font, white ? Color.white : Ink, 5f);
            Place(words.rectTransform, Vector2.zero, new Vector2(size.x * 0.9f, size.y));
            Fit(words, size.y);
            words.text = text;
            Clickable(root, tape, click);
            root.SetActive(true);
            return (root, to => { if (words != null) words.text = to; });
        }

        private static void Clickable(GameObject on, Graphic colours, Action click)
        {
            Button button = on.AddComponent<Button>();
            button.targetGraphic = colours;
            ColorBlock block = button.colors;
            block.normalColor = block.selectedColor = Color.white;
            block.highlightedColor = new Color(0.78f, 0.78f, 0.78f);
            block.pressedColor = new Color(0.6f, 0.6f, 0.6f);
            button.colors = block;
            button.onClick.AddListener((UnityAction)(() =>
            {
                try { click?.Invoke(); }
                catch (Exception ex) { Core.Fail("A click on the board went wrong: " + ex); }
            }));
        }

        private static RectTransform Part(Transform parent, string name)
        {
            var part = new GameObject(name) { layer = parent.gameObject.layer };
            RectTransform area = part.AddComponent<RectTransform>();
            area.SetParent(parent, false);
            return area;
        }

        private static Image Picture(Transform parent, string name, Sprite sprite, Color colour, bool clicks)
        {
            Image image = Part(parent, name).gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = colour;
            image.raycastTarget = clicks;
            return image;
        }

        private static TextMeshProUGUI Text(Transform parent, string name, TMP_FontAsset font, Color colour, float size)
        {
            RectTransform area = Part(parent, name);
            area.localScale = new Vector3(TextScale, TextScale, TextScale);
            TextMeshProUGUI text = area.gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) text.font = font;
            text.color = colour;
            text.alignment = TextAlignmentOptions.Center;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.richText = false; // a map's name is shown as it is
            text.raycastTarget = false;
            text.fontSize = text.fontSizeMax = size;
            text.fontSizeMin = size * 0.5f;
            text.enableAutoSizing = true;
            return text;
        }

        private static void Place(RectTransform text, Vector2 centre, Vector2 size)
        {
            text.anchoredPosition = centre;
            text.sizeDelta = size / TextScale;
        }
    }
}
