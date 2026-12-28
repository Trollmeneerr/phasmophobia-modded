using System;
using System.Collections.Generic;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>The short menus under the tool bar: those of the buttons "Passages" and "Game logic", and "View" with everything about how the picture looks.</summary>
    public sealed partial class EditorSession
    {
        private enum Pop { None, Openings, Place, View }

        /// <summary>The menu that is open. While one is, nothing behind it takes the mouse or the keys.</summary>
        private Pop _pop;
        private float _popX;

        private static readonly (WallKind kind, string name, string icon, string does)[] Openings =
        {
            (WallKind.Door, "Door", "door", "Hang a door in a wall"),
            (WallKind.Passage, "Passage", "passage", "An opening without a door"),
            (WallKind.Window, "Window", "window", "A window to look through"),
            (WallKind.Open, "No wall", "nowall", "Take away the wall between two rooms"),
        };

        /// <summary>What the game itself uses.</summary>
        private static readonly (Placeable what, string name, string icon, string does)[] Places =
        {
            (Placeable.Closet, "Closet", "closet", "A closet to hide in"),
            (Placeable.Breaker, "Breaker", "breaker", "The fuse box: every map needs one"),
            (Placeable.Switch, "Switch", "switch", "A light switch for a room"),
            (Placeable.HidingSpot, "Hiding spot", "part", "An outline to hide in: drag things into it"),
            (Placeable.Barrier, "Barrier", "barrier", "An invisible wall: stops players or the ghost"),
        };

        private const string StairsDo = "Stairs to the floor above. Other kinds are below, in \"Building parts\"";

        private void Take(Placeable what)
        {
            StopTyping();
            if (what == Placeable.Barrier) HangBarrier();
            else if (what == Placeable.HidingSpot) HangItem(new ItemData { Asset = Catalog.Hideout });
            else if (what == Placeable.Stairs) HangItem(new ItemData { Asset = Stairs.Straight });
            else HangPart(what == Placeable.Closet ? WallKind.Closet : what == Placeable.Breaker ? WallKind.Breaker : WallKind.Switch);
        }

        /// <summary>Which of those things hangs on the mouse, or null.</summary>
        private Placeable? OnMouse => _newPart switch
        {
            WallKind.Closet => Placeable.Closet,
            WallKind.Breaker => Placeable.Breaker,
            WallKind.Switch => Placeable.Switch,
            _ => _newItem == null ? null : Barrier.Is(_newItem) ? Placeable.Barrier : Hideout.Is(_newItem) ? Placeable.HidingSpot : Stairs.Is(_newItem) ? Placeable.Stairs : null
        };

        private void OpenPop(Pop pop, float x)
        {
            StopTyping();
            if (pop != Pop.View) Cancel(); // the view can change while something hangs on the mouse
            (_pop, _popX) = (pop, x);
        }

        private const float ViewMenuW = 270f, ToolMenuW = 330f, ToolRow = 46f, ViewRow = 32f;

        /// <param name="was">The menu that was open when this frame started: on the click that opens one, nothing in it is clicked.</param>
        private void PopMenu(DrawList d, Ui ui, EditorInput i, Pop was)
        {
            bool view = _pop == Pop.View, open = was == _pop;
            float w = view ? ViewMenuW : ToolMenuW;
            float h = view ? 12f + 64f + 5f * ViewRow + 6f : 12f + (_pop == Pop.Openings ? Openings.Length : Places.Length) * ToolRow;
            float x = Math.Clamp(_popX, 4f, _width - w - 4f), y = Top + Bar - 2f;
            d.Box(x, y, w, h, Theme.Surface, Theme.Edge, 8);
            bool outside = open && i.LeftDown && !ui.Over(x, y, w, h), esc = open && i.Escape;
            if (view) ViewMenu(d, ui, i, x, y + 6f, open);
            else ToolMenu(d, ui, i, x, y + 6f, open);
            if (outside || esc) _pop = Pop.None;
        }

        private bool MenuRow(DrawList d, Ui ui, EditorInput i, float x, float y, float w, float h, bool on, bool open)
        {
            bool over = ui.Over(x + 6f, y, w - 12f, h - 2f);
            if (on || over) d.Fill(x + 6f, y, w - 12f, h - 2f, on ? Theme.Blue : Theme.Raised, 4);
            return open && over && i.LeftDown;
        }

        private void ToolMenu(DrawList d, Ui ui, EditorInput i, float x, float y, bool open)
        {
            bool openings = _pop == Pop.Openings;
            int count = openings ? Openings.Length : Places.Length;
            for (int n = 0; n < count; n++, y += ToolRow)
            {
                var (name, icon, does) = openings ? (Openings[n].name, Openings[n].icon, Openings[n].does) : (Places[n].name, Places[n].icon, Places[n].does);
                bool hit = MenuRow(d, ui, i, x, y, ToolMenuW, ToolRow, false, open);
                d.Icon(x + 18f, y + 13f, 18f, icon, Theme.BlueText);
                d.Text(x + 46f, y + 4f, ToolMenuW - 58f, 20f, name, 14, Theme.Text, Align.Left, true);
                d.Text(x + 46f, y + 23f, ToolMenuW - 58f, 17f, does, 12, Dim);
                if (!hit) continue;
                _pop = Pop.None;
                if (openings) { StopTyping(); HangPart(Openings[n].kind); }
                else Take(Places[n].what);
                return;
            }
        }

        private void ViewMenu(DrawList d, Ui ui, EditorInput i, float x, float y, bool open)
        {
            const float w = ViewMenuW;
            d.Icon(x + 18f, y + 6f, 16f, "walls", Theme.BlueText);
            d.Text(x + 46f, y, w - 58f, 28f, "Walls", 13, Theme.Text, Align.Left, true);
            y += 28f;
            float bw = (w - 16f - 8f) / 3f;
            bool Walls(int n, string text, WallView view)
            {
                bool hit = ui.Button(x + 8f + n * (bw + 4f), y, bw, 30f, text, _walls == view, true, Align.Middle, 0, 13);
                return hit && open;
            }
            if (Walls(0, "Cut away", WallView.Cut)) SetWalls(WallView.Cut);
            if (Walls(1, "Low", WallView.Low)) SetWalls(WallView.Low);
            if (Walls(2, "Full", WallView.Full)) SetWalls(WallView.Full);
            y += 36f;
            d.Fill(x + 8f, y - 2f, w - 16f, 1f, Theme.Line);
            y += 2f;
            bool Row(string text, string icon, bool on, string key)
            {
                bool hit = MenuRow(d, ui, i, x, y, w, ViewRow, false, open);
                if (on) d.Icon(x + 14f, y + 7f, 16f, "good", Theme.BlueText); // the tick
                d.Icon(x + 40f, y + 7f, 16f, icon, Theme.Body);
                d.Text(x + 66f, y, w - 110f, ViewRow - 2f, text, 13, Theme.Body);
                if (key != null) d.Text(x + w - 46f, y, 32f, ViewRow - 2f, key, 12, Dim, Align.Right);
                y += ViewRow;
                return hit;
            }
            if (Row("Truck map", "map", _corner, null)) { _pop = Pop.None; ShowTruckMap(); }
            if (Row("Where the ghost walks", "ghost", _ghostWalk, null)) _ghostWalk = !_ghostWalk;
            if (Row("Names of the rooms", Marks.Names ? "names" : "hidden", Marks.Names, "N")) Marks.Switch("names");
            if (Row("Whole map", "whole", false, null)) { _pop = Pop.None; ShowAll(); }
            if (Row("Next step", "help", !_nextClosed, null)) ShowNext(_nextClosed);
        }

        private void SetWalls(WallView walls)
        {
            if (_walls == walls) return;
            _walls = walls;
            ShowBlocks();
        }
    }
}
