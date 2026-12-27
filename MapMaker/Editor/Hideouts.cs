using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// Making hiding places (see <see cref="Hideout"/>). They are outlines on the floor (SpotLines.cs), and what is put down in one
    /// belongs to it. While its blocked version is shown, that is only there when the game blocked the place.
    /// </summary>
    public sealed partial class EditorSession
    {
        private const float StateWide = 556f, StateHigh = 38f;
        private static readonly string[] StateNames = { "Always", "Hiding spot", "Blocked" };

        /// <summary>The hiding spot that is chosen, or that has the chosen thing in it; or 0.</summary>
        private int HideId => SelectedItem is not { } item ? 0 : Hideout.Is(item) ? item.Id : item.Hide;
        /// <summary>The places that are shown as they are when the game blocked them.</summary>
        private readonly HashSet<int> _shut = new();
        private int _hideFollowed;
        private MapStore _hideouts;
        private List<string> _ownHideouts;

        /// <summary>Beside the rooms and maps.</summary>
        private MapStore HideoutStore => _hideouts ??= new MapStore(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_maps.Folder)), "hiding"));

        /// <summary>The map without what isn't there in the states that are shown.</summary>
        private MapData Seen => Map.Showing(Hideout.InSight(Map.Items, _shut));

        // ── Choosing ────────────────────────────────────────────────────────────

        /// <summary>For choosing many things at once: a part means the whole place, unless something of that is chosen already.</summary>
        private int WholeOf(int id)
        {
            foreach (ItemData o in Map.Items) if (o.Id == id) return o.Hide != 0 && o.Hide != HideId ? o.Hide : id;
            return id;
        }

        /// <summary>What goes along with an item: what stands on it, or all of a hiding place.</summary>
        private List<ItemData> AlongWith(List<ItemData> items, ItemData item) => Hideout.Is(item) ? Hideout.Along(items, item) : Placing.Riders(items, item);

        /// <summary>Something else was chosen, maybe in a list: the state in which it is there is shown.</summary>
        private void FollowHideout()
        {
            if (_selected == _hideFollowed || _act != Act.None) return;
            _hideFollowed = _selected;
            if (SelectedItem is { } item && item.Hide != 0 && item.Only != HideState.Always) ShowState(item.Hide, item.Only == HideState.Blocked);
        }

        // The box and all its parts, for the lines around what is chosen.
        private readonly List<int> _wholeIds = new();
        private (int edits, int selected, int also) _wholeOf;

        /// <summary>The other pieces of furniture that are chosen, with the parts of a hiding place.</summary>
        public IReadOnlyList<int> Also
        {
            get
            {
                int chosen = 0;
                foreach (int id in _also) chosen = chosen * 31 + id;
                var now = (_edits, _selectedId, chosen);
                if (now == _wholeOf) return _wholeIds;
                _wholeOf = now;
                _wholeIds.Clear();
                _wholeIds.AddRange(_also);
                foreach (ItemData o in Map.Items) if (o.Hide != 0 && (o.Hide == _selectedId || _also.Contains(o.Hide)) && !_also.Contains(o.Id)) _wholeIds.Add(o.Id);
                return _wholeIds;
            }
        }

        private bool IsShut(int box) => _shut.Contains(box);

        private void ShowState(int box, bool blocked)
        {
            if (IsShut(box) == blocked) return;
            if (blocked) _shut.Add(box); else _shut.Remove(box);
            // What isn't there any more can't stay chosen.
            if (SelectedItem is { } item && item.Hide == box && item.Only == (blocked ? HideState.Open : HideState.Blocked)) _selected = box;
            _also.RemoveAll(id => Map.Items.Exists(o => o.Id == id && o.Hide == box && o.Only == (blocked ? HideState.Open : HideState.Blocked)));
            ItemsChanged();
        }

        // ── Changing them ───────────────────────────────────────────────────────

        private void MakeHideout()
        {
            StopTyping();
            if (_act != Act.None || IsLocked() || SelectedItem is not { } first) return;
            List<ItemData> things = With(Map.Items, first).Append(first).ToList();
            if (things.Select(Hideout.CantJoin).FirstOrDefault(why => why != null) is { } why) { Say(why, true); return; }
            if (Map.Items.Count >= MapFile.MaxItems) { Say("This map is full", true); return; }
            ItemData box = Hideout.Behind(Map, things, first);
            (box.Id, box.Name) = (Map.TakeId(), FreeHideName());
            foreach (ItemData o in things) o.Hide = box.Id;
            Map.Items.Add(box);
            _selected = box.Id;
            Done();
            OpenRowOf(box.Id);
            Say("Players hide inside the outline. Pull its blocks to scale it, and drag things in or out");
        }

        private string FreeHideName()
        {
            string name = StateNames[1];
            for (int n = 2; Map.Items.Exists(o => o.Name == name) || HideoutStore.Exists(name); n++) name = $"{StateNames[1]} {n}";
            return name;
        }

        /// <summary>Everything else that is chosen becomes a part of the place that is chosen too.</summary>
        private void AddToHideout(ItemData box)
        {
            StopTyping();
            List<ItemData> things = Chosen().Where(o => o != box).ToList();
            if (things.Select(Hideout.CantJoin).FirstOrDefault(why => why != null) is { } why) { Say(why, true); return; }
            foreach (ItemData o in things) (o.Hide, o.Only) = (box.Id, HideState.Always);
            (_selected, int added) = (0, things.Count);
            _selected = box.Id;
            Done();
            Say($"{added} thing(s) added. They are there in both states");
        }

        /// <summary>Plain furniture again: what is seen now stays, and what belongs to the other state goes.</summary>
        private void EndHideout(ItemData box)
        {
            StopTyping();
            if (IsLocked()) return;
            HideState other = IsShut(box.Id) ? HideState.Open : HideState.Blocked;
            int gone = Map.Items.RemoveAll(o => o.Hide == box.Id && o.Only == other);
            if (IsShut(box.Id)) Map.Items = Hideout.Turned(Map.Items, id => id == box.Id);
            foreach (ItemData o in Map.Items) if (o.Hide == box.Id) (o.Hide, o.Only, o.Turned) = (0, HideState.Always, 0f);
            Map.Items.Remove(box);
            _selected = 0;
            Done();
            Say("These are plain things again" + (gone > 0 ? $"; {gone} thing(s) of \"{StateNames[(int)other]}\" are gone. Ctrl+Z brings them back" : ""));
        }

        private void SetOnly(HideState only)
        {
            StopTyping();
            List<ItemData> parts = Chosen().Where(o => o.Hide != 0).ToList();
            if (only != HideState.Always && parts.Exists(o => !Hideout.MayDiffer(o))) { Say(StaysText, true); return; }
            foreach (ItemData o in parts) (o.Only, o.Turned) = (only, only == HideState.Always ? o.Turned : 0f);
            Done();
            if (only != HideState.Always) ShowState(parts[0].Hide, only == HideState.Blocked);
        }
        private const string StaysText = "Lamps, loose things and some cupboards can only be there always";

        private void LeaveHideout()
        {
            StopTyping();
            foreach (ItemData o in Chosen()) (o.Hide, o.Only, o.Turned) = (0, HideState.Always, 0f);
            Done();
            _hideFollowed = -1; // look again: this one is outside now
        }

        /// <summary>What R turns now is only how this part stands when the game blocked the place; null: it turns what is chosen, as always.</summary>
        private ItemData TurnsShut
        {
            get
            {
                if (_tag >= 0 || _also.Count > 0 || _shut.Count == 0 || SelectedItem is not { } item) return null;
                if (!Hideout.Is(item)) return Hideout.Turns(item) && IsShut(item.Hide) ? item : null;
                return IsShut(item.Id) && Hideout.Turner(Map.Items, item.Id) is { } part && Hideout.Turns(part) ? part : null;
            }
        }

        /// <summary>One way to block a place: something of it turns. "By" 0: not any more.</summary>
        private void TurnWhenShut(ItemData part, float by)
        {
            StopTyping();
            if (IsLocked() || _act != Act.None) return;
            part.Turned = Hideout.Turn(by);
            int box = part.Hide;
            Done();
            if (by != 0f) ShowState(box, true);
        }

        /// <summary>The other way: things are put in it that are only there when it is blocked.</summary>
        private void AddWhatBlocks(ItemData box)
        {
            StopTyping();
            ShowState(box.Id, true);
            Say("Drag in what blocks it: that is only there when the game blocks this spot. Then press Ready");
        }

        private void TurnButtons(DrawList d, Ui ui, float x, ref float y, float w, ItemData part)
        {
            if (_turnedText.of != part.Turned || _turnedText.text == null) _turnedText = (part.Turned, FormattableString.Invariant($"Turned {part.Turned:0.#}° when it is blocked"));
            d.Text(x, y, w, 21f, _turnedText.text, 13, Dim);
            y += 23f;
            float bw = (w - 18f) / 4f, at = y;
            bool Next(int n, string text, string tip) => ui.Button(x + n * (bw + 6f), at, bw, 30f, text, false, true, Align.Middle, 0, 13, null, tip) && _act == Act.None;
            if (Next(0, "-15°", null)) TurnWhenShut(part, Step(-15f));
            else if (Next(1, "+15°", null)) TurnWhenShut(part, Step(15f));
            else if (Next(2, "90°", "A quarter turn")) TurnWhenShut(part, 90f);
            else if (Next(3, "180°", "With its front to the back")) TurnWhenShut(part, 180f);
            y += 36f;
            // Past zero, or it would not turn at all any more.
            float Step(float by) => Hideout.Turn(part.Turned + by) is var to && to == 0f ? by : to;
        }
        private (float of, string text) _turnedText;

        // ── In the settings ─────────────────────────────────────────────────────

        /// <summary>Which of both states is shown.</summary>
        private void StateTabs(Ui ui, float x, float y, float w, float h, int box)
        {
            bool shut = IsShut(box);
            if (ui.Button(x, y, (w - 6f) / 2f, h, StateNames[1], !shut, true, Align.Middle, 0, 13, null, "How it is when players can hide here") && _act == Act.None) { StopTyping(); ShowState(box, false); }
            if (ui.Button(x + (w + 6f) / 2f, y, (w - 6f) / 2f, h, StateNames[2], shut, true, Align.Middle, 0, 13, null, "How it is when the game blocked it") && _act == Act.None) { StopTyping(); ShowState(box, true); }
        }

        private (int edits, int box) _hideTextOf = (-1, 0);
        private string _hideText, _hideSaveText;
        private bool _hideAdds;

        private void HideoutPart(DrawList d, Ui ui, float x, ref float y, float w, ItemData box)
        {
            StateTabs(ui, x, y, w, 30f, box.Id);
            y += 36f;
            if (_hideTextOf != (_edits, box.Id))
            {
                _hideTextOf = (_edits, box.Id);
                List<ItemData> parts = Hideout.PartsOf(Map.Items, box.Id);
                _hideText = $"{parts.Count} part(s): {parts.Count(o => o.Only == HideState.Open)} only open, {parts.Count(o => o.Only == HideState.Blocked)} only blocked";
                _hideAdds = parts.Exists(o => o.Only == HideState.Blocked);
                _hideSaveText = OwnHideouts().Contains(MapStore.FileName(NameOf(box)), StringComparer.OrdinalIgnoreCase) ? "Save over the asset with this name" : "Save as asset";
            }
            d.Text(x, y, w, 21f, _hideText, 13, Dim);
            y += 25f;
            d.Text(x, y, w, 21f, "How is it blocked?", 13, Ink);
            y += 23f;
            ItemData turner = Hideout.Turner(Map.Items, box.Id);
            bool turns = turner != null && Hideout.Turns(turner);
            if (ui.Button(x, y, (w - 6f) / 2f, 30f, "Add items", _hideAdds, true, Align.Middle, 0, 13, "add", "Things that are only there when the game blocks it") && _act == Act.None) { AddWhatBlocks(box); return; }
            if (ui.Button(x + (w + 6f) / 2f, y, (w - 6f) / 2f, 30f, "Turn it", turns, turner != null, Align.Middle, 0, 13, "turn", "The furniture itself stands turned when the game blocks it") && _act == Act.None)
            {
                TurnWhenShut(turner, turns ? 0f : Hideout.UsualTurn);
                if (!turns) Say("Turned when it is blocked. R turns it further while \"Blocked\" is shown");
                return;
            }
            y += 36f;
            if (turns) TurnButtons(d, ui, x, ref y, w, turner);
            else if (turner == null && !_hideAdds) { d.Text(x, y, w, 21f, "Nothing in it can turn: add items instead", 13, Dim); y += 24f; }
            bool Wide(ref float y, string text, bool on, string icon, string tip) { bool hit = ui.Button(x, y, w, 30f, text, on, true, Align.Middle, 0, 13, icon, tip); y += 35f; return hit && _act == Act.None; }
            if (_also.Count > 0 && Chosen().All(o => o == box || !Hideout.Is(o) && o.Hide == 0) && Wide(ref y, "Add the other chosen things to it", false, "add", "They become parts of this hiding spot")) { AddToHideout(box); return; }
            if (Wide(ref y, _hideSaveText, false, "save", "It comes with \"Hiding places\" below, for all your maps")) SaveHideout(box);
            if (Wide(ref y, "Back to plain things", false, "undo", "The furniture that is seen now stays")) EndHideout(box);
        }

        /// <summary>Of one part: when it is there.</summary>
        private void HidePart(DrawList d, Ui ui, float x, ref float y, float w, ItemData item)
        {
            d.Text(x, y, w, 21f, "When is it there?", 13, Dim);
            y += 23f;
            for (int n = 0; n < StateNames.Length; n++)
            {
                float bw = (w - 12f) / 3f;
                if (ui.Button(x + n * (bw + 6f), y, bw, 30f, StateNames[n], (int)item.Only == n, true, Align.Middle, 0, 13) && _act == Act.None) SetOnly((HideState)n);
            }
            y += 36f;
            if (_also.Count == 0 && Hideout.MayTurn(item))
            {
                bool turns = Hideout.Turns(item);
                if (ui.Button(x, y, w, 30f, "Stands turned when it is blocked", turns, true, Align.Middle, 0, 13, "turn") && _act == Act.None) TurnWhenShut(item, turns ? 0f : Hideout.UsualTurn);
                y += 36f;
                if (Hideout.Turns(item)) TurnButtons(d, ui, x, ref y, w, item);
            }
            if (ui.Button(x, y, (w - 6f) / 2f, 30f, "Whole spot", false, true, Align.Middle, 0, 13, "closet") && _act == Act.None) { StopTyping(); _selected = item.Hide; return; }
            if (ui.Button(x + (w + 6f) / 2f, y, (w - 6f) / 2f, 30f, "Take out of it", false, true, Align.Middle, 0, 13, "remove", "It stays here, but isn't a part of the hiding spot any more") && _act == Act.None) LeaveHideout();
            y += 36f;
        }

        // ── Over the 3D picture ─────────────────────────────────────────────────

        private (float x, float y) StateAt => (Eye.ViewX + (Eye.ViewW - StateWide) / 2f, Eye.ViewY + Eye.ViewH - StateHigh - (_ghostWalk ? 46f : 8f));

        private bool OverStateBar(in EditorInput i) => _act == Act.None && !Walking && HideId != 0 && StateAt is var (x, y) && i.X >= x && i.X < x + StateWide && i.Y >= y && i.Y < y + StateHigh;

        /// <summary>While a place or something in it is chosen: which state is shown, and so where new things belong; and the way out.</summary>
        private void StateBar(DrawList d, Ui ui)
        {
            if (_act != Act.None || HideId is not (not 0 and var spot)) return;
            var (x, y) = StateAt;
            d.Box(x, y, StateWide, StateHigh, Theme.Glass, Theme.Edge, 6);
            d.Text(x + 12f, y, 214f, StateHigh, IsShut(spot) ? "Drag in what blocks it" : "Drag things into the outline", 13, Theme.Text);
            StateTabs(ui, x + 230f, y + 4f, 220f, 30f, spot);
            if (ui.Button(x + StateWide - 98f, y + 4f, 92f, 30f, "Ready", false, true, Align.Middle, Theme.Blue, 13, "good") && _act == Act.None) { StopTyping(); ShowState(spot, false); _selected = 0; }
        }

        // ── As assets ───────────────────────────────────────────────────────────

        private List<string> OwnHideouts()
        {
            if (_ownHideouts != null) return _ownHideouts;
            try { _ownHideouts = HideoutStore.Names(); } catch (Exception) { _ownHideouts = new List<string>(); }
            List.UseHideouts(_ownHideouts);
            _hideTextOf = (-1, 0);
            return _ownHideouts;
        }

        private void SaveHideout(ItemData box)
        {
            StopTyping();
            string name = NameOf(box);
            bool there = HideoutStore.Exists(name);
            try { HideoutStore.Save(Hideout.Take(Map, box, name)); }
            catch (Exception ex) { Say("Saving the hiding spot failed: " + ex.Message, true); return; }
            (_ownHideouts, _group, _search, _folded, _cardScroll) = (null, List.HidingGroup, "", false, default);
            ClearFilters();
            Say(there ? $"\"{name}\" is replaced. Those in your maps stay as they are" : $"\"{name}\" is now with \"Hiding places\" below");
        }

        private void ReadHideout(Card card)
        {
            try
            {
                MapData saved = HideoutStore.Load(card.Name);
                ItemData box = Hideout.BoxIn(saved) ?? throw new MapFileException("There is no hiding spot in it");
                box.Name = saved.Name;
                var (w, _, deep) = Layout.SizeOf(box);
                (card.Hideout, card.Size, card.Area, card.CutAt) = (saved, $"{saved.Items.Count - 1} part(s)", w * deep, 0f);
                // The biggest thing that is seen there is its picture.
                float most = 0f;
                foreach (ItemData o in saved.Items)
                    if (!Barrier.IsBox(o) && o.Only != HideState.Blocked && Layout.SizeOf(o) is var (ow, oh, od) && ow * oh * od > most) (most, card.Picture) = (ow * oh * od, o.Asset);
            }
            catch (Exception ex) { card.Problem = ex.Message; }
        }

        private void HangHideout(MapData saved)
        {
            ItemData box = Hideout.BoxIn(saved);
            HangItem(box, saved.Items.Where(o => o != box).ToList());
        }
    }
}
