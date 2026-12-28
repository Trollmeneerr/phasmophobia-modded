using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>Another thing of the same type in the same place, several things in one line, and taking over what the mouse points at.</summary>
    public sealed partial class EditorSession
    {
        // ── Another one like it ─────────────────────────────────────────────────

        private const int AlikePage = 12;
        private bool _alikeAll;
        // The page that is shown, worked out again when another thing is chosen or it became another one.
        private (int item, string asset, int version) _alikeFor;
        private int _alikeAt, _alikeSame;
        private readonly List<(string id, string picture)> _alikeShown = new();

        private void AlikePart(DrawList d, Ui ui, EditorInput i, float x, ref float y, float w, ItemData item)
        {
            IReadOnlyList<Asset> all = Alike.To(item.Asset);
            if (_alikeFor.item != item.Id || _alikeFor.asset != item.Asset)
            {
                if (_alikeFor.item != item.Id) _alikeAll = false;
                AlikeTurn(all, IndexOf(all, item.Asset) / AlikePage);
            }
            if (_alikeFor != (item.Id, item.Asset, Version)) (_alikeFor, _alikeSame) = ((item.Id, item.Asset, Version), Map.Items.Count(o => o.Asset == item.Asset && !o.Locked));
            float ty = y;
            y += 23f;
            string clicked = Pictures(d, ui, i, x, ref y, w, LampSide, _alikeShown, item.Asset, out string over);
            d.Text(x, ty, w, 21f, Ui.Cut(Catalog.Get(over ?? item.Asset)?.Name ?? "", w, 13, false), 13, over != null ? Accent : Dim);
            int pages = (all.Count + AlikePage - 1) / AlikePage;
            if (pages > 1)
            {
                if (ui.Button(x, y, 60f, 27f, "<", false, _alikeAt > 0, Align.Middle, 0, 14)) { AlikeTurn(all, _alikeAt - 1); }
                d.Text(x + 60f, y, w - 120f, 27f, $"{_alikeAt + 1} of {pages}", 13, Dim, Align.Middle);
                if (ui.Button(x + w - 60f, y, 60f, 27f, ">", false, _alikeAt < pages - 1, Align.Middle, 0, 14)) { AlikeTurn(all, _alikeAt + 1); }
                y += 31f;
            }
            if (_alikeSame > 1)
            {
                if (ui.Button(x, y, w, 28f, _alikeAll ? $"Changes all {_alikeSame} in the map" : $"Changes only this one of {_alikeSame}", _alikeAll, true, Align.Middle, 0, 13)) { StopTyping(); _alikeAll = !_alikeAll; }
                y += 32f;
            }
            if (clicked != null && clicked != item.Asset && _act == Act.None) { StopTyping(); Become(Catalog.Get(clicked)); }
        }

        private void AlikeTurn(IReadOnlyList<Asset> all, int page)
        {
            _alikeAt = page;
            _alikeShown.Clear();
            for (int n = page * AlikePage; n < Math.Min(all.Count, (page + 1) * AlikePage); n++) _alikeShown.Add((all[n].Id, all[n].Id));
        }

        private static int IndexOf(IReadOnlyList<Asset> all, string id) { for (int n = 0; n < all.Count; n++) if (all[n].Id == id) return n; return 0; }

        /// <summary>The next or the one before it, round and round.</summary>
        private void NextAlike(int by)
        {
            if (_newItem == null && (SelectedItem == null || _act != Act.None)) { if (_act == Act.None) Say("Click a thing first; then , and . give another one like it", true); return; }
            string now = (_newItem ?? SelectedItem).Asset;
            IReadOnlyList<Asset> all = Alike.To(now);
            if (all.Count < 2) { Say("There is only one of this kind", true); return; }
            Asset next = all[(IndexOf(all, now) + by + all.Count) % all.Count];
            if (_newItem == null) { Become(next); return; }
            float turn = _hanging.Turn;
            HangItem(new ItemData { Asset = next.Id, Control = Wiring.Usual(next.Id), Size = _newItem.Size });
            if (_newItem == null) return;
            _hanging.Turn = turn;
            Say(next.Name);
        }

        /// <summary>The chosen thing, all chosen ones that are the same, or all of them in the map.</summary>
        private void Become(Asset asset)
        {
            if (IsLocked() || SelectedItem is not { } item) return;
            string was = item.Asset;
            int gone = 0, changed = 0;
            foreach (ItemData one in Map.Items.Where(o => o.Asset == was && !o.Locked && (_alikeAll && _alikeFor.item == item.Id || o == item || _also.Contains(o.Id))).ToList())
            {
                if (!Map.Items.Contains(one)) continue; // it stood on one before it
                gone += Alike.Replace(Map, one, asset);
                changed++;
            }
            _also.RemoveAll(id => !Map.Items.Exists(o => o.Id == id));
            Done();
            Say((changed > 1 ? $"{changed} x " : "") + asset.Name + (gone > 0 ? $"; {gone} thing(s) on it didn't fit any more and are gone. Ctrl+Z puts them back" : ""), gone > 0);
        }

        // ── In one line ─────────────────────────────────────────────────────────

        private void LinePart(Ui ui, float x, ref float y, float w)
        {
            float top = y;
            bool Half(int row, int n, int of, string text, string tip, bool enabled = true) { float bw = (w - (of - 1) * 6f) / of; return ui.Button(x + n * (bw + 6f), top + row * 34f, bw, 30f, text, false, enabled, Align.Middle, 0, 13, null, tip) && _act == Act.None; }
            if (Half(0, 0, 2, "In one line", "Beside each other, as the first one you chose")) PutInLine(LineUp.Row, 2);
            else if (Half(0, 1, 2, "Push together", "Against each other, without a gap; the first one you chose stays")) PutInLine(Kitchen.PushTogether, 2);
            else if (Half(1, 0, 3, "Same space", "As much space between all of them; the outer two stay", _also.Count > 1)) PutInLine(LineUp.Spread, 3);
            else if (Half(1, 1, 3, "Same height", "As high as the first one you chose")) PutInLine(LineUp.Height, 2);
            else if (Half(1, 2, 3, "Same way", "They look the way the first one does")) PutInLine(LineUp.Look, 2);
            y += 72f;
        }

        private void PutInLine(Action<IReadOnlyList<ItemData>> change, int least)
        {
            StopTyping();
            if (IsLocked()) return;
            // What stands on another chosen thing goes along with that one.
            List<ItemData> chosen = Chosen().ToList(), carried = chosen.SelectMany(o => Placing.Riders(Map.Items, o)).Distinct().ToList();
            List<ItemData> all = chosen.Where(o => !carried.Contains(o)).OrderByDescending(o => o.Id == _selectedId).ToList();
            if (all.Count < least) { Say(least == 2 ? "Choose two things that stand beside each other" : "Choose three or more things beside each other", true); return; }
            var before = all.ConvertAll(o => (item: o, was: o.Clone(), riders: Placing.Riders(Map.Items, o)));
            change(all);
            foreach (var (item, was, riders) in before) Placing.Carry(riders, was, item);
            Done();
        }

        // ── Pick: what is under the mouse, once more ────────────────────────────

        private void PickUp()
        {
            StopTyping();
            if (!_inside || _act != Act.None) return;
            Hit hit = _hit;
            RoomData room = hit.Kind is HitKind.Floor or HitKind.Wall ? Map.Rooms.FirstOrDefault(r => r.Id == hit.Id) : null;
            if (_pieceUnder is { } piece) HangItem(new ItemData { Asset = piece.Asset, Angle = piece.Angle, Size = MathF.Round(piece.Size * 20f) / 20f });
            else if (hit.Kind == HitKind.Item && Map.Items.FirstOrDefault(o => o.Id == hit.Id) is { } item && !Stairs.Is(item)) { ItemData like = item.Clone(); like.Name = Hideout.Is(item) ? item.Name : null; HangItem(like, Hideout.Is(item) ? AlongWith(Map.Items, item) : null); Say("Another one: " + (Catalog.Get(like.Asset)?.Name ?? "")); }
            else if (hit.Kind == HitKind.Part && Map.WallParts.FirstOrDefault(p => p.Id == hit.Id) is { } part) { HangLike(part); Say("Another one: " + MapCheck.NameOf(part.Kind).ToLowerInvariant()); }
            else if (room != null)
            {
                LookData look = hit.Kind == HitKind.Floor ? Looks.Ground(room.Ground) : Looks.Wall(room.WallOn(SideOf(room, hit)));
                PaintWith(look);
                (_paintColour, _paintTint) = (true, hit.Kind == HitKind.Floor ? room.GroundTint : room.WallTintOn(SideOf(room, hit)));
                Say($"{look.Name}: click other rooms to give them this {(hit.Kind == HitKind.Floor ? "floor" : "wall")}. Shift+click: {(_oneWall ? "the whole room" : "only one wall")}");
            }
            else Say("Point at a thing, a wall or a floor", true);
        }

        /// <summary>The side of the room that was hit, also when it is seen from outside: 0 north, 1 east, 2 south, 3 west.</summary>
        private static int SideOf(RoomData room, in Hit hit)
        {
            // Which way that wall looks says it, also near a corner; but not of the end of a wall, beside a door.
            if (hit.Normal.Y == 0f)
            {
                bool inside = room.Contains(hit.At.X + hit.Normal.X * 0.15f, hit.At.Z + hit.Normal.Z * 0.15f);
                float x = inside ? -hit.Normal.X : hit.Normal.X, z = inside ? -hit.Normal.Z : hit.Normal.Z;
                int side = MathF.Abs(x) > MathF.Abs(z) ? x > 0f ? 1 : 3 : z > 0f ? 0 : 2;
                if (MathF.Abs((side % 2 == 1 ? hit.At.X : hit.At.Z) - OwnWalls.LineOf(room, side).line) < 0.2f) return side;
            }
            float[] away = { MathF.Abs(room.North - hit.At.Z), MathF.Abs(room.East - hit.At.X), MathF.Abs(hit.At.Z - room.Z), MathF.Abs(hit.At.X - room.X) };
            return Array.IndexOf(away, away.Min());
        }
    }
}
