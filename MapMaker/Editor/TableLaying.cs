using System.Collections.Generic;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>"Lay the table" in the inspector of a table, and another set when it isn't nice.</summary>
    public sealed partial class EditorSession
    {
        private int _laySeed, _laidOn;
        // What the last time gave, and how the map was right after it: only then it can be taken away for another set.
        private List<int> _laid;
        private string _laidText;

        private bool CanLayAgain(ItemData table) => _laid != null && _laidOn == table.Id && ReferenceEquals(_laidText, _lastText);

        /// <param name="again">What the last time gave goes first; both together are one step for Undo.</param>
        private void LayTable(ItemData table, bool again)
        {
            StopTyping();
            if (again)
            {
                HashSet<int> gone = _laid.ToHashSet();
                Map.Items.RemoveAll(i => gone.Contains(i.Id));
                _laySeed++;
            }
            else _laySeed = 0;
            TableSet.Result done = TableSet.Lay(Map, table, _laySeed);
            if (again || done.Added.Count > 0)
            {
                _sameStep = again;
                Done();
                _sameStep = false;
            }
            (_laid, _laidOn, _laidText) = again || done.Added.Count > 0 ? (done.Added, table.Id, _lastText) : (null, 0, null);
            if (done.Chairs == 0) Say("Put chairs at it first", true);
            else if (done.Laid == 0) Say(done.Full ? "This map is full" : "There is no free place on it before the chairs", true);
            else Say($"Laid for {done.Laid}{(done.Laid < done.Chairs ? $" of the {done.Chairs} chairs" : "")}. \"Another set\" gives other plates.");
        }
    }
}
