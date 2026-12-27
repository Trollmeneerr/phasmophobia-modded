using System;
using System.IO;
using System.Threading.Tasks;
using MapMaker.Data;

namespace MapMaker.Editor
{
    /// <summary>
    /// The map as it will be on the truck's screen: big, or small in a corner while building. It is drawn on another
    /// thread, a moment after a change.
    /// </summary>
    public sealed partial class EditorSession
    {
        /// <summary>The name of <see cref="TruckMap"/> as a picture on the screen.</summary>
        public const string TruckMapId = "truck map";
        private const float CornerW = 464f, CornerH = 261f, CornerBar = 34f, AfterChange = 0.5f;

        /// <summary>The newest picture that is ready; null while nothing shows it.</summary>
        public MapImage TruckMap { get; private set; }

        private bool _corner;
        private int _planFloor, _planFollows;
        private int[] _planFloors = { 0 };
        private (MapData map, int floor, int wide) _planWanted, _planMade;
        private float _planWait;
        private Task<MapImage> _planTask;
        private Task<string> _planSaving;
        private string _planTold = "";
        private bool _planFailed;

        private void ShowTruckMap() { StopTyping(); Cancel(); (_dialog, _planTold) = (Dialog.TruckMap, ""); }

        /// <summary>The top right of the 3D picture.</summary>
        private (float x, float y, float w, float h) CornerAt() => (ViewX + ViewWide - CornerW - 12f, Top + Bar + 12f, CornerW, CornerBar + CornerH);

        /// <summary>The mouse is there, and not on the house behind it.</summary>
        private bool OverCorner(EditorInput i)
        {
            if (!_corner || Walking) return false;
            var (x, y, w, h) = CornerAt();
            return i.X >= x && i.X < x + w && i.Y >= y && i.Y < y + h;
        }

        private void Corner(DrawList d, Ui ui, EditorInput i)
        {
            var (x, y, w, h) = CornerAt();
            if (_dialog == Dialog.TruckMap) return;
            if (!_corner) { TruckMap = null; return; }
            Redraw(i.Time, 840);
            d.Box(x, y, w, h, Theme.Surface, Theme.Edge);
            FloorTabs(ui, x + 4f, y + 4f, 26f, 13);
            if (ui.Button(x + CornerW - 128f, y + 4f, 60f, 26f, "Bigger", false, true, Align.Middle, 0, 13)) ShowTruckMap();
            if (ui.Button(x + CornerW - 64f, y + 4f, 60f, 26f, "Hide", false, true, Align.Middle, 0, 13)) _corner = false;
            Plan(d, ui, i, x + 1f, y + CornerBar, CornerW - 2f, CornerH - 1f);
        }

        private void TruckMapDialog(DrawList d, Ui ui, EditorInput i, float width)
        {
            Redraw(i.Time, MapPicture.Width);
            d.Fill(0f, 0f, width, High, 0x000000B0);
            float w = MathF.Min(MathF.Min(width - 80f, 1640f), (High - 164f) * 16f / 9f + 40f), pw = w - 40f, ph = pw * 9f / 16f, h = ph + 124f, x = (width - w) / 2f, y = (High - h) / 2f;
            d.Box(x, y, w, h, Theme.Surface, Theme.Edge, 12);
            d.Icon(x + 20f, y + 20f, 22f, "map", Theme.BlueText);
            d.Text(x + 52f, y + 14f, 190f, 34f, "Map in the truck", 20, Theme.Text, Align.Left, true);
            FloorTabs(ui, x + 250f, y + 14f, 34f, 16);
            if (ui.Button(x + w - 386f, y + 14f, 138f, 34f, "Save as PNG", false, _planSaving == null && Map.Rooms.Count > 0, Align.Middle, 0, 14, "download")) SavePictures();
            if (ui.Button(x + w - 242f, y + 14f, 128f, 34f, "Keep in view", false, true, Align.Middle, 0, 14, "eye")) (_corner, _dialog) = (true, Dialog.None);
            if (ui.Button(x + w - 108f, y + 14f, 88f, 34f, "Back", false, true, Align.Middle, 0, 14, "close") || i.Escape) _dialog = Dialog.None;
            Plan(d, ui, i, x + 20f, y + 62f, pw, ph);
            if (_planSaving is { IsCompleted: true }) { _planTold = _planSaving.IsCompletedSuccessfully ? _planSaving.Result : "That didn't work: " + _planSaving.Exception?.InnerException?.Message; _planSaving = null; }
            string text = _planSaving != null ? "Saving..." : _planTold != "" ? _planTold : "This is what everybody sees on the screen in the truck. Click a place to go there.";
            d.Text(x + 20f, y + 70f + ph, pw, 40f, Ui.Cut(text, pw, 16, false), 16, _planTold != "" ? Theme.Text : Theme.Muted);
        }

        private void FloorTabs(Ui ui, float x, float y, float h, int size)
        {
            if (_planFloors.Length < 2) return;
            foreach (int floor in _planFloors)
            {
                string name = floor < 0 ? "Basement" : floor == 0 ? "Ground" : floor == 1 ? "1st" : "2nd";
                float w = Ui.Wide(name, size, true) + 18f;
                if (ui.Button(x, y, w, h, name, floor == _planFloor, true, Align.Middle, 0, size)) _planFloor = floor;
                x += w + 4f;
            }
        }

        /// <summary>The picture; a click on it brings the camera there.</summary>
        private void Plan(DrawList d, Ui ui, EditorInput i, float x, float y, float w, float h)
        {
            d.Fill(x, y, w, h, Theme.Page);
            if (TruckMap is not { } image) { d.Text(x, y, w, h, _planFailed ? "The map couldn't be drawn" : "Drawing...", 16, Theme.Muted, Align.Middle); return; }
            d.Ops.Add(new DrawOp(DrawKind.Picture, x, y, w, h, 0xFFFFFFFF, TruckMapId, 0, Align.Left, false));
            if (!ui.LeftDownOver(x, y, w, h)) return;
            var (toX, toZ) = image.View.World((i.X - x) / w * image.Width, (i.Y - y) / h * image.Height);
            GoTo(_planFloor);
            Eye.Show(toX, toZ, 9f);
            if (_dialog == Dialog.TruckMap) _dialog = Dialog.None;
        }

        /// <summary>Starts a new picture when the map, the floor or the size is another one, never two at a time.</summary>
        private void Redraw(float time, int wide)
        {
            if (_planTask is { IsCompleted: true } done)
            {
                _planTask = null;
                if (done.IsCompletedSuccessfully) TruckMap = done.Result;
                else (_planFailed, _planTold) = (true, "The map couldn't be drawn: " + done.Exception?.InnerException?.Message);
            }
            if (_planFollows != Floor) _planFollows = _planFloor = Floor; // the player went to another floor
            // "_last" is another object after every finished change, and is never changed itself.
            if (_planWanted.map != _last)
            {
                _planFloors = MapPicture.Floors(_last);
                if (Array.IndexOf(_planFloors, _planFloor) < 0) _planFloor = 0;
                _planWait = TruckMap == null ? 0f : AfterChange;
            }
            _planWanted = (_last, _planFloor, wide);
            _planWait -= time;
            if (_planTask != null || _planWait > 0f || _planWanted == _planMade && (TruckMap != null || _planFailed)) return;
            (_planMade, _planFailed) = (_planWanted, false);
            _planTask = Drawn(_last, _planFloor, wide);
        }

        private static Task<MapImage> Drawn(MapData map, int floor, int wide) => Task.Run(() =>
        {
            MapImage image = MapPicture.Draw(map, floor, MapPicture.ViewOf(map, wide, wide * MapPicture.Height / MapPicture.Width));
            image.Levels();
            return image;
        });

        /// <summary>Every floor as a file, in the folder "pictures" beside the maps.</summary>
        private void SavePictures()
        {
            MapData map = _last;
            string folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_maps.Folder)), "pictures");
            _planSaving = Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                int[] floors = MapPicture.Floors(map);
                foreach (int floor in floors)
                {
                    string end = floors.Length == 1 ? "" : floor < 0 ? ", basement" : floor == 0 ? ", ground floor" : $", floor {floor}";
                    File.WriteAllBytes(Path.Combine(folder, MapStore.FileName(map.Name) + end + ".png"), MapPicture.Draw(map, floor).Png());
                }
                return $"Saved {(floors.Length == 1 ? "it" : floors.Length + " floors")} in {folder}";
            });
        }
    }
}
