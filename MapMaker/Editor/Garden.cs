using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// What the map gets by itself and the player may want elsewhere: the trees and fences around the house, and the places of
    /// the cursed items. Lamps and switches are in Automatic.cs.
    /// </summary>
    public sealed partial class EditorSession
    {
        private const float SpotWide = 116f, SpotHigh = 20f, SpotUp = 38f; // the names are above the things

        private bool _garden, _showSpots;
        /// <summary>The piece of the surroundings that is chosen; it isn't in the map.</summary>
        private Placed? _piece, _pieceUnder;
        /// <summary>The cursed item that is chosen, as a place in <see cref="Cursed.All"/>; -1: none.</summary>
        private int _tag = -1, _tagUnder = -1;
        private List<(Placed piece, Picker.Box box)> _pieces = new();
        private List<CursedSpot> _spots;
        private string _piecesOf, _spotsOf;

        /// <summary>The player works on the trees: they are shown, also while the walls are cut.</summary>
        public bool InGarden => _garden && !Walking;

        private void LetGo() => (_piece, _pieceUnder, _tag, _tagUnder, _truckOn) = (null, null, -1, -1, false);

        private bool PressLoose(EditorInput i)
        {
            if (PressGround(i)) return true;
            LetGoOfOld(out int tag, out Placed? piece);
            if (tag < 0 && piece == null) return false;
            _selected = 0;
            (_tag, _piece) = (tag, tag >= 0 ? null : piece);
            (_act, _press, _pressX, _pressY, _wasSelected) = (Act.Press, _hit, i.X, i.Y, false);
            return true;
        }

        private void LetGoOfOld(out int tag, out Placed? piece)
        {
            (tag, piece) = (_tagUnder, _pieceUnder);
            LetGo();
        }

        // ── Around the house ────────────────────────────────────────────────────

        private void OpenGarden(bool on)
        {
            _garden = on;
            LetGo();
            if (!on) return;
            _aroundOn = false;
            (_group, _search, _folded, _cardScroll) = (Array.IndexOf(List.Groups, Catalog.OutsideGroup), "", false, default);
            _map = null;
        }

        /// <summary>What can be clicked: all that came by itself. Worked out again only after a finished change.</summary>
        private List<(Placed piece, Picker.Box box)> Pieces()
        {
            if (ReferenceEquals(_piecesOf, _lastText) || _act is not (Act.None or Act.Press)) return _pieces;
            _piecesOf = _lastText;
            _pieces = new();
            if (Surroundings.Plan(Map) is not { } made) return _pieces;
            foreach (Placed p in made.Pieces) if (!Catalog.IsWater(Surroundings.Piece(p.Asset))) _pieces.Add((p, Picker.BoxOf(p)));
            return _pieces;
        }

        // What belongs around the garden has nothing to line up with, and can be further away than anything else.
        private const float HowFar = 600f;

        /// <summary>It goes with the mouse over the ground, without looking for walls and tables.</summary>
        private bool IsWide(ItemData item) => Catalog.Get(item.Asset) is { } asset && (Catalog.IsBackground(asset) || asset.Group == Catalog.OutsideGroup && Surroundings.Away(Surroundings.Garden(Map), item.X, item.Z) > 0f);

        private void AimWide(ItemData item)
        {
            Vector3 at;
            if (_grab == null && Picker.AtHeight(Eye.Place, _way, 0f, out at, HowFar)) _grab = new Vector3(at.X - item.X, 0f, at.Z - item.Z);
            // Taken high above the ground, it stays at that height under the mouse.
            if (_grab is { } grab && Picker.AtHeight(Eye.Place - grab, _way, item.Y, out at, HowFar)) _aim = new Aim(at.X, at.Z);
        }

        private Hit OverGarden(Hit hit)
        {
            _pieceUnder = null;
            hit = OverTruck(hit);
            if (!_garden) return hit;
            foreach (ItemData item in Map.Items)
                if (Catalog.Get(item.Asset) is { } asset && asset.Aside != default && Picker.Through(Picker.BoxOf(Map, item), Eye.Place, _way, out float away, out Vector3 normal) && (hit.Kind == HitKind.None && !_truckUnder || away < hit.Away))
                    (hit, _truckUnder) = (new Hit(HitKind.Item, item.Id, Eye.Place + _way * away, normal, away), false);
            foreach (var (piece, box) in Pieces())
                if (Picker.Through(box, Eye.Place, _way, out float away, out Vector3 normal) && (hit.Kind == HitKind.None && _pieceUnder == null && !_truckUnder || away < hit.Away))
                    (hit, _pieceUnder, _truckUnder) = (new Hit(HitKind.None, 0, Eye.Place + _way * away, normal, away), piece, false);
            return hit;
        }

        private void GardenMarks(DrawList d)
        {
            GroundMarks(d);
            if (!_garden || _act is not (Act.None or Act.Press)) return;
            foreach (var (piece, box) in _pieces)
                if (_piece == piece) Cage(d, box, Accent, 2);
                else if (_pieceUnder == piece) Cage(d, box, 0xFFFFFFB0, 1);
        }

        /// <summary>It becomes a thing of the map, that can do what all others can.</summary>
        private void TakePiece()
        {
            if (_piece is not { } piece) return;
            LetGo();
            if (Map.Items.Count >= MapFile.MaxItems) { Say("This map is full", true); return; }
            if (!Forget(piece)) return;
            var (x, z) = Picker.FootOf(piece);
            var item = new ItemData { Id = Map.TakeId(), Asset = piece.Asset, X = MathF.Round(x * 100f) / 100f, Z = MathF.Round(z * 100f) / 100f, Angle = piece.Angle, Size = MathF.Round(piece.Size * 100f) / 100f };
            Map.Items.Add(item);
            Done();
            _selected = item.Id;
        }

        private void DropPiece()
        {
            if (_piece is not { } piece) return;
            LetGo();
            if (!Forget(piece)) return;
            Done();
            Say($"{Surroundings.Piece(piece.Asset).Name} is gone. \"Put back what I took away\" on the right brings all of them back.");
        }

        private bool Forget(Placed piece)
        {
            if (Map.Without?.Count >= MapFile.MaxWithout) { Say("That is the most that can be taken away. Fewer plants at once: \"Plants\" on the right.", true); return false; }
            (Map.Without ??= new List<string>()).Add(Surroundings.KeyOf(piece));
            return true;
        }

        // ── Cursed items ────────────────────────────────────────────────────────

        private List<CursedSpot> Spots()
        {
            if (_spots != null && (ReferenceEquals(_spotsOf, _lastText) || _act is not (Act.None or Act.Press))) return _spots;
            _spotsOf = _lastText;
            return _spots = Map.Rooms.Count == 0 ? new List<CursedSpot>() : Cursed.Spots(Map);
        }

        /// <summary>Where the one on the mouse is now, or where it stands.</summary>
        private Vector3 PlaceOf(in CursedSpot spot, int n)
        {
            if (_act is Act.Spot or Act.Turn && n == _tag && Map.Places != null)
                foreach (PlaceData p in Map.Places) if (p.Kind == spot.Kind.Id) return new Vector3(p.X, p.Y + Layout.BaseOf(p.Floor - Floor), p.Z);
            return new Vector3(spot.X, spot.Y + Layout.BaseOf(spot.Floor - Floor), spot.Z);
        }

        /// <summary>The models of the cursed items in <see cref="Things"/>; "N" says which one.</summary>
        public const int SpotId = int.MaxValue;
        /// <summary>As far as they are drawn now, for the outlines; -1: none.</summary>
        public int HoverSpot => Walking || _tagUnder == _tag || _act != Act.None ? -1 : _tagUnder;
        public int ChosenSpot => Walking ? -1 : _tag;

        private List<CursedSpot> _spotsSeen;
        private Vector3? _spotAt;
        private float _spotAngle;
        private int _spotOn;

        private bool CursedOpen => _group == AssetList.Cursed && _search == "" && !_folded;
        private bool SpotsShown => (_showSpots || _tag >= 0 || CursedOpen) && Map.Rooms.Count > 0;

        private void ShowSpots(bool on)
        {
            StopTyping();
            LetGo();
            _showSpots = on;
            if (on) { ChooseGroup(AssetList.Cursed); _folded = false; }
            else if (_group == AssetList.Cursed) ChooseGroup(AssetList.FirstGroup);
        }

        /// <summary>With the cursed items, when those are shown.</summary>
        private List<Thing> WithSpots(List<Thing> things)
        {
            _spotsSeen = SpotsShown ? Spots() : null;
            if (_spotsSeen == null) return things;
            var all = new List<Thing>(things.Count + _spotsSeen.Count);
            all.AddRange(things);
            for (int n = 0; n < _spotsSeen.Count; n++)
            {
                CursedSpot s = _spotsSeen[n];
                bool held = n == _tag && _act is Act.Spot or Act.Turn;
                if (!Walking && !held && s.Floor != Floor) continue;
                Vector3 at = PlaceOf(s, n);
                float angle = s.Angle;
                if (n == _tag && Map.Places != null) foreach (PlaceData p in Map.Places) if (p.Kind == s.Kind.Id) angle = p.Angle;
                all.Add(new Thing(SpotId, n, ThingKind.Cursed, s.Kind.Id, false, false, false, false, at.X, at.Y + Base, at.Z, angle, 1f, false));
            }
            return all;
        }

        private Picker.Box BoxOf(in CursedSpot spot, int n) => new(PlaceOf(spot, n), new Vector3(MathF.Max(spot.Kind.Width, 0.12f), MathF.Max(spot.Kind.Height, 0.05f), MathF.Max(spot.Kind.Depth, 0.12f)), spot.Angle);

        /// <summary>From the browser: it hangs on the mouse, as in its picture.</summary>
        private void HangSpot(int n)
        {
            if (Map.Rooms.Count == 0) { Say("Draw a room first", true); return; }
            Cancel();
            LetGo();
            (_tag, _selected, _tool) = (n, 0, Tool.Select);
            CursedSpot now = Spots()[n];
            TakeSpot(false, now.Own ? now.Angle : Eye.Quarter);
        }

        private Vector3 _spotFrom;

        private void TakeSpot(bool byDrag, float angle)
        {
            Begin(Act.Spot, byDrag);
            _spotAngle = angle;
            CursedSpot now = Spots()[_tag];
            _spotFrom = new Vector3(now.X, now.Y, now.Z);
        }

        /// <param name="another">On with the next one that has no place of the player yet.</param>
        private void SpotIsDown(bool another)
        {
            int left = Cursed.All.Count(k => !Cursed.IsOwn(Map, k.Id));
            string name = Cursed.All[_tag].Name;
            if (another && left > 0)
            {
                int next = _tag;
                do next = (next + 1) % Cursed.All.Length; while (Cursed.IsOwn(Map, Cursed.All[next].Id));
                HangSpot(next);
            }
            Say($"{name}: your place. " + (left == 0 ? "All seven have one now." : $"{left} of the 7 still get one by themselves."));
        }

        private void TurnSpot(bool free)
        {
            CursedSpot spot = Spots()[_tag];
            float angle = spot.Angle + _turned;
            angle = MathF.Abs(_turned) < 4f && !free ? spot.Angle : Layout.Degrees(free ? angle : MathF.Round(angle / 15f) * 15f);
            Cursed.Put(Map, spot.Kind.Id, spot.X, spot.Y, spot.Z, spot.Floor, angle);
            ItemsChanged();
        }

        /// <summary>All of them stay where they are now, also when the map changes; or none do.</summary>
        private void KeepSpots(bool keep)
        {
            if (keep) foreach (CursedSpot s in Spots()) { if (!s.Own) Cursed.Put(Map, s.Kind.Id, s.X, s.Y, s.Z, s.Floor, s.Angle); }
            else Map.Places = null;
            Done();
            Say(keep ? "The cursed items stay at these places now" : "All cursed items get a place by themselves again");
        }

        private Hit OverSpots(Hit hit, EditorInput i)
        {
            _tagUnder = -1;
            if (!SpotsShown || _aroundOn) return hit;
            List<CursedSpot> spots = Spots();
            float near = hit.Kind == HitKind.None ? float.MaxValue : hit.Away;
            for (int n = 0; n < spots.Count; n++)
                if (spots[n].Floor == Floor && Picker.Through(BoxOf(spots[n], n), Eye.Place, _way, out float away, out Vector3 normal) && away < near + 0.02f)
                    (hit, _tagUnder, near) = (new Hit(HitKind.None, 0, Eye.Place + _way * away, normal, away), n, away);
            for (int n = 0; n < spots.Count; n++)
                if (spots[n].Floor == Floor && Eye.OnScreen(PlaceOf(spots[n], n), out float x, out float y) && MathF.Abs(x - i.X) < SpotWide / 2f && MathF.Abs(y - SpotUp - i.Y) < SpotHigh / 2f)
                {
                    _tagUnder = n;
                    hit = new Hit(HitKind.None, 0, PlaceOf(spots[n], n), Vector3.UnitY, 0.1f);
                }
            return hit;
        }

        private void SpotTags(DrawList d)
        {
            if (!SpotsShown || _act is not (Act.None or Act.Press or Act.Spot or Act.Turn)) return;
            List<CursedSpot> spots = Spots();
            if (_tag >= spots.Count) { LetGo(); return; }
            for (int n = 0; n < spots.Count; n++)
            {
                if (spots[n].Floor != Floor && !(_act is Act.Spot or Act.Turn && n == _tag)) continue;
                Vector3 at = PlaceOf(spots[n], n);
                bool on = n == _tag;
                uint color = on ? Wrong ? Bad : Accent : n == _tagUnder ? 0xFFFFFFFFu : spots[n].Own ? 0xE0B8F0FFu : 0xB9A0C8FFu;
                if (spots[n].Kind.Id == Cursed.Circle)
                    for (int k = 0; k < 16; k++)
                    {
                        var (s0, c0) = MathF.SinCos(k * MathF.PI / 8f);
                        var (s1, c1) = MathF.SinCos((k + 1) * MathF.PI / 8f);
                        Eye.Line(d, at + new Vector3(s0, 0.03f, c0) * new Vector3(Layout.CircleRadius, 1f, Layout.CircleRadius), at + new Vector3(s1, 0.03f, c1) * new Vector3(Layout.CircleRadius, 1f, Layout.CircleRadius), 2, color);
                    }
                else if (!RealOutlines) Square(d, at.X - 0.12f, at.Z - 0.12f, at.X + 0.12f, at.Z + 0.12f, at.Y + 0.02f, 2, color);
                if (!Eye.OnScreen(at, out float x, out float y)) continue;
                y -= SpotUp;
                d.Fill(x - SpotWide / 2f, y - SpotHigh / 2f, SpotWide, SpotHigh, Theme.Glass);
                d.Text(x - SpotWide / 2f, y - SpotHigh / 2f, SpotWide, SpotHigh, spots[n].Kind.Name, 13, color, Align.Middle, on);
            }
        }

        private void MoveSpot(EditorInput i)
        {
            if (!_inside || _tag < 0) return;
            bool circle = Cursed.All[_tag].Id == Cursed.Circle;
            ItemData probe = Cursed.Probe(0f, 0f, Floor);
            Aim? aim = null;
            if (!circle) aim = Picker.AimFor(_start, _start.Items, _near, Eye.Place, _way, probe);
            else if (Picker.AtHeight(Eye.Place, _way, 0f, out Vector3 at)) aim = new Aim(at.X, at.Z);
            if (aim is not { } to) return;
            if (_lock != 0) to = _lock == AxisX ? new Aim(to.X, _lockFrom.Z) : new Aim(_lockFrom.X, to.Z);
            var now = new Vector3(to.X, _spotAngle, to.Z);
            if (_spotAt == now && _spotOn == Floor) return;
            (_spotAt, _spotOn) = (now, Floor);
            Map = _start.Clone();
            _why = null;
            (probe.X, probe.Z) = (to.X, to.Z);
            RoomData room = Layout.RoomAt(Map, to.X, to.Z, Floor);
            if (room == null) _why = "It has to be in a room";
            else if (Shape.FromWalls(Map, room, to.X, to.Z) < Layout.Half + 0.05f) _why = "This is in a wall";
            Cursed.Put(Map, Cursed.All[_tag].Id, to.X, circle ? 0f : Placing.Under(Map.Items, probe, to).y, to.Z, Floor, _spotAngle);
            ItemsChanged();
        }

        private void ResetTag()
        {
            if (_tag < 0) return;
            if (!Cursed.Reset(Map, Cursed.All[_tag].Id)) { Say("It has a place by itself already"); return; }
            Done();
            Say($"{Cursed.All[_tag].Name}: a place by itself again");
        }
    }
}
