using System;
using System.Collections.Generic;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// A small card in the top left of the picture: the first thing the map still needs, with one button for it. The whole
    /// list stays in the settings (Issues.cs); this only takes its first line.
    /// </summary>
    public sealed partial class EditorSession
    {
        private const float NextW = 300f, ReadyFor = 4f;
        private bool _nextClosed;
        private Finding _next;
        private int _nextOf = -1;
        private float _readySeen;
        private List<string> _nextLines;
        private string _nextButton;
        private float _nextX, _nextY, _nextH;
        private bool _nextShown;

        private void ShowNext(bool on) => (_nextClosed, _readySeen) = (!on, 0f);

        /// <summary>The first fault, or the advice that matters most. Only looked for again when the list changed.</summary>
        private void FindNext()
        {
            ListIssues();
            if (_nextOf == _issuesVersion) return;
            _nextOf = _issuesVersion;
            _next = null;
            int best = int.MaxValue;
            foreach (var (issue, _, hidden) in _issues)
            {
                int rank = hidden ? int.MaxValue : issue.Fault ? 0 : issue.Need == Need.Hiding ? 1 : issue.Need == Need.MoreHiding ? 2 : 3;
                if (rank < best) (_next, best) = (issue, rank);
            }
            (string says, _nextButton) = _next == null ? ("Ready to play", null) : _next.Need switch
            {
                Need.Rooms => ("Draw your first room.", "Start"),
                Need.FrontDoor => ("Add a front door.", "Add it for me"),
                Need.Breaker => ("Add a breaker box.", "Add it for me"),
                Need.Stairs or Need.WayIn => (_next.Text + ".", "Add it for me"),
                Need.Hiding => ("Add a closet to hide in.", "Add it for me"),
                Need.MoreHiding => ("Add more places to hide.", "Start"),
                _ => (_next.Text + ".", _next.Id != 0 ? "Show me" : "Show the list")
            };
            _nextLines = Ui.Wrap(says, NextW - 24f, 14, false, 3);
            if (_next != null) _readySeen = 0f;
        }

        /// <summary>Where the card is in this frame, and whether it is there at all: the picture under it takes no clicks then.</summary>
        private void PlaceNext(float time)
        {
            _nextShown = false;
            if (_nextClosed || Walking || _dialog != Dialog.None || _act != Act.None) return;
            FindNext();
            if (_next == null && (_readySeen += time) > ReadyFor) return;
            _nextX = ViewX + 10f;
            _nextY = Top + Bar + 18f + FloorRows * FloorHigh + 8f;
            _nextH = 28f + _nextLines.Count * 19f + (_nextButton != null ? 40f : 8f);
            if (_corner && CornerAt() is var (cx, cy, _, ch) && _nextX + NextW > cx - 8f) _nextY = MathF.Max(_nextY, cy + ch + 8f);
            _nextShown = _nextY + _nextH <= High - BrowserHeight - Hint - 8f;
        }

        private bool OverNext(in EditorInput i) => _nextShown && i.X >= _nextX && i.X < _nextX + NextW && i.Y >= _nextY && i.Y < _nextY + _nextH;

        private void NextCard(DrawList d, Ui ui)
        {
            if (!_nextShown) return;
            float x = _nextX, y = _nextY;
            d.Box(x, y, NextW, _nextH, Theme.Surface, Theme.Edge, 8);
            d.Icon(x + 12f, y + 8f, 14f, _next == null ? "good" : _next.Fault ? "fault" : "help", _next == null ? Good : _next.Fault ? Bad : Theme.Warn);
            d.Text(x + 34f, y + 5f, 160f, 20f, _next == null ? "All done" : "Next step", 12, Dim, Align.Left, true);
            if (ui.Button(x + NextW - 28f, y + 4f, 24f, 22f, "", false, true, Align.Middle, 0, 13, "close", "Close; it is back with View > Next step")) { ShowNext(false); return; }
            float ly = y + 28f;
            foreach (string line in _nextLines) { d.Text(x + 12f, ly, NextW - 24f, 19f, line, 14, Theme.Text); ly += 19f; }
            if (_nextButton != null && ui.Button(x + 12f, ly + 6f, NextW - 24f, 28f, _nextButton, false, true, Align.Middle, Theme.Blue, 13)) DoNext();
        }

        private void DoNext()
        {
            StopTyping();
            Finding issue = _next;
            if (issue == null) return;
            if (issue.Need == Need.Rooms) SetTool(Tool.Room);
            else if (issue.Need == Need.MoreHiding) Take(Placeable.Closet);
            else if (issue.Need is Need.FrontDoor or Need.Breaker or Need.Stairs or Need.WayIn or Need.Hiding) FinishForMe(issue.Need, issue.Id);
            else if (issue.Id != 0) GoToIssue(issue.Id);
            else if (!Marks.IsOff(IssuesPart)) Marks.Switch(IssuesPart);
        }

        private void GoToIssue(int id)
        {
            SetTool(Tool.Select);
            _selected = id;
            var (x, z, size) = PlaceOf(id);
            Eye.Show(x, z, MathF.Max(size, 6f));
        }
    }
}
