using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// Furniture that is saved together, such as a table with its chairs, to put down again in any map. A group is a small map file with
    /// only things in it: the first one stands at 0,0 and carries the others.
    /// </summary>
    public sealed partial class EditorSession
    {
        private MapStore _groupStore;
        private List<string> _groupNames;
        private (int edits, int selected, int also) _canGroupOf = (-1, 0, 0);
        private bool _canGroup;

        /// <summary>Beside the rooms and maps.</summary>
        private MapStore GroupStore => _groupStore ??= new MapStore(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_maps.Folder)), "groups"));

        private List<string> OwnGroups()
        {
            if (_groupNames != null) return _groupNames;
            try { _groupNames = GroupStore.Names(); } catch (Exception) { _groupNames = new List<string>(); }
            List.UseGroups(_groupNames);
            return _groupNames;
        }

        /// <summary>Stairs belong to their floors, and a hiding spot is an asset of its own.</summary>
        private static bool MayGroup(ItemData item) => !Stairs.Is(item) && !Hideout.Is(item) && item.Hide == 0;

        /// <summary>At least two things are chosen, or one with something on it. Only looked at again after a change.</summary>
        private bool CanGroup
        {
            get
            {
                int also = 0;
                foreach (int id in _also) also = also * 31 + id;
                var now = (_edits, _selectedId, also);
                if (now == _canGroupOf || _act != Act.None) return _canGroup;
                _canGroupOf = now;
                return _canGroup = SelectedItem is { } first && With(Map.Items, first).Append(first).Where(MayGroup).Skip(1).Any();
            }
        }

        private void SaveGroup()
        {
            StopTyping();
            if (_act != Act.None || SelectedItem is not { } first) return;
            List<ItemData> all = With(Map.Items, first).Prepend(first).ToList(), things = all.FindAll(MayGroup);
            if (things.Count < 2) return;
            string name = FreeGroupName(NameOf(things[0]));
            try { GroupStore.Save(TakeGroup(things, name)); }
            catch (Exception ex) { Say("Saving the group failed: " + ex.Message, true); return; }
            (_groupNames, _group, _search, _folded, _cardScroll) = (null, AssetList.Grouped, "", false, default);
            int left = all.Count - things.Count;
            Say($"\"{name}\" is now with \"My groups\" below" + (left > 0 ? $", without {left} thing(s): stairs and hiding spots can't be in it" : ""));
        }

        private string FreeGroupName(string name)
        {
            string free = name = MapFile.CleanName(name, "Group", MapFile.MaxName - 4); // with place for a number
            for (int n = 2; GroupStore.Exists(free); n++) free = $"{name} {n}";
            return free;
        }

        /// <summary>The things as a small map of their own. The first carries the rest, so that is the lowest one: with a cup chosen before its table, the table.</summary>
        internal static MapData TakeGroup(IReadOnlyList<ItemData> things, string name)
        {
            float low = things.Min(o => o.Y);
            ItemData first = things.Where(o => o.Y < low + 0.01f).MinBy(o => (o.X - things[0].X) * (o.X - things[0].X) + (o.Z - things[0].Z) * (o.Z - things[0].Z));
            var made = new MapData { Name = name };
            foreach (ItemData o in things.Where(o => o != first).Prepend(first))
            {
                ItemData own = o.Clone();
                (own.X, own.Z, own.Floor, own.Locked) = (o.X - first.X, o.Z - first.Z, 0, false);
                if (own.Switches != null) (own.Switches, own.Control) = (null, Wiring.Usual(own.Asset));
                made.Items.Add(own);
            }
            return MapFile.Copy(made);
        }

        private void ReadGroup(Card card)
        {
            try
            {
                MapData saved = GroupStore.Load(card.Name);
                if (saved.Items.Count == 0 || !saved.Items.TrueForAll(MayGroup)) throw new MapFileException("This isn't a group of furniture");
                if (saved.Items.Find(o => Catalog.Get(o.Asset) == null) is { } strange) throw new MapFileException($"This version doesn't have \"{strange.Asset}\"");
                (card.Things, card.Size, card.Picture, card.CutAt) = (saved, $"{saved.Items.Count} thing(s)", AssetList.Biggest(saved), 0f);
            }
            catch (Exception ex) { (card.Problem, card.Size) = (ex.Message, "Damaged"); } // a click says why
        }

        private void HangGroup(MapData saved) => HangItem(saved.Items[0], saved.Items.Skip(1).ToList());
    }
}
