using System;
using System.IO;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>The player's own pictures of the map: the list of them, and taking one with the camera of the editor.</summary>
    public sealed partial class EditorSession
    {
        /// <summary>What the names of these pictures begin with; the 3D world finds the picture itself.</summary>
        public const string PhotoId = "photo:";
        private static readonly string[] PhotoIds = MapPhotos.All.Select(k => PhotoId + k).ToArray();
        public static string IdOf(MapPhoto kind) => PhotoIds[(int)kind];

        private static readonly (string name, string does)[] PhotoTexts =
        {
            ("Cover", "On the card of your map"),
            ("Loading screen", "The large picture while the map loads"),
            ("Small loading picture", "Beside the text while the map loads")
        };

        private const float PhotoRow = 142f, PhotoTall = 118f;
        private readonly bool[] _photos = new bool[3]; // which there are; looked up when the dialog opens
        private MapPhoto? _photo;
        private WallView _wallsWas;
        private CameraKind _kindWas;
        private int _floorWas;

        /// <summary>The player chooses what will be in the picture: only the map is to be seen.</summary>
        public bool InPhoto => _photo != null;
        public MapPhoto PhotoKind => _photo ?? MapPhoto.Cover;
        /// <summary>The name that the open map is saved under; null when it never was.</summary>
        public string PhotoMap => _savedAs;
        /// <summary>The picture has to be made now; <see cref="PhotoTaken"/> is the answer.</summary>
        public bool TakesPhoto { get; private set; }
        /// <summary>How many degrees high the frame is.</summary>
        public float PhotoFov { get; private set; } = Cameras.Fov;

        private void OpenPictures()
        {
            StopTyping();
            Cancel();
            FindPhotos();
            (_dialog, _justOpened, _messageTime) = (Dialog.Pictures, true, 0f);
        }

        private void FindPhotos()
        {
            foreach (MapPhoto kind in MapPhotos.All) _photos[(int)kind] = _savedAs != null && MapPhotos.Has(_maps, _savedAs, kind);
        }

        private void PicturesDialog(DrawList d, Ui ui, EditorInput i, float width)
        {
            const float w = 680f, h = 560f, pad = 32f;
            float x = MathF.Round((width - w) / 2f), y = MathF.Round((High - h) / 2f), wide = MapPhotos.All.Max(k => MathF.Round(PhotoTall * MapPhotos.SizeOf(k).width / MapPhotos.SizeOf(k).height));
            d.Fill(0f, 0f, width, High, 0x000000A0);
            d.Box(x, y, w, h, Theme.Surface, Theme.Edge, 12);
            d.Icon(x + pad, y + 25f, 24f, "eye", Theme.BlueText);
            d.Text(x + pad + 34f, y + 20f, 300f, 34f, "Pictures", 22, Theme.Text, Align.Left, true);
            bool close = ui.Button(x + w - pad - 92f, y + 20f, 92f, 34f, "Close", false, true, Align.Middle, 0, 14, "close");
            MapPhoto? take = null;
            for (int n = 0; n < PhotoTexts.Length; n++)
            {
                MapPhoto kind = MapPhotos.All[n];
                var (pw, ph) = MapPhotos.SizeOf(kind);
                bool there = _photos[n];
                float ty = y + 78f + n * PhotoRow, shown = MathF.Round(PhotoTall * pw / ph), tx = x + pad + wide + 24f, tw = w - 2f * pad - wide - 24f;
                d.Fill(x + pad, ty, wide, PhotoTall, Theme.Inset, 6);
                if (there) d.Ops.Add(new DrawOp(DrawKind.Picture, x + pad + (wide - shown) / 2f, ty, shown, PhotoTall, 0xFFFFFFFF, IdOf(kind), 0, Align.Left, false));
                else
                {
                    d.Text(x + pad, ty + 38f, wide, 20f, "No picture yet:", 13, Theme.Muted, Align.Middle);
                    d.Text(x + pad, ty + 58f, wide, 20f, "a drawing is used", 13, Theme.Muted, Align.Middle);
                }
                d.Text(tx, ty + 6f, tw, 24f, PhotoTexts[n].name, 16, Theme.Text, Align.Left, true);
                d.Text(tx, ty + 32f, tw, 20f, PhotoTexts[n].does, 13, Theme.Muted);
                if (ui.Button(tx, ty + 72f, 120f, 34f, there ? "Take again" : "Take", false, true, Align.Middle, Theme.Blue, 14)) take = kind;
                if (there && ui.Button(tx + 130f, ty + 72f, 100f, 34f, "Remove", false, true, Align.Middle, Bad, 14)) RemovePhoto(kind);
            }
            if (_messageTime > 0f)
            {
                _messageTime -= MathF.Max(i.Time, 0.001f);
                d.Text(x + pad, y + h - 52f, w - 2f * pad, 24f, Ui.Cut(_message, w - 2f * pad, 14, false), 14, _messageBad ? Bad : Good);
            }
            if (take is { } wanted) StartPhoto(wanted);
            else if (close || i.Escape || i.LeftDown && !_justOpened && !ui.Over(x, y, w, h)) _dialog = Dialog.None;
            _justOpened = false;
        }

        private void RemovePhoto(MapPhoto kind)
        {
            try { MapPhotos.Remove(_maps, _savedAs, kind); PhotosChanged(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say("Removing failed: " + ex.Message, true); }
            FindPhotos();
        }

        /// <summary>The pictures are in the folder of the saved map, so a new map is saved first.</summary>
        private void StartPhoto(MapPhoto kind)
        {
            if ((_savedAs == null || _savedAs != Map.Name || !_maps.Exists(_savedAs)) && !Save()) return;
            LetGo();
            (_photo, TakesPhoto, _dialog, _tool, _selected, HoverId, _pop, _searching) = (kind, false, Dialog.None, Tool.Select, 0, 0, Pop.None, false);
            // The whole house, with all its floors and walls, like a player sees it.
            (_wallsWas, _kindWas, _floorWas, _walls) = (_walls, Eye.Kind, Floor, WallView.Full);
            WholeHouse();
            Refloored();
        }

        private void WholeHouse()
        {
            if (!Walking && Map.Rooms.Count > 0) Floor = Map.Rooms.Max(r => r.Floor);
        }

        private void PhotoFrame(DrawList d, EditorInput i, float width)
        {
            HoverId = 0;
            _time += i.Time;
            WatchPublishing();
            (Eye.ViewX, Eye.ViewY, Eye.ViewW, Eye.ViewH) = (0f, 0f, width, High);
            if (Eye.Looking) (i.X, i.Y) = (Eye.HeldX, Eye.HeldY);
            Eye.Take(i, true);
            if (i.Escape) { EndPhoto(); return; }
            if (i.View != 0 && i.View - 1 != (int)Eye.Kind) { Look((CameraKind)(i.View - 1)); WholeHouse(); Refloored(); }
            Eye.Update(i, true, true, null, null, _blocked);
            if (Walking) ClimbStairs(i.Time);

            var (pw, ph) = MapPhotos.SizeOf(PhotoKind);
            float h = MathF.Min(High - 120f, (width - 80f) * ph / pw), w = h * pw / ph, x = (width - w) / 2f, y = (High - h) / 2f;
            PhotoFov = 2f * MathF.Atan(MathF.Tan(Cameras.Fov * MathF.PI / 360f) * h / High) * 180f / MathF.PI;
            const uint dark = 0x000000B0;
            d.Fill(0f, 0f, width, y, dark);
            d.Fill(0f, y + h, width, High - y - h, dark);
            d.Fill(0f, y, x, h, dark);
            d.Fill(x + w, y, width - x - w, h, dark);
            d.Outline(x - 2f, y - 2f, w + 4f, h + 4f, 2f, Theme.White);
            d.Text(0f, High - 46f, width, 32f, "Click or Enter: take the picture   Esc: back", 16, Theme.White, Align.Middle);
            if (i.LeftDown || i.Enter) TakesPhoto = true;
        }

        /// <summary>The answer to <see cref="TakesPhoto"/>: the finished picture, or null when it didn't work.</summary>
        public bool PhotoTaken(byte[] jpg)
        {
            if (_photo is not { } kind) return false;
            bool saved = false;
            try
            {
                if (jpg != null) { MapPhotos.Save(_maps, _savedAs, kind, jpg); saved = true; PhotosChanged(); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MapFileException) { }
            EndPhoto();
            if (saved) _messageTime = 0f; else Say("The picture couldn't be made", true);
            return saved;
        }

        /// <summary>Back to the list of pictures, and to how the map was shown.</summary>
        public void EndPhoto()
        {
            if (_photo == null) return;
            (_photo, TakesPhoto, _walls) = (null, false, _wallsWas);
            if (Eye.Kind != _kindWas) Eye.Choose(Walking ? Eye.Before : _kindWas);
            Floor = _floorWas;
            Refloored();
            OpenPictures();
        }

        /// <summary>A copy of a map gets its pictures too.</summary>
        private void CopyPhotos(string from, string to)
        {
            try
            {
                foreach (MapPhoto kind in MapPhotos.All)
                    if (MapPhotos.Has(_maps, from, kind) && !MapPhotos.Has(_maps, to, kind)) MapPhotos.Save(_maps, to, kind, File.ReadAllBytes(MapPhotos.PathOf(_maps, from, kind)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MapFileException) { } // the map itself is what counts
        }
    }
}
