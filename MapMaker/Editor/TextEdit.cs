using System;
using System.Linq;

namespace MapMaker.Editor
{
    /// <summary>A line of text that is being typed, with a cursor and a part that is selected, as in any other program.</summary>
    internal sealed class TextEdit
    {
        public string Text { get; private set; } = "";
        /// <summary>Where the cursor is, and where the selection began: before that letter.</summary>
        public int Caret { get; private set; }
        public int Mark { get; private set; }

        public int From => Math.Min(Caret, Mark);
        public int To => Math.Max(Caret, Mark);
        public string Selected => Text[From..To];

        /// <summary>All of it is selected, so typing replaces it.</summary>
        public void Start(string text) => (Text, Mark, Caret) = (text ?? "", 0, (text ?? "").Length);
        public void All() => (Mark, Caret) = (0, Text.Length);
        public void Place(int at, bool select) { Caret = Math.Clamp(at, 0, Text.Length); if (!select) Mark = Caret; }

        public void Insert(string text, int most)
        {
            text = new string((text ?? "").Where(c => !char.IsControl(c)).ToArray());
            int room = most - (Text.Length - (To - From));
            if (text.Length > room) text = text[..Math.Max(0, room)];
            if (text == "" && From == To) return;
            int at = From + text.Length;
            Text = Text[..From] + text + Text[To..];
            Caret = Mark = at;
        }

        /// <summary>Backspace or Delete.</summary>
        /// <param name="way">-1: what is before the cursor, 1: what is after it.</param>
        public void Remove(int way, bool word)
        {
            if (From == To) Caret = Next(way, word);
            Text = Text[..From] + Text[To..];
            Caret = Mark = From;
        }

        public void Move(int way, bool word, bool select)
        {
            // Without Shift the first arrow only goes to that end of the selection.
            if (!select && !word && From != To) Caret = way < 0 ? From : To;
            else Caret = Next(way, word);
            if (!select) Mark = Caret;
        }

        public void SelectWord()
        {
            Mark = Caret = Math.Clamp(Caret, 0, Text.Length);
            while (Mark > 0 && Text[Mark - 1] != ' ') Mark--;
            while (Caret < Text.Length && Text[Caret] != ' ') Caret++;
        }

        private int Next(int way, bool word)
        {
            int at = Math.Clamp(Caret + way, 0, Text.Length);
            if (!word) return at;
            if (way < 0)
            {
                while (at > 0 && Text[at] == ' ') at--;
                while (at > 0 && Text[at - 1] != ' ') at--;
            }
            else
            {
                while (at < Text.Length && Text[at] != ' ') at++;
                while (at < Text.Length && Text[at] == ' ') at++;
            }
            return at;
        }
    }
}
