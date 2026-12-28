using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// Search everything (Ctrl + F): one field in the middle of the screen that finds what the editor can do and everything the
    /// asset browser has. Enter does it.
    /// </summary>
    public sealed partial class EditorSession
    {
        /// <summary>Something the editor can do, by name. "Words": what else it is found by.</summary>
        private sealed class Command : ISearched
        {
            public string Name, Key, Icon;
            public string Plain { get; set; }
            public string Find { get; set; }
            public string[] TagWords { get; set; }
            public string[] MoreWords => Array.Empty<string>();
            public Action Do;
            public Func<bool> Can;
        }

        private const int MostFound = 10;
        private const float SearchW = 620f, FoundH = 38f, SearchHead = 66f;
        private bool _searching;
        private List<Command> _commands;
        /// <summary>What the words in the field find: a command or a card. Made again only when the words change.</summary>
        private readonly List<(Command command, Card card)> _found = new();
        private string _foundFor, _foundLeft;
        private int _foundAt;

        private List<Command> Commands
        {
            get
            {
                if (_commands != null) return _commands;
                _commands = new List<Command>();
                void Add(string name, string words, string icon, string key, Action act, Func<bool> can = null)
                {
                    string plain = SearchWords.Plain(name);
                    _commands.Add(new Command { Name = name, Key = key, Icon = icon, Do = act, Can = can, Plain = plain, Find = plain + " " + words, TagWords = SearchWords.WordsOf(words) });
                }
                Add("Select", "tool choose move turn", "select", null, () => SetTool(Tool.Select));
                Add("Room", "tool draw new room", "room", null, () => SetTool(Tool.Room));
                foreach (var (kind, name, icon, _) in Openings) { WallKind what = kind; Add(name, kind == WallKind.Open ? "opening remove wall" : "opening add", icon, null, () => HangPart(what)); }
                foreach (var (place, name, icon, _) in Places)
                {
                    Placeable what = place;
                    Add(name, place switch { Placeable.Closet => "wardrobe hide place add", Placeable.Breaker => "fuse box add", Placeable.Switch => "light add", Placeable.HidingSpot => "hide place outline add", _ => "invisible wall block add" }, icon, null, () => Take(what));
                }
                Add("Stairs", "floor upstairs basement add", "stairs", null, () => Take(Placeable.Stairs));
                Add("Paint", "tool walls floor ceiling colour color wallpaper", "paint", null, () => SetPaint(_paint));
                Add("Pick", "tool same again copy", "copy", "I", () => SetTool(Tool.Pick));
                Add("Walls cut away", "view height see", "walls", null, () => SetWalls(WallView.Cut));
                Add("Walls low", "view height see", "walls", null, () => SetWalls(WallView.Low));
                Add("Walls full", "view height see", "walls", null, () => SetWalls(WallView.Full));
                Add("Truck map", "view plan picture", "map", null, ShowTruckMap);
                Add("Ghost view", "where the ghost walks path area show hide", "ghost", null, () => _ghostWalk = !_ghostWalk);
                Add("Names of the rooms", "view labels show hide", "names", "N", () => Marks.Switch("names"));
                Add("Whole map", "view zoom all", "whole", null, ShowAll);
                Add("Next step", "help what to do missing", "help", null, () => ShowNext(true));
                Add("Build camera", "view", "house", "1", () => Look(CameraKind.Build));
                Add("Free camera", "view fly", "free", "2", () => Look(CameraKind.Free));
                Add("Walk through the house", "view camera person", "walk", "3", () => Look(CameraKind.Walk));
                Add("Maps", "open new load another", "maps", null, ShowMaps);
                Add("Save", "map file keep", "save", "Ctrl + S", () => Save());
                Add("Undo", "back", "undo", "Ctrl + Z", () => Step(_undo, _redo), () => _undo.Count > 0);
                Add("Redo", "again forward", "redo", "Ctrl + Y", () => Step(_redo, _undo), () => _redo.Count > 0);
                Add("Test", "play start match try", "play", null, PlayNow);
                Add("Publish", "share upload lobby board", "share", null, () => PublishClick(PublishText(out _, out _)), () => Published != null && PublishText(out bool can, out _) != null && can);
                Add("Finish for me", "fix add missing", "good", null, () => FinishForMe(), () => Map.Rooms.Count > 0);
                Add("Settings", "options size panels pictures", "system", null, OpenSettings);
                Add("Tool bar with menus or all buttons", "toolbar taskbar old new settings", "system", null, OpenSettings);
                Add("Theme and colours", "settings colors look dark blue", "system", null, OpenSettings);
                Add("All keys", "help shortcuts controls", "help", "F1", () => _help = true);
                Add("Easy settings", "simple mode inspector", "inspect", null, () => SetExpert(false));
                Add("Expert settings", "advanced all mode inspector more", "inspect", null, () => SetExpert(true));
                Add("Copy what is chosen", "duplicate", "copy", "Ctrl + D", Duplicate, () => _selected != 0);
                Add("Remove what is chosen", "delete", "remove", "T", Delete, () => _selected != 0);
                Add("Cursed items", "ghost places possessions show hide", "ghost", null, () => ShowSpots(!SpotsShown), () => Map.Rooms.Count > 0);
                Add("Trees and garden", "outside surroundings house mountain", "tree", null, () => OpenGarden(!_garden));
                Add("Stairs where they fit", "floor upstairs basement add", "stairs", null, AddStairs, () => Map.Rooms.Count > 0);
                Add("Search the assets", "browser furniture things", "assets", "/", FocusSearch);
                Add("Close the editor", "exit quit leave", "close", null, CloseEditor);
                return _commands;
            }
        }

        private void OpenSearch()
        {
            if (_searching) return;
            StopTyping();
            Cancel();
            _pop = Pop.None;
            _menu = false;
            (_searching, _typing, _text, _blink, _shownFrom, _foundFor) = (true, "all", "", 0f, 0, null);
            _found.Clear();
            _foundLeft = null;
            ReadOwnLists();
        }

        /// <summary>Commands first: there are few, and whoever types "undo" means that. The rest of the places are for assets.</summary>
        private void FindAll(string text)
        {
            if (_foundFor == text) return;
            (_foundFor, _foundAt) = (text, 0);
            _found.Clear();
            SearchWords words = SearchWords.For(text, Commands.Concat<ISearched>(List.Everything).ToList(), out string left);
            _foundLeft = left == null ? null : $"Nothing fits all of it. This is without \"{left}\":";
            if (!words.Any) return;
            var fits = new List<(int fit, int order, Command command)>();
            foreach (Command c in Commands)
                if (words.Fit(c) is var fit && fit >= 0) fits.Add((fit, fits.Count, c));
            fits.Sort((a, b) => a.fit != b.fit ? a.fit.CompareTo(b.fit) : a.order.CompareTo(b.order));
            foreach (var (_, _, command) in fits) if (_found.Count < MostFound) _found.Add((command, null));
            foreach (Card card in List.Find(words, MostFound - _found.Count)) _found.Add((null, card));
        }

        private void Run(int n)
        {
            if (n < 0 || n >= _found.Count) return;
            var (command, card) = _found[n];
            if (command?.Can?.Invoke() == false) return;
            (_searching, _typing) = (false, null);
            if (card != null) Choose(card); // as if it was clicked in the browser
            else command.Do();
        }

        /// <summary>The field has the keys (see Type); this is the rest of it.</summary>
        /// <param name="open">It was open when the frame started.</param>
        private void SearchBox(DrawList d, Ui ui, EditorInput i, float width, bool open)
        {
            bool left = _foundLeft != null && _found.Count > 0;
            float h = SearchHead + Math.Max(1, _found.Count) * FoundH + 8f + (left ? 24f : 0f);
            float x = MathF.Round((width - SearchW) / 2f), y = MathF.Round(High * 0.17f);
            d.Fill(0f, 0f, width, High, 0x00000080);
            d.Box(x, y, SearchW, h, Theme.Surface, Theme.Edge, 12);
            d.Icon(x + 18f, y + 21f, 20f, "search", Theme.BlueText);
            TextField(d, ui, "all", x + 50f, y + 14f, SearchW - 66f, 34f, "");
            float ry = y + SearchHead;
            if (left) { d.Text(x + 18f, ry - 4f, SearchW - 36f, 22f, _foundLeft, 13, Dim); ry += 24f; }
            bool moved = i.MovedX != 0f || i.MovedY != 0f;
            if (_found.Count == 0) d.Text(x + 18f, ry, SearchW - 36f, FoundH - 4f, _text == "" ? "Try: door, curtain, ghost view, publish, undo" : "Nothing found", 14, Dim);
            for (int n = 0; n < _found.Count; n++, ry += FoundH)
            {
                var (command, card) = _found[n];
                bool over = ui.Over(x + 8f, ry, SearchW - 16f, FoundH - 2f), can = command?.Can?.Invoke() != false;
                if (over && moved) _foundAt = n;
                bool on = n == _foundAt;
                if (on) d.Fill(x + 8f, ry, SearchW - 16f, FoundH - 2f, Theme.Blue, 4);
                uint ink = on ? Theme.OnBlue : can ? Theme.Text : Theme.Faint;
                if (card == null) d.Icon(x + 21f, ry + 9f, 18f, command.Icon, on ? Theme.OnBlue : Theme.BlueText);
                else Face(d, card, x + 14f, ry + 2f, FoundH - 6f);
                d.Text(x + 56f, ry, SearchW - 250f, FoundH - 2f, Ui.Cut(card?.Name ?? command.Name, SearchW - 250f, 14, false), 14, ink);
                string right = card == null ? command.Key : card.Own ? "Yours" : card.Group;
                if (right != null) d.Text(x + SearchW - 190f, ry, 170f, FoundH - 2f, Ui.Cut(right, 170f, 12, false), 12, on ? Theme.OnBlue : Dim, Align.Right);
                if (open && over && i.LeftDown) { Run(n); return; }
            }
            if (open && i.LeftDown && !ui.Over(x, y, SearchW, h)) (_searching, _typing) = (false, null);
        }
    }
}
