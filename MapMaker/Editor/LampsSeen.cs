using System.Collections.Generic;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// Ceiling lamps hang between the camera and the room, so they are only seen when their room is chosen, or the lamp itself.
    /// Their light always stays. What isn't seen can't be clicked in the picture either.
    /// </summary>
    public sealed partial class EditorSession
    {
        /// <summary>The placed ceiling lamps that aren't seen now.</summary>
        private readonly HashSet<int> _unseen = new();
        /// <summary>The parts of the chosen room.</summary>
        private readonly HashSet<int> _lampRooms = new();
        private bool _allLamps = true;
        private (bool, int, int, int) _lampsKey;

        /// <summary>Goes up when other lamps are seen.</summary>
        public int LampsVersion { get; private set; }

        /// <summary>False for a ceiling lamp of which only the light is there now.</summary>
        public bool ShowsLamp(in Thing t) => _allLamps || t.Kind switch { ThingKind.Lamp => _lampRooms.Contains(t.Id), ThingKind.Item => !_unseen.Contains(t.Id), _ => true };

        /// <summary>At the end of every picture; it only does something when something else was chosen or the map changed.</summary>
        private void WatchLamps()
        {
            bool all = Walking || _tool == Tool.Link; // to link a lamp with its switch it has to be seen
            int also = 0;
            foreach (int id in _also) also = also * 31 + id;
            var key = (all, _selectedId, also, Version);
            if (key == _lampsKey) return;
            _lampsKey = key;
            _allLamps = all;
            _unseen.Clear();
            _lampRooms.Clear();
            if (!all)
            {
                if (SelectedRoom is { } room) foreach (RoomData tile in Shape.Tiles(Map, room)) _lampRooms.Add(tile.Id);
                foreach (ItemData o in Map.Items)
                    if (Wiring.IsCeilingLamp(o.Asset) && o.Id != _selectedId && !_also.Contains(o.Id) && !(_lampRooms.Count > 0 && Layout.RoomAt(Map, o) is { } its && _lampRooms.Contains(its.Id))) _unseen.Add(o.Id);
            }
            LampsVersion++;
        }
    }
}
