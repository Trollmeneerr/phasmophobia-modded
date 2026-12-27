using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>The dialog with how a map was before, and keeping those versions.</summary>
    public sealed partial class EditorSession
    {
        /// <summary>Seconds between two versions that are kept while somebody works.</summary>
        private const float OlderEvery = 600f;
        private OlderMaps _older;
        private string _olderOf, _olderText;
        private List<MapCard> _olderCards;
        private Dictionary<MapCard, DateTime> _olderTimes;
        private Scrolling _olderScroll;
        private float _olderAt = OlderEvery;

        private OlderMaps Older => _older ??= new OlderMaps(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_maps.Folder)), "older"));

        /// <summary>Of a map that has a file, and only when it changed.</summary>
        private void KeepOlder()
        {
            if (_time < _olderAt || _act != Act.None) return;
            _olderAt = _time + OlderEvery;
            if (_savedAs == null || !Unsaved || Map.Rooms.Count == 0 || ReferenceEquals(_olderText, _lastText)) return;
            try { Older.Keep(_savedAs, _lastText, DateTime.Now); _olderText = _lastText; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // the next time
        }

        /// <summary>The file is about to be written: what is in it now is kept. Without that saving still goes on.</summary>
        private void KeepBefore(string name)
        {
            try { Older.KeepFileOf(_maps, name); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        private void ShowOlder(string name)
        {
            StopTyping();
            Cancel();
            (_dialog, _olderOf, _olderCards, _olderTimes, _olderScroll) = (Dialog.Older, name, new List<MapCard>(), new Dictionary<MapCard, DateTime>(), default);
            try
            {
                foreach (DateTime at in Older.Of(name))
                {
                    var card = new MapCard { Name = at.ToString("d MMMM, HH:mm", CultureInfo.InvariantCulture) };
                    card.Read = () =>
                    {
                        MapData map = Older.Load(name, at);
                        card.About = $"{map.Items.Count} things, {map.WallParts.Count(p => p.Kind == WallKind.Door)} doors";
                        return map;
                    };
                    _olderCards.Add(card);
                    _olderTimes[card] = at;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say(ex.Message, true); }
        }

        private void OlderDialog(DrawList d, Ui ui, EditorInput i, float width)
        {
            d.Fill(0f, 0f, width, High, 0x000000B0);
            float w = MathF.Min(width - 60f, 1240f), h = MathF.Min(High - 60f, 740f), x = (width - w) / 2f, y = MathF.Round((High - h) * 0.5f);
            d.Box(x, y, w, h, Panel, Theme.Edge, 12);
            d.Icon(x + 28f, y + 23f, 24f, "undo", Theme.BlueText);
            d.Text(x + 62f, y + 18f, w - 220f, 34f, Ui.Cut($"Older versions of \"{_olderOf}\"", w - 220f, 22, true), 22, Theme.Text, Align.Left, true);
            bool lose = Unsaved && (_savedAs != null || _undo.Count > 0) && !IsFile(_savedAs, MapStore.FileName(_olderOf));
            if (_messageTime > 0f && _messageBad) { _messageTime -= MathF.Max(i.Time, 0.001f); d.Text(x + 28f, y + 58f, w - 56f, 24f, _message, 14, Bad); }
            else if (lose) d.Text(x + 28f, y + 58f, w - 56f, 24f, $"\"{Map.Name}\" has changes that aren't saved. Go back to save it first.", 14, Bad);
            else d.Text(x + 28f, y + 58f, w - 56f, 24f, $"Each time you save, the version before it is kept, and one every 10 minutes while you build. At most {OlderMaps.Most} are kept.", 14, Dim);
            if (ui.Button(x + w - 120f, y + 18f, 92f, 34f, "Back", false, true, Align.Middle, 0, 14, "close") || i.Escape) { CloseOlder(); return; }
            if (_olderCards.Count == 0) d.Text(x + 28f, y + 100f, w - 56f, 30f, "There are none yet.", 16, Dim);
            bool read = false;
            if (MapCards(d, ui, i, _olderCards, x + 28f, y + 98f, w - 56f, h - 118f, ref _olderScroll, false, ref read, out _) is not { } card || !i.LeftDown) return;
            try { OpenOlder(Older.Load(_olderOf, _olderTimes[card])); }
            catch (Exception ex) { Say($"{card.Name}: {ex.Message}", true); return; }
            string when = card.Name;
            CloseOlder();
            Say($"This is how it was on {when}. Save it to keep it; what you saved last is then with the older versions.");
        }

        /// <summary>The maps that were read for the pictures go too.</summary>
        private void CloseOlder() { _dialog = Dialog.None; _olderCards.Clear(); _olderTimes.Clear(); }

        /// <summary>Of the map that is open it is one step, that Undo takes back. The file only changes with Save.</summary>
        private void OpenOlder(MapData map)
        {
            if (IsFile(_savedAs, MapStore.FileName(_olderOf)))
            {
                (map.Name, map.NextId) = (Map.Name, Math.Max(map.NextId, Map.NextId));
                LetGo();
                (Map, _selected) = (map, 0);
                Done();
                GoTo(0);
                ShowAll();
                return;
            }
            Use(map, _olderOf);
            _savedText = ""; // it differs from what is saved
        }
    }
}
