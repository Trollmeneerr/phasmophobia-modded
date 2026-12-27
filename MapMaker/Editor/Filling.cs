using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>"Fill" in the inspector of a room: furniture and small things that fit its use, and another try when it isn't nice.</summary>
    public sealed partial class EditorSession
    {
        private bool _roomFill, _fillOld;
        private int _fillAmount = 1, _fillSeed = Environment.TickCount & 0xFFFF, _fillFor;
        private Furnish.Kind _fillKind;
        // What the last filling put in, and how the map was right after it: only then it can be taken out for another try.
        private List<int> _filled;
        private int _filledRoom;
        private string _filledText;

        private bool CanTryAgain(RoomData room) => _filled != null && _filledRoom == Shape.KeyOf(room) && ReferenceEquals(_filledText, _lastText);

        private void FillPart(DrawList d, Ui ui, float x, ref float y, float w, RoomData room)
        {
            // Another room: what its name says.
            if (_fillFor != room.Id) (_fillFor, _fillKind) = (room.Id, Furnish.Guess(Shape.Main(Map, room).Name));
            float at = y;
            bool Choice(int n, int of, string text, bool on) => ui.Button(x + n % of * (w + 5f) / of, at + n / of * 31f, (w - (of - 1) * 5f) / of, 27f, text, on, true, Align.Middle, 0, 13) && _act == Act.None;
            void Head(string text) { d.Text(x, at, w, 21f, text, 13, Dim); at += 23f; }

            Head("What is this room for?");
            for (int n = 0; n < Furnish.Kinds.Length; n++) if (Choice(n, 3, Furnish.Kinds[n].Name, _fillKind == Furnish.Kinds[n])) { StopTyping(); _fillKind = Furnish.Kinds[n]; }
            at += (Furnish.Kinds.Length + 2) / 3 * 31f + 5f;
            Head("How much, and how does it look?");
            for (int n = 0; n < Furnish.Amounts.Length; n++) if (Choice(n, 3, Furnish.Amounts[n], _fillAmount == n)) { StopTyping(); _fillAmount = n; }
            at += 31f;
            for (int n = 0; n < Furnish.Styles.Length; n++) if (Choice(n, 2, Furnish.Styles[n], _fillOld == (n == 1))) { StopTyping(); _fillOld = n == 1; }
            at += 38f;
            bool again = CanTryAgain(room);
            if (ui.Button(x, at, w, 34f, again ? "Try another" : "Fill this room", false, _fillKind != null, Align.Middle, _fillKind != null ? Theme.Blue : 0, 14, again ? "turn" : "add") && _act == Act.None) { StopTyping(); FillRoom(room, again); }
            at += 38f;
            string about = _fillKind == null ? "Choose above what it is for." : again ? "Ctrl+Z takes all of it out again." : "What is in the room now stays there.";
            d.Text(x, at, w, 21f, about, 13, Dim);
            y = at + 26f;
        }

        /// <param name="again">What the last time gave goes first; both together are one step for Undo.</param>
        private void FillRoom(RoomData room, bool again)
        {
            if (again)
            {
                var gone = _filled.ToHashSet();
                Map.Items.RemoveAll(i => gone.Contains(i.Id));
            }
            List<int> added = Furnish.Fill(Map, room, _fillKind, _fillAmount, _fillOld, ++_fillSeed);
            _sameStep = again;
            Done();
            _sameStep = false;
            (_filled, _filledRoom, _filledText) = added.Count == 0 ? (null, 0, null) : (added, Shape.KeyOf(room), _lastText);
            if (added.Count == 0) Say(Map.Items.Count >= MapFile.MaxItems ? "This map is full" : "There is no place for more in this room", true);
            else Say($"{added.Count} things added. Not nice? \"Try another\" gives other ones.");
        }
    }
}
