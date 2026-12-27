using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>Advice that the maker doesn't want to see any more, in a small text file next to the maps. A damaged file only costs the lines that are wrong.</summary>
    internal sealed class HiddenIssues
    {
        private const int Most = 2000, MostBytes = 512 * 1024, Longest = 300;
        private readonly string _path;
        private readonly HashSet<string> _keys = new(StringComparer.Ordinal);

        public HiddenIssues(string path)
        {
            _path = path;
            try
            {
                if (!File.Exists(path) || new FileInfo(path).Length > MostBytes) return;
                foreach (string line in File.ReadLines(path)) if (line.Length is > 0 and <= Longest && _keys.Count < Most) _keys.Add(line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        /// <summary>By the map, the words and the place: when the thing is moved, it is looked at again.</summary>
        public static string KeyOf(string map, Finding issue, float x, float z)
        {
            string key = FormattableString.Invariant($"{map}|{issue.Text}|{(issue.Id == 0 ? 0f : x):0.0}|{(issue.Id == 0 ? 0f : z):0.0}");
            key = string.Concat(key.Select(c => char.IsControl(c) ? ' ' : c));
            return key.Length > Longest ? key[^Longest..] : key;
        }

        public bool Has(string key) => _keys.Contains(key);

        public void Set(IEnumerable<string> keys, bool hidden)
        {
            foreach (string key in keys) if (!hidden) _keys.Remove(key); else if (_keys.Count < Most) _keys.Add(key);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                File.WriteAllLines(_path + ".new", _keys);
                File.Move(_path + ".new", _path, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // it's still remembered until the game stops
        }
    }

    /// <summary>What has to be fixed and what is only advice: a bar at the bottom of the settings that folds out. Advice can be hidden.</summary>
    public sealed partial class EditorSession
    {
        private const string IssuesPart = "Issues"; // in Marks it is "off" while it is open: at first it is folded
        private HiddenIssues _hiddenIssues;
        private HiddenIssues Hidden => _hiddenIssues ??= new HiddenIssues(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_maps.Folder)), "issues.txt"));

        /// <summary>What the list shows, with its key and whether it is hidden; and how many are hidden.</summary>
        private readonly List<(Finding issue, string key, bool hidden)> _issues = new();
        private List<Finding> _issuesOf;
        private int _issuesHidden, _issuesFaults;
        /// <summary>Another number every time the list is made again.</summary>
        private int _issuesVersion;
        private bool _showHidden;
        private string _issuesText = "", _hiddenText = "";
        private bool IssueTools => _issuesHidden > 0 || _issues.Count - _issuesFaults > 1;

        /// <summary>Only when the map was checked again, or something was hidden.</summary>
        private void ListIssues()
        {
            if (ReferenceEquals(_issuesOf, _findings)) return;
            _issuesOf = _findings;
            _issuesVersion++;
            _issues.Clear();
            (_issuesHidden, _issuesFaults) = (0, 0);
            var after = new List<(Finding, string, bool)>();
            foreach (Finding f in _findings)
            {
                var (x, z, _) = f.Id == 0 ? default : PlaceOf(f.Id);
                string key = f.Fault ? null : HiddenIssues.KeyOf(Map.Name, f, x, z);
                bool hidden = key != null && Hidden.Has(key);
                if (f.Fault) _issuesFaults++;
                if (!hidden) _issues.Add((f, key, false));
                else { _issuesHidden++; if (_showHidden) after.Add((f, key, true)); }
            }
            int advice = _issues.Count - _issuesFaults;
            _issues.AddRange(after);
            _issuesText = _issuesFaults > 0 ? $"To fix ({_issuesFaults})" : advice > 0 ? $"Advice ({advice})" : "Ready to play";
            _hiddenText = _showHidden ? "Don't show hidden" : $"Show hidden ({_issuesHidden})";
        }

        private void HideIssues(List<string> keys, bool hide)
        {
            if (keys.Count == 0) return;
            Hidden.Set(keys, hide);
            _issuesOf = null;
            if (hide) Say(keys.Count == 1 ? "Hidden. \"Show hidden\" brings it back" : $"{keys.Count} hidden. \"Show hidden\" brings them back");
        }

        /// <summary>Under the rest of the settings; a click on one shows where it is.</summary>
        private void ToFix(DrawList d, Ui ui, EditorInput i, float x0, float y, float bottom)
        {
            float x = x0 + 14f, w = Right - 28f;
            bool open = Marks.IsOff(IssuesPart), advice = _issues.Count > _issuesFaults;
            d.Fill(x0, y, Right, bottom - y, Panel);
            bool finish = _findings.Count > 0 && Map.Rooms.Count > 0, over = ui.Over(x0, y, finish ? w - 116f : Right, 34f);
            d.Fill(x0, y, Right, 34f, over ? Theme.Over : Theme.Page);
            d.Fill(x0, y, Right, 1f, Theme.Line);
            uint color = _issuesFaults > 0 ? Bad : advice ? Theme.Warn : Good;
            d.Icon(x - 4f, y + 10f, 14f, open ? "down" : "right", Dim);
            d.Icon(x + 14f, y + 9f, 16f, _issuesFaults > 0 ? "fault" : advice ? "help" : "good", color);
            d.Text(x + 37f, y, 140f, 34f, _issuesText, 13, color, Align.Left, true);
            if (finish && ui.Button(x + w - 122f, y + 4f, 122f, 26f, "Finish for me", false, true, Align.Middle, _nextShown ? 0 : Theme.Blue, 13)) { FinishForMe(); return; }
            if (over && i.LeftDown) { StopTyping(); Marks.Switch(IssuesPart); return; }
            if (!open) return;
            y += 38f;
            if (IssueTools)
            {
                float half = (w - 6f) / 2f;
                if (ui.Button(x, y, half, 25f, "Hide all advice", false, _issues.Exists(n => n.key != null && !n.hidden), Align.Middle, 0, 13, "hidden")) { HideIssues(_issues.Where(n => n.key != null && !n.hidden).Select(n => n.key).ToList(), true); return; }
                if (ui.Button(x + half + 6f, y, half, 25f, _hiddenText, _showHidden, _issuesHidden > 0, Align.Middle, 0, 13, "eye")) { (_showHidden, _issuesOf) = (!_showHidden, null); return; }
                y += 30f;
            }
            if (_issues.Count == 0) { d.Text(x, y, w, 26f, _issuesHidden > 0 ? "Everything else is as it should be." : "Everything a match needs is there.", 13, Dim); return; }
            string change = null;
            bool hide = false;
            ui.List(x, y, w, bottom - 4f - y, FindingH, _issues.Count, ref _findScroll, (n, ly) =>
            {
                if (n >= _issues.Count) return;
                var (f, key, hidden) = _issues[n];
                float text = w - 25f - (key != null ? 26f : 0f);
                bool at = f.Id != 0 && ui.Over(x, ly, w - 10f, FindingH - 4f), eye = key != null && ui.Over(x + w - 38f, ly, 28f, FindingH - 4f);
                d.Fill(x, ly, w - 10f, FindingH - 4f, at && !eye ? Theme.DeepOver : Theme.Raised, 4);
                d.Fill(x, ly, 3f, FindingH - 4f, f.Fault ? Bad : hidden ? Theme.Faint : Theme.Warn);
                d.Text(x + 11f, ly, text, FindingH - 4f, Ui.Cut(f.Text, text, 13, false), 13, hidden ? Dim : Ink);
                if (key != null) d.Icon(x + w - 32f, ly + 7f, 16f, hidden ? "eye" : "hidden", eye ? Theme.Text : Theme.Faint);
                if (!i.LeftDown) return;
                if (eye) { (change, hide) = (key, !hidden); return; }
                if (at) GoToIssue(f.Id);
            });
            if (change != null) HideIssues(new List<string> { change }, hide);
        }
    }
}
