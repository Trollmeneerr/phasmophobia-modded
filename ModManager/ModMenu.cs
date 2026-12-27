using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Key = UnityEngine.InputSystem.Key;
using Object = UnityEngine.Object;
using Row = System.Collections.Generic.Dictionary<string, object>;

namespace ModManager
{
    /// <summary>
    /// The mod pages in the pause menu of the player's own journal: Mod Manager itself and the pages other mods add
    /// (<see cref="ModPages"/>), each with a button on the pause menu. Everything is copied from the game's Options page,
    /// so it looks and behaves like the rest of the book. One page object shows whichever page is open.
    /// </summary>
    public sealed class ModMenu
    {
        private const float RefreshSeconds = 0.5f, NoteSeconds = 5f;
        private const int MaxTextLength = 200;

        private readonly JournalController _journal;
        private readonly PauseMenuController _pause;
        private readonly GameObject _page;
        private readonly GameObject[] _gamePages;
        private readonly Transform _rows;
        private readonly GameObject _rowTemplate, _choiceTemplate;
        private readonly TextMeshProUGUI _title, _hint;
        private readonly Transform[] _tabs;
        private readonly GameObject _resetAll;
        private readonly ModPage _manager;

        // Pause menu buttons
        private readonly Transform _resume, _options, _leave;
        /// <summary>Distance between two pause buttons, in button heights.</summary>
        private const float ButtonSpacing = 1.25f;

        private readonly Vector3 _top, _bottom, _buttonScale;
        private readonly Vector2 _buttonSize;
        private readonly float _lowest;
        private readonly Sprite[] _sprites;
        private readonly Dictionary<ModPage, GameObject> _pageButtons = new();
        private string _shownButtons;
        private float _nextButtonCheck;

        // The open page
        private ModPage _open;
        /// <summary>The number of the open tab in the page's own list; Easy may leave some of those out.</summary>
        private int _tab;
        private bool _expertShown;
        private List<Row> _current = new();
        private readonly List<Transform> _rowObjects = new();
        private readonly List<Selectable> _hoverAreas = new();
        private string _signature, _pageHint, _note;
        private float _nextRefresh, _noteUntil, _resetSureUntil;
        private int _hovered = -1;
        /// <summary>Problems stay on screen when the mouse moves on; the page's own news goes before a row's description.</summary>
        private bool _noteIsProblem, _hintIsNews;

        // Typing in a text row, or waiting for a key
        private int _typingRow = -1, _inputFrame;
        private string _typed = "";
        private KeybindEntry _rebinding;

        /// <summary>False once the journal is gone, for example after a scene change.</summary>
        public bool Exists => _journal != null && _page != null;

        public ModMenu(JournalController journal)
        {
            _journal = journal;
            _pause = journal.field_Public_PauseMenuController_0;
            Transform options = _pause.optionsMenu.transform;

            // Built while inactive, so copied parts don't run before the game's own logic is removed from them.
            _page = new GameObject("Mod Manager Page");
            _page.SetActive(false);
            _page.layer = options.gameObject.layer;
            RectTransform rect = _page.AddComponent<RectTransform>();
            rect.SetParent(options.parent, false);
            CopyRect(options.Cast<RectTransform>(), rect);

            _title = Copy(Find(options, "Title (1)"), _page.transform).GetComponent<TextMeshProUGUI>();
            GameObject bar = Copy(Find(options, "ButtonGroup"), _page.transform);
            // The layout group keeps four places, like on the Options page; unused ones are invisible.
            _tabs = new[] { "Game Button", "Video Button", "Audio Button", "Controls Button" }.Select(n => Find(bar.transform, n)).ToArray();
            _sprites = _tabs.Select(t => t.GetComponent<Image>().sprite).ToArray();

            GameObject scroll = Copy(Find(options, "Game Settings/Scroll View"), _page.transform);
            _rows = Find(scroll.transform, "Viewport/Content");
            _rowTemplate = Copy(Find(_rows, "Cross Play"), _page.transform);
            _rowTemplate.SetActive(false);
            _choiceTemplate = Copy(Find(_rows, "Language"), _page.transform);
            _choiceTemplate.SetActive(false);
            for (int i = _rows.childCount - 1; i >= 0; i--) Object.DestroyImmediate(_rows.GetChild(i).gameObject);

            _resetAll = Copy(Find(options, "Apply"), _page.transform);
            SetButton(_resetAll.transform, "Reset keys", ResetAllKeys);

            GameObject hint = Copy(Find(options, "Title (1)"), _page.transform);
            hint.name = "Hint";
            hint.GetComponent<RectTransform>().anchoredPosition = new Vector2(-899f, -655f);
            _hint = hint.GetComponent<TextMeshProUGUI>();
            _hint.fontSizeMax = 46f;
            _hint.text = "";

            _gamePages = new[]
            {
                _pause.mainMenu, _pause.audioMenu, _pause.optionsMenu, _pause.playerStats, _pause.ghostStats, _pause.reportPage,
                _pause.recentPlayers, _pause.blockedPlayers, _pause.areYouSure != null ? _pause.areYouSure.gameObject : null
            }.Where(p => p != null).ToArray();

            _manager = new ModPage
            {
                ModId = "ModManager", Title = "Mod Manager", Visible = () => true,
                Tabs = new[] { "Mods", "Settings", "Keys", "General" }, Rows = ManagerRows
            };

            Transform home = _pause.mainMenu.transform;
            _resume = Find(home, "Resume");
            _options = Find(home, "Options");
            _leave = Find(home, "Leave");
            _top = _resume.localPosition;
            _bottom = _leave.localPosition;
            _buttonScale = _leave.localScale;
            _buttonSize = _leave.GetComponent<RectTransform>().sizeDelta;
            // The lowest a button's middle can go: half a button above the bottom of the page.
            var page = _leave.parent.GetComponent<RectTransform>();
            _lowest = page != null ? page.rect.yMin + _buttonSize.y * _buttonScale.y : _bottom.y;
            UpdatePauseButtons();
        }

        public void Update()
        {
            if (Time.unscaledTime >= _nextButtonCheck && _pause.mainMenu.activeInHierarchy) UpdatePauseButtons();
            if (!_page.activeSelf) return;

            // The game doesn't know this page: make room when it opens one of its own, or closes the pause menu.
            if (!_page.activeInHierarchy || _gamePages.Any(p => p != null && p.activeSelf))
            {
                StopInput();
                _page.SetActive(false);
                return;
            }
            if (_typingRow >= 0 || _rebinding != null) KeybindManager.CaptureKeys();
            if (_typingRow >= 0) ListenForText();
            else if (_rebinding != null) ListenForKey();
            if (Time.unscaledTime >= _nextRefresh) Refresh();
            else UpdateHint();
        }

        // ── Pause menu ──────────────────────────────────────────────────────────

        /// <summary>A button for Mod Manager and every visible mod page, with equal space between all of them.</summary>
        private void UpdatePauseButtons()
        {
            _nextButtonCheck = Time.unscaledTime + RefreshSeconds;
            var pages = new List<ModPage> { _manager };
            pages.AddRange(ModPages.Pages.Where(p => ModToggleManager.IsModEnabled(p.ModId) && IsVisible(p)));
            string shown = string.Join("|", pages.Select(p => p.Title));
            if (shown == _shownButtons) return;
            _shownButtons = shown;

            var order = new List<Transform> { _resume, _options };
            foreach (ModPage page in pages)
            {
                if (!_pageButtons.TryGetValue(page, out GameObject button) || button == null)
                {
                    button = Copy(_leave, _leave.parent);
                    button.name = page.Title;
                    ModPage target = page;
                    SetButton(button.transform, page.Title, () => Open(target));
                    // A different piece of tape than its neighbours.
                    button.GetComponent<Image>().sprite = _sprites[(_pageButtons.Count + 1) % _sprites.Length];
                    _pageButtons[page] = button;
                }
                button.SetActive(true);
                order.Add(button.transform);
            }
            foreach (var (page, button) in _pageButtons)
                if (button != null && !pages.Contains(page)) button.SetActive(false);
            order.Add(_leave);

            // All the same piece of tape as Leave Game (the game's Resume and Options are wider and narrower), with a gap
            // between them. More buttons use the empty page below; only when that is full too do they get smaller.
            float height = _buttonSize.y * _buttonScale.y;
            int gaps = order.Count - 1;
            float wanted = Mathf.Max((_top.y - _bottom.y) / gaps, height * ButtonSpacing);
            float step = Mathf.Min(wanted, (_top.y - _lowest) / gaps);
            float scale = Mathf.Min(1f, step / (height * ButtonSpacing));
            for (int i = 0; i < order.Count; i++)
            {
                order[i].localPosition = _top - new Vector3(0f, step * i, 0f);
                order[i].localScale = _buttonScale * scale;
                var rect = order[i].GetComponent<RectTransform>();
                if (rect != null) rect.sizeDelta = _buttonSize;
            }
        }

        private void Open(ModPage page)
        {
            foreach (GameObject gamePage in _gamePages) gamePage.SetActive(false);
            _open = page;
            _page.SetActive(true);
            ShowTab(0);
        }

        private void ShowTab(int tab)
        {
            StopInput();
            _tab = tab;
            _signature = null;
            _note = null;
            _pageHint = null;
            _hintIsNews = false;
            _resetSureUntil = 0f;
            _title.text = _open.Title;
            LayTabs();
            Refresh();
            _journal.PlayPageTurn();
        }

        /// <summary>Puts the tabs for Easy or Expert next to each other.</summary>
        private void LayTabs()
        {
            _expertShown = DevOptions.Expert;
            List<int> shown = EasyView.Tabs(_open, _expertShown, _tabs.Length);
            if (!shown.Contains(_tab)) _tab = shown.FirstOrDefault();
            for (int i = 0; i < _tabs.Length; i++)
            {
                bool used = i < shown.Count;
                foreach (Graphic graphic in _tabs[i].GetComponentsInChildren<Graphic>(true)) graphic.enabled = used;
                _tabs[i].GetComponent<Button>().enabled = used;
                if (!used) continue;
                int tab = shown[i];
                SetButton(_tabs[i], _open.Tabs[tab], () => ShowTab(tab));
                Mark(_tabs[i], tab == _tab);
            }
        }

        // ── Rows ────────────────────────────────────────────────────────────────

        /// <summary>Asks the page for its rows again. Only builds new rows when they are different ones.</summary>
        private void Refresh()
        {
            _nextRefresh = Time.unscaledTime + RefreshSeconds;
            if (_expertShown != DevOptions.Expert) LayTabs();
            List<Row> rows;
            try
            {
                rows = EasyView.Rows(_open.Rows(_tab) ?? new List<Row>(), _expertShown);
            }
            catch (Exception ex)
            {
                ModLog.ErrorOnce($"The page {_open.Title} > {_open.Tabs[_tab]} has a problem: {ex}");
                rows = new List<Row> { new() { ["type"] = "info", ["name"] = "This page has a problem", ["value"] = ex.Message, ["note"] = ex.Message } };
            }
            string hint = rows.Where(r => Str(r, "type") == "hint").Select(r => Str(r, "value")).LastOrDefault() ?? "";
            if (_pageHint != null && hint != _pageHint) _hintIsNews = true;
            _pageHint = hint;
            rows = rows.Where(r => Str(r, "type") != "hint").ToList();

            string signature = string.Join("\n", rows.Select(r => Str(r, "type") == "line" ? "line" : $"{Str(r, "type")}|{Str(r, "name")}|{Str(r, "label")}|{Str(r, "label2")}"));
            _current = rows;
            if (signature != _signature)
            {
                // Typing stops when its row is gone.
                if (_typingRow >= 0) StopInput();
                _signature = signature;
                Build();
            }
            for (int i = 0; i < rows.Count; i++) Show(i);

            _resetAll.SetActive(_open == _manager && _tab == KeysTab);
            Label(_resetAll.transform, Time.unscaledTime < _resetSureUntil ? "Sure?" : "Reset keys");
            UpdateHint();
        }

        /// <summary>The line under the page: what to do now, what just happened, or what the row under the mouse is for.</summary>
        private void UpdateHint()
        {
            int hovered = _hoverAreas.FindIndex(a => a != null && a.isPointerInside);
            if (hovered != _hovered)
            {
                _hovered = hovered;
                if (hovered >= 0)
                {
                    _hintIsNews = false;
                    if (!_noteIsProblem) _note = null;
                }
            }
            string about = hovered >= 0 && hovered < _current.Count && !_hintIsNews ? Str(_current[hovered], "note") : "";
            string text = _typingRow >= 0 ? "Type it and press Enter. Esc: cancel. Ctrl+V: paste"
                : _rebinding != null ? $"Press the new key for {KeybindManager.NameOf(_rebinding)}. Delete: no key. Esc: cancel"
                : _note != null && Time.unscaledTime < _noteUntil ? _note
                : about != "" ? about : _pageHint ?? "";
            if (_hint.text != text) _hint.text = text;
        }

        private void Build()
        {
            foreach (Transform row in _rowObjects) Object.DestroyImmediate(row.gameObject);
            _rowObjects.Clear();
            _hoverAreas.Clear();
            for (int i = 0; i < _current.Count; i++)
            {
                Transform row = Create(_current[i], i);
                _rowObjects.Add(row);
                _hoverAreas.Add(AddHoverArea(row));
            }
        }

        private Transform Create(Row row, int i)
        {
            string type = Str(row, "type");
            bool choice = type is "info" or "choice" or "line" or "pair";
            GameObject copy = Copy((choice ? _choiceTemplate : _rowTemplate).transform, _rows);
            copy.name = Str(row, "name");
            copy.SetActive(true);
            Transform t = copy.transform;
            float width = copy.GetComponent<RectTransform>().sizeDelta.x;
            var title = Find(t, "Title").GetComponent<TextMeshProUGUI>();
            title.text = Str(row, "name");
            title.enableAutoSizing = true;
            title.fontSizeMin = 28f;
            title.overflowMode = TextOverflowModes.Ellipsis;

            if (choice)
            {
                var value = Find(t, "Selection").GetComponent<TextMeshProUGUI>();
                value.enableWordWrapping = false;
                value.enableAutoSizing = true;
                value.fontSizeMin = 28f;
                Transform left = Find(t, "LanguageLeft"), right = Find(t, "LanguageRight");
                switch (type)
                {
                    case "line":
                        // One text over the whole width, a little smaller than a title, so long lines stay readable.
                        left.gameObject.SetActive(false);
                        right.gameObject.SetActive(false);
                        value.gameObject.SetActive(false);
                        Place(title.transform, 0f, width - 20f);
                        title.enableWordWrapping = false;
                        title.fontSizeMax = 72f;
                        title.fontSizeMin = 30f;
                        title.overflowMode = TextOverflowModes.Ellipsis;
                        break;
                    case "info":
                        // Without arrows the value gets their room too.
                        left.gameObject.SetActive(false);
                        right.gameObject.SetActive(false);
                        Place(title.transform, 0f, 830f);
                        Place(value.transform, 850f, width - 20f);
                        Readable(value);
                        break;
                    case "pair":
                        // Two choices on one line: a small one where the title was, and a wide one on the right.
                        title.gameObject.SetActive(false);
                        Transform left2 = Copy(left, t).transform, value2 = Copy(value.transform, t).transform, right2 = Copy(right, t).transform;
                        left2.name = "Left2";
                        value2.name = "Selection2";
                        right2.name = "Right2";
                        // "< 50 bits >   < Ghost hunt >": a clear gap between the two choices.
                        Center(left2, 60f, width);
                        Place(value2, 120f, 340f);
                        Center(right2, 395f, width);
                        Center(left, 560f, width);
                        Place(value.transform, 620f, 1480f);
                        Readable(value);
                        var small = value2.GetComponent<TextMeshProUGUI>();
                        Readable(small);
                        small.fontSizeMax = Mathf.Min(small.fontSizeMax, 46f);
                        SetButton(left2, "<", Use(i, r => Move(r, -1, "2")));
                        SetButton(right2, ">", Use(i, r => Move(r, 1, "2")));
                        SetButton(left, "<", Use(i, r => Move(r, -1)));
                        SetButton(right, ">", Use(i, r => Move(r, 1)));
                        break;
                    default:
                        // Between the arrows, never over them.
                        Place(value.transform, 1112f, 1478f);
                        Readable(value);
                        SetButton(left, "<", Use(i, r => Move(r, -1)));
                        SetButton(right, ">", Use(i, r => Move(r, 1)));
                        break;
                }
                return t;
            }

            Transform on = Find(t, "On"), off = Find(t, "Off");
            switch (type)
            {
                case "toggle":
                    SetButton(on, "On", Use(i, r => Call(r, "set", true)));
                    SetButton(off, "Off", Use(i, r => Call(r, "set", false)));
                    break;
                case "button":
                    // Both buttons dark: they are actions, not an On/Off choice where one is faded.
                    SetButton(on, Str(row, "label"), Use(i, r => (r.GetValueOrDefault("click") as Action)?.Invoke()));
                    MakeDark(on);
                    if (row.ContainsKey("label2"))
                    {
                        SetButton(off, Str(row, "label2"), Use(i, r => (r.GetValueOrDefault("click2") as Action)?.Invoke()));
                        MakeDark(off);
                    }
                    else
                    {
                        // One button gets the room of both, so a longer label like "Log in with Twitch" stays readable.
                        Widen(on, off);
                        off.gameObject.SetActive(false);
                    }
                    foreach (Transform b in new[] { on, off }) Readable(b.GetComponentInChildren<TextMeshProUGUI>(true), 28f);
                    break;
                case "text":
                    SetButton(on, "", () => StartTyping(i));
                    MakeDark(on);
                    if (Flag(row, "paste")) SetButton(off, "Paste", Use(i, r => Call(r, "set", Clipboard())));
                    else SetButton(off, "Clear", Use(i, r => Call(r, "set", "")));
                    break;
                case "key":
                    SetButton(on, "", () => StartRebind(i));
                    SetButton(off, "Reset", Use(i, r => SetKey((KeybindEntry)r["entry"], ((KeybindEntry)r["entry"]).DefaultKey)));
                    MakeDark(on);
                    MakeDark(off);
                    break;
                case "fixed":
                    SetButton(on, Str(row, "label"), null);
                    off.gameObject.SetActive(false);
                    break;
                default:
                    on.gameObject.SetActive(false);
                    off.gameObject.SetActive(false);
                    break;
            }
            return t;
        }

        /// <summary>Puts the current values of row <paramref name="i"/> on screen.</summary>
        private void Show(int i)
        {
            Row row = _current[i];
            Transform t = _rowObjects[i];
            switch (Str(row, "type"))
            {
                case "info":
                case "choice":
                    Label(Find(t, "Selection"), Str(row, "value"));
                    break;
                case "line":
                    Label(Find(t, "Title"), Str(row, "name"));
                    break;
                case "pair":
                    Label(Find(t, "Selection"), Str(row, "value"));
                    Label(Find(t, "Selection2"), Str(row, "value2"));
                    break;
                case "toggle":
                    bool on = Flag(row, "on");
                    Mark(Find(t, "On"), on);
                    Mark(Find(t, "Off"), !on);
                    break;
                case "button":
                    Label(Find(t, "On"), Str(row, "label"));
                    if (row.ContainsKey("label2")) Label(Find(t, "Off"), Str(row, "label2"));
                    break;
                case "text":
                    string value = Str(row, "value");
                    bool secret = Flag(row, "secret");
                    Label(Find(t, "On"), i == _typingRow ? (secret ? new string('*', _typed.Length) : _typed) + "_"
                        : value == "" ? "(empty)" : secret ? "******" : value);
                    break;
                case "key":
                    var entry = (KeybindEntry)row["entry"];
                    Label(Find(t, "On"), entry == _rebinding ? "..." : entry.CurrentKey == Key.None ? "None" : KeybindManager.FormatKeyName(entry.CurrentKey));
                    break;
            }
        }

        /// <summary>A click on row <paramref name="i"/>, done with its latest values; afterwards the page is shown again.</summary>
        private Action Use(int i, Action<Row> action) => () =>
        {
            if (i >= _current.Count) return;
            Row row = _current[i];
            StopInput();
            _note = null;
            try
            {
                action(row);
                // Unless the action itself had something to say.
                if (_note == null) Note(Str(row, "note"));
            }
            catch (Exception ex)
            {
                ModLog.ErrorOnce($"'{Str(row, "name")}' on the page {_open.Title} failed: {ex}");
                Note(ex.Message, true);
            }
            Refresh();
        };

        /// <param name="which">"" for the first choice of a row, "2" for the second one of a "pair" row.</param>
        private static void Move(Row row, int step, string which = "")
        {
            string[] options = row.GetValueOrDefault("options" + which) switch
            {
                string[] list => list,
                Func<string[]> get => get(),
                _ => Array.Empty<string>()
            };
            if (options.Length == 0) return;
            string current = Str(row, "value" + which);
            int index = Array.FindIndex(options, o => string.Equals(o, current, StringComparison.OrdinalIgnoreCase));
            // An unknown value (-1) goes to the first or last option.
            Call(row, "set" + which, options[index < 0 && step < 0 ? options.Length - 1 : (index + step + options.Length) % options.Length]);
        }

        private void Note(string text, bool problem = false)
        {
            if (string.IsNullOrEmpty(text)) return;
            _note = text;
            _noteIsProblem = problem;
            _noteUntil = Time.unscaledTime + NoteSeconds;
        }

        // ── Mod Manager's own page ──────────────────────────────────────────────

        private const int ModsTab = 0, SettingsTab = 1, KeysTab = 2;

        private static List<Row> ManagerRows(int tab)
        {
            List<Row> rows = tab switch
            {
                ModsTab => ModRows(),
                SettingsTab => SettingRows(),
                KeysTab => KeyRows(),
                _ => GeneralRows()
            };
            if (SettingsFiles.Problem != null) rows.Add(Hint(SettingsFiles.Problem));
            return rows;
        }

        private static List<Row> ModRows()
        {
            var rows = new List<Row>();
            foreach (var (name, reason) in ModList.Failed())
                rows.Add(MenuRow.Info(name, "Not working", $"{name} doesn't work: {reason}. MelonLoader/Latest.log says more"));
            bool qol = false;
            foreach (ModInfo mod in ModList.Loaded())
            {
                if (mod.InQol && !qol)
                {
                    qol = true;
                    rows.Add(new Row { ["type"] = "line", ["heading"] = true, ["name"] = ModList.DisplayName(ModList.Qol, null).ToUpperInvariant() });
                }
                if (mod.Old)
                    rows.Add(MenuRow.Info(mod.Name, "Old version", "The old separate mod is still installed. Close the game and click Remove next to it in the launcher"));
                if (!mod.CanToggle)
                {
                    rows.Add(new Row { ["type"] = "fixed", ["name"] = mod.Name, ["label"] = "Always on", ["note"] = mod.Description, ["expert"] = true });
                    continue;
                }
                string id = mod.Id;
                rows.Add(MenuRow.Toggle(mod.Name, ModToggleManager.IsModEnabled(id), on =>
                {
                    ModToggleManager.SetModEnabled(id, on);
                    if (ModToggleManager.LastProblem != null) throw new InvalidOperationException(ModToggleManager.LastProblem);
                }, mod.Description));
            }
            rows.Add(Hint("Point at a mod to see what it does. You don't need to restart"));
            return rows;
        }

        private static List<Row> SettingRows()
        {
            var rows = new List<Row>();
            foreach (var (modId, settings) in ModSettings.Current().OrderBy(m => ModList.DisplayName(m.ModId, null), StringComparer.OrdinalIgnoreCase))
            {
                rows.Add(Heading(modId, null));
                rows.AddRange(settings);
            }
            rows.Add(Hint(DevOptions.Expert ? "Point at a setting to see what it does" : "More options: General > Menu > Expert"));
            return rows;
        }

        private static List<Row> KeyRows()
        {
            var rows = new List<Row>();
            HashSet<string> loaded = ModList.Loaded().Select(m => m.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<KeybindEntry> keys = KeybindManager.Entries.Where(e => !e.BuiltIn || loaded.Contains(e.ModId)).ToList();
            bool anyConflict = false;
            foreach (var group in keys.GroupBy(e => e.ModId, StringComparer.OrdinalIgnoreCase)
                         .OrderBy(g => ModList.DisplayName(g.Key, g.First().ModName), StringComparer.OrdinalIgnoreCase))
            {
                rows.Add(Heading(group.Key, group.First().ModName));
                foreach (KeybindEntry entry in group)
                {
                    string name = KeybindManager.NameOf(entry);
                    List<string> same = KeybindManager.GetConflicts(entry).Where(keys.Contains).Select(KeybindManager.NameOf).ToList();
                    anyConflict |= same.Count > 0;
                    rows.Add(new Row
                    {
                        ["type"] = "key", ["entry"] = entry,
                        ["name"] = same.Count == 0 ? name : $"{name}\n(same key as {same[0]}{(same.Count > 1 ? $" +{same.Count - 1}" : "")})",
                        ["note"] = same.Count == 0 ? $"{name}. Click the key to change it; Reset makes it {KeybindManager.FormatKeyName(entry.DefaultKey)} again"
                            : $"This key also does: {string.Join(", ", same)}. Click it to pick another one"
                    });
                }
            }
            rows.Add(Hint(keys.Count == 0 ? "None of your mods use keys"
                : anyConflict ? "Some keys do two things at once: look for \"same key as\"" : "Click a key to change it"));
            return rows;
        }

        private const string Easy = "Easy", Expert = "Expert";
        private static readonly string[] Views = { Easy, Expert };

        private static List<Row> GeneralRows() => new()
        {
            MenuRow.Choice("Menu", DevOptions.Expert ? Expert : Easy, Views, v => DevOptions.SetExpert(v == Expert),
                "Easy: only what you need. Expert: every setting. Your settings stay the same"),
            MenuRow.Choice("Theme", ModTheme.Names[Array.IndexOf(ModTheme.Ids, ModTheme.Id)], ModTheme.Names, name => ModTheme.Set(ModTheme.Ids[Array.IndexOf(ModTheme.Names, name)]),
                "The colours of the map editor, the launcher and the messages of the mods. It works at once"),
            MenuRow.Toggle("Developer logging", DevOptions.LoggingOn, DevOptions.SetLogging,
                "On: all mods write what they do to MelonLoader/Latest.log, to find a problem. Off: only errors", expert: true),
            Hint(DevOptions.Expert ? "Easy hides the settings you rarely need" : "Expert shows every setting of your mods")
        };

        /// <summary>A line with the name of the mod that the rows below it belong to.</summary>
        private static Row Heading(string modId, string modName)
        {
            // The book order's "off" is A to Z, a choice of its own.
            bool on = modId is "PrivateServer" or "GhostBookOrderMod" || ModToggleManager.IsModEnabled(modId);
            return new Row { ["type"] = "line", ["heading"] = true, ["name"] = ModList.DisplayName(modId, modName).ToUpperInvariant() + (on ? "" : " (OFF)") };
        }

        private static Row Hint(string text) => new() { ["type"] = "hint", ["value"] = text };

        // ── Typing ──────────────────────────────────────────────────────────────

        private void StartTyping(int i)
        {
            bool cancel = _typingRow == i;
            StopInput();
            if (!cancel && i < _current.Count)
            {
                _typingRow = i;
                _inputFrame = Time.frameCount;
                _typed = Flag(_current[i], "secret") ? "" : Str(_current[i], "value");
                KeybindManager.CaptureKeys();
            }
            Refresh();
        }

        private void StopInput()
        {
            _typingRow = -1;
            _typed = "";
            _rebinding = null;
        }

        private void ListenForText()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || Time.frameCount == _inputFrame || !keyboard.anyKey.wasPressedThisFrame) return;

            if (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame)
            {
                int row = _typingRow;
                string text = _typed.Trim();
                Use(row, r => Call(r, "set", text))();
                return;
            }
            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                StopInput();
                Refresh();
                return;
            }

            if (keyboard.backspaceKey.wasPressedThisFrame && _typed.Length > 0) _typed = _typed[..^1];
            else if (keyboard.ctrlKey.isPressed && keyboard.vKey.wasPressedThisFrame) _typed += Clipboard();
            else
            {
                bool shift = keyboard.shiftKey.isPressed;
                foreach (var (key, normal, shifted) in TypedKeys)
                    if (IsPressed(keyboard, key)) _typed += shift ? shifted : normal;
            }
            if (_typed.Length > MaxTextLength) _typed = _typed[..MaxTextLength];
            Refresh();
        }

        private static readonly (Key Key, char Normal, char Shifted)[] TypedKeys = BuildTypedKeys();

        private static (Key, char, char)[] BuildTypedKeys()
        {
            var keys = new List<(Key, char, char)>();
            for (Key k = Key.A; k <= Key.Z; k++) keys.Add((k, (char)('a' + (k - Key.A)), (char)('A' + (k - Key.A))));
            for (Key k = Key.Digit1; k <= Key.Digit9; k++) keys.Add((k, (char)('1' + (k - Key.Digit1)), (char)('1' + (k - Key.Digit1))));
            keys.Add((Key.Digit0, '0', '0'));
            for (Key k = Key.Numpad0; k <= Key.Numpad9; k++) keys.Add((k, (char)('0' + (k - Key.Numpad0)), (char)('0' + (k - Key.Numpad0))));
            keys.Add((Key.Minus, '-', '_'));
            keys.Add((Key.NumpadMinus, '-', '-'));
            keys.Add((Key.Period, '.', '.'));
            keys.Add((Key.NumpadPeriod, '.', '.'));
            keys.Add((Key.Semicolon, ';', ':'));
            keys.Add((Key.Slash, '/', '?'));
            keys.Add((Key.Space, ' ', ' '));
            return keys.ToArray();
        }

        private static string Clipboard()
        {
            try
            {
                return (GUIUtility.systemCopyBuffer ?? "").Trim();
            }
            catch (Exception)
            {
                return "";
            }
        }

        // ── Keybinds ────────────────────────────────────────────────────────────

        private void StartRebind(int i)
        {
            if (i >= _current.Count) return;
            var entry = (KeybindEntry)_current[i]["entry"];
            bool cancel = _rebinding == entry;
            StopInput();
            if (!cancel)
            {
                _rebinding = entry;
                _inputFrame = Time.frameCount;
                KeybindManager.CaptureKeys();
            }
            Refresh();
        }

        private void ListenForKey()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || Time.frameCount == _inputFrame || !keyboard.anyKey.wasPressedThisFrame) return;

            if (keyboard.escapeKey.wasPressedThisFrame)
            {
                StopInput();
                Refresh();
                return;
            }
            foreach (Key key in KeybindManager.AllKeys)
            {
                if (key is Key.None or Key.Escape or Key.IMESelected || !IsPressed(keyboard, key)) continue;
                SetKey(_rebinding, key == Key.Delete ? Key.None : key);
                Refresh();
                return;
            }
        }

        private static bool IsPressed(Keyboard keyboard, Key key)
        {
            try
            {
                return keyboard[key].wasPressedThisFrame;
            }
            catch (Exception)
            {
                return false; // not every value in the list is a real key
            }
        }

        private void SetKey(KeybindEntry entry, Key key)
        {
            _rebinding = null;
            entry.CurrentKey = key;
            KeybindManager.Save();
            KeybindEntry other = KeybindManager.GetConflicts(entry).FirstOrDefault(e => _current.Any(r => r.GetValueOrDefault("entry") == e));
            if (other != null) Note($"{KeybindManager.FormatKeyName(key)} is also used for {KeybindManager.NameOf(other)}: both happen when you press it", true);
        }

        private void ResetAllKeys()
        {
            StopInput();
            if (Time.unscaledTime >= _resetSureUntil)
            {
                _resetSureUntil = Time.unscaledTime + NoteSeconds;
                Note("Click again to give all mods their usual keys back", true);
            }
            else
            {
                _resetSureUntil = 0f;
                KeybindManager.ResetDefaults();
                Note("All mods have their usual keys back", true);
            }
            Refresh();
        }

        // ── Helpers ─────────────────────────────────────────────────────────────

        private static string Str(Row row, string key) => row.GetValueOrDefault(key)?.ToString() ?? "";

        private static bool Flag(Row row, string key) => row.GetValueOrDefault(key) is true;

        private static void Call<T>(Row row, string key, T value) => (row.GetValueOrDefault(key) as Action<T>)?.Invoke(value);

        private static bool IsVisible(ModPage page)
        {
            try
            {
                return page.Visible == null || page.Visible();
            }
            catch (Exception ex)
            {
                ModLog.ErrorOnce($"The {page.Title} page is hidden because of a problem: {ex}");
                return false;
            }
        }

        /// <summary>
        /// Lets the row know when the mouse is over its text or buttons. It looks the same, can't be reached with a controller,
        /// and the list still scrolls through it.
        /// </summary>
        private static Selectable AddHoverArea(Transform row)
        {
            foreach (TextMeshProUGUI text in row.GetComponentsInChildren<TextMeshProUGUI>()) text.raycastTarget = true;
            var area = row.gameObject.AddComponent<Selectable>();
            area.transition = Selectable.Transition.None;
            Navigation navigation = area.navigation;
            navigation.mode = Navigation.Mode.None;
            area.navigation = navigation;
            return area;
        }

        private static Transform Find(Transform parent, string path) =>
            parent.Find(path) ?? throw new InvalidOperationException($"'{path}' is missing in '{parent.name}'");

        private static GameObject Copy(Transform original, Transform parent)
        {
            GameObject copy = Object.Instantiate((Object)original.gameObject, parent, false).Cast<GameObject>();
            copy.name = original.name;
            // These would put the game's own (translated) text back.
            foreach (TextLocaliserUI localiser in copy.GetComponentsInChildren<TextLocaliserUI>(true)) Object.DestroyImmediate(localiser);
            return copy;
        }

        private static void CopyRect(RectTransform from, RectTransform to)
        {
            to.anchorMin = from.anchorMin;
            to.anchorMax = from.anchorMax;
            to.pivot = from.pivot;
            to.sizeDelta = from.sizeDelta;
            to.localRotation = from.localRotation;
            to.localScale = from.localScale;
            to.anchoredPosition3D = from.anchoredPosition3D;
        }

        /// <summary>Puts a part of a row from <paramref name="from"/> to <paramref name="to"/>, measured from the row's left edge.</summary>
        private static void Place(Transform part, float from, float to)
        {
            var rect = part.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
            rect.sizeDelta = new Vector2(to - from, rect.sizeDelta.y);
            rect.anchoredPosition = new Vector2((from + to) / 2f, rect.anchoredPosition.y);
        }

        /// <summary>Shrinks a long text only down to a size that can still be read; past that it ends in "...".</summary>
        private static void Readable(TextMeshProUGUI text, float min = 30f)
        {
            text.enableWordWrapping = false;
            if (!text.enableAutoSizing) text.fontSizeMax = text.fontSize;
            text.enableAutoSizing = true;
            text.fontSizeMin = min;
            text.overflowMode = TextOverflowModes.Ellipsis;
        }

        /// <summary>Stretches <paramref name="first"/> over the room of itself and <paramref name="second"/>.</summary>
        private static void Widen(Transform first, Transform second)
        {
            var a = first.GetComponent<RectTransform>();
            var b = second.GetComponent<RectTransform>();
            float from = Mathf.Min(a.anchoredPosition.x - a.sizeDelta.x / 2f, b.anchoredPosition.x - b.sizeDelta.x / 2f);
            float to = Mathf.Max(a.anchoredPosition.x + a.sizeDelta.x / 2f, b.anchoredPosition.x + b.sizeDelta.x / 2f);
            a.anchoredPosition = new Vector2((from + to) / 2f, a.anchoredPosition.y);
            a.sizeDelta = new Vector2(to - from, a.sizeDelta.y);
        }

        /// <summary>Puts a button's middle at <paramref name="x"/> from the row's left edge.</summary>
        private static void Center(Transform part, float x, float rowWidth)
        {
            var rect = part.GetComponent<RectTransform>();
            rect.anchoredPosition = new Vector2(x - rowWidth / 2f, rect.anchoredPosition.y);
        }

        /// <summary>Only when it changed, so the text isn't laid out again twice a second.</summary>
        private static void Label(Transform target, string text)
        {
            TextMeshProUGUI label = target.GetComponentInChildren<TextMeshProUGUI>(true);
            if (label.text != text) label.text = text;
        }

        /// <summary>Replaces what a copied button says and does. Without an action it's just a label.</summary>
        private static void SetButton(Transform target, string text, Action onClick)
        {
            target.GetComponentInChildren<TextMeshProUGUI>(true).text = text;
            Button button = target.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent();
            if (onClick != null) button.onClick.AddListener((UnityAction)onClick);
            else Mark(target, true);
        }

        /// <summary>Like on the Options page: the chosen option can't be clicked and is dark, the other one is faded.</summary>
        private static void Mark(Transform button, bool selected) => button.GetComponent<Button>().interactable = !selected;

        /// <summary>Dark tape that can still be clicked.</summary>
        private static void MakeDark(Transform target)
        {
            Button button = target.GetComponent<Button>();
            ColorBlock colors = button.colors;
            colors.normalColor = colors.selectedColor = Color.white;
            button.colors = colors;
            button.interactable = true;
        }
    }
}
