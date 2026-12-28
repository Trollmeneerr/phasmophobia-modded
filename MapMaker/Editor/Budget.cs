using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>How much of what a map can hold is used, and which maps of the game have to be read for it.</summary>
    public sealed partial class EditorSession
    {
        private int _views, _viewsOf = -1;
        private string _blockText = "";
        private readonly List<string> _budget = new();
        /// <summary>The game's maps that things come from, with those things; the one with the fewest first, as that is the one to do without.</summary>
        private readonly List<(string text, List<int> ids)> _lenders = new();
        /// <summary>The scenes of those maps, and for which version of the map the browser knows them.</summary>
        private readonly List<string> _packs = new();
        private int _packsOf = -1;

        /// <summary>Only after a change.</summary>
        private void CountMap()
        {
            if (_viewsOf == Version) return;
            (_views, _viewsOf) = (MapCheck.Views(Map), Version);
            var (high, medium, low) = Hiding.Blocked(Hiding.Count(Map));
            _blockText = $"Blocked at high {high}, medium {medium}, low {low}, none: all";
            _budget.Clear();
            _budget.Add($"{Map.Items.Count} of {MapFile.MaxItems} things");
            _budget.Add($"{Map.WallParts.Count} of {MapFile.MaxWallParts} doors, windows and other wall parts");
            _budget.Add($"{Map.Rooms.Count} of {MapFile.MaxRooms} rooms");
            _lenders.Clear();
            _packs.Clear();
            foreach (var pack in Map.Items.Where(o => Catalog.Get(o.Asset) is { Pack.Length: > 0 }).GroupBy(o => Catalog.Get(o.Asset).Pack).OrderBy(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
            {
                _lenders.Add(($"{AssetList.MapName(pack.Key)}: {pack.Count()} thing(s)", pack.Select(o => o.Id).ToList()));
                _packs.Add(pack.Key);
            }
            _budget.Add(_lenders.Count == 0 ? "Everything comes from the test level" : $"Things from {_lenders.Count} other game map(s). With fewer it");
            if (_lenders.Count > 0) _budget.Add("loads faster. Click one to choose its things:");
        }

        /// <summary>Tells the browser which maps are loaded already. Not while something moves: then every picture is a change.</summary>
        private void TellLoaded()
        {
            if (_act != Act.None || _packsOf == Version) return;
            CountMap();
            _packsOf = Version;
            List.UseLoaded(_packs);
        }

        private void BudgetPart(Ui ui, float x, ref float y, float w, Action<string> line)
        {
            foreach (string text in _budget) line(text);
            y += 4f;
            foreach (var (text, ids) in _lenders)
            {
                bool hit = ui.Button(x, y, w, 26f, text, false, true, Align.Left, 0, 13) && _act == Act.None;
                y += 29f;
                if (!hit) continue;
                ChooseFrom(ids);
                return;
            }
            y += 4f;
        }

        /// <summary>Chooses these on the floor that has the first of them, and shows it.</summary>
        private void ChooseFrom(List<int> ids)
        {
            StopTyping();
            var items = Map.Items.Where(o => ids.Contains(o.Id)).ToList();
            if (items.Count == 0) return;
            int floor = items.Exists(o => o.Floor == Floor) ? Floor : items[0].Floor;
            if (floor != Floor) GoTo(floor);
            _selected = 0;
            List<ItemData> here = items.FindAll(o => o.Floor == floor), free = here.FindAll(o => !o.Locked);
            if (free.Count > 0) ChooseAlso(free.Select(o => WholeOf(o.Id)).Distinct().ToList()); else _selected = here[0].Id;
            Eye.Show(here[0].X, here[0].Z, 8f);
            if (here.Count < items.Count) Say($"{here.Count} of them are on this floor");
        }

        /// <summary>The walls, floor and ceiling of this room, with their colours, for every room of its floor.</summary>
        private void LookEverywhere(RoomData like)
        {
            StopTyping();
            int changed = 0;
            foreach (RoomData room in Map.Rooms)
            {
                if (room == like || room.Floor != like.Floor) continue;
                (room.Wall, room.Sides, room.Ground, room.Ceiling) = (like.Wall, null, like.Ground, like.Ceiling);
                (room.SideTints, room.WallTint, room.GroundTint, room.CeilingTint) = (null, like.WallTint, like.GroundTint, like.CeilingTint);
                (room.SideSizes, room.WallSize, room.GroundSize, room.CeilingSize) = (null, like.WallSize, like.GroundSize, like.CeilingSize);
                changed++;
            }
            Done();
            Say($"{changed} other room(s) look the same now. Ctrl+Z takes it back");
        }
    }
}
