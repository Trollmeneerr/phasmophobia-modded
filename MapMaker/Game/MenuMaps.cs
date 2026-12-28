using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Il2CppTMPro;
using MapMaker.Data;
using MapMaker.World;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Game
{
    /// <summary>
    /// The player's own maps on the main menu board, where the daily and weekly tasks hang. A click plays one alone: its
    /// furniture of other maps is fetched first, as in the lobby, and then the singleplayer lobby opens with that map.
    /// </summary>
    internal static class MenuMaps
    {
        private const string ShowMaps = "Custom Maps", ShowTasks = "Tasks";
        private const int CardSize = 256, CoverTries = 5;
        private const float Often = 0.1f;
        // Between the big photos and the edge of the board, under the ID card and above the small buttons; measured in the game's scene.
        private const float Left = 0.006f, Right = 0.145f, Top = 0.062f, Bottom = -0.0735f, OverNews = -0.047f;
        private static Vector2 _centre, _size;

        /// <summary>What is known of one map file. It is read on another thread, when its card is first shown.</summary>
        private sealed class Info { public string Name, Key, Under = ""; public bool HasCover, Read, NoPicture; public int Tries; }
        private sealed record Found(string Under, MapImage Picture, string Problem);

        private static Transform _menu;
        private static TMP_FontAsset _font;
        private static Action<string> _setText;
        private static BoardCards _cards;
        private static Action _back; // the tasks as they were
        private static List<Info> _maps = new();
        private static readonly List<Info> Wanted = new();
        private static Info _reading;
        private static Task<Found> _work;
        private static string _marked;
        private static bool _shown, _changed, _away;
        private static float _next;

        // The map that was clicked, while its furniture comes.
        private static readonly LobbyShelf Shelf = new();
        private static MapData _opening;
        private static Action _after;
        private static int _percent;

        /// <summary>Furniture for the clicked map is still being loaded, or is on its way out. The board of the lobby waits for it.</summary>
        public static bool Fetching { get; private set; }

        /// <summary>The menu has loaded and has its buttons.</summary>
        public static void Attach(Transform menu, TMP_FontAsset font, Action<string> setText)
        {
            Remove();
            (_menu, _font, _setText, _after) = (menu, font, setText, null);
        }

        public static void Remove()
        {
            Show(false);
            _cards?.Destroy();
            (_cards, _menu, _font, _setText) = (null, null, null, null);
        }

        /// <summary>The button was clicked.</summary>
        public static void Toggle()
        {
            if (_menu == null) return;
            bool on = !_shown;
            try { Show(on); }
            catch (Exception ex) { Core.Fail("CHECK BAD the custom maps on the main menu: " + ex); Show(false); return; }
            if (on) Core.Log($"CHECK OK  {_maps.Count} custom map(s) on the main menu board");
        }

        /// <summary>Does it now, or as soon as the engine has finished with the furniture.</summary>
        public static void Leave(Action then)
        {
            Show(false);
            World.Pictures.ForgetMaps();
            if (Fetching) _after = then; else then();
        }

        /// <summary>Every frame in the main menu and lobby.</summary>
        public static void Update()
        {
            if (Fetching) Fetch();
            if (!_shown || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Often;
            if (_cards?.Root == null) { Show(false); return; }
            if (!MenuEntry.FirstPageShown) { StopOpening(); return; }
            try
            {
                if (!Application.isFocused) _away = true;
                else if (_away) Refresh();
                Read();
                if (_changed || _marked != Core.Playing?.Name) Fill();
                _cards.Update();
            }
            catch (Exception ex) { Core.Fail("CHECK BAD the custom maps on the main menu: " + ex); Show(false); }
        }

        private static void Show(bool on)
        {
            _shown = on;
            if (!on)
            {
                StopOpening();
                Wanted.Clear();
                if (_cards != null) _cards.Shown = false;
                _back?.Invoke();
                _back = null;
                if (_menu != null) _setText?.Invoke(ShowMaps);
                return;
            }
            if (_cards?.Root == null)
            {
                // The game sometimes hangs its news above the small buttons.
                float bottom = _menu.Find("Buttons/News")?.gameObject.activeInHierarchy == true ? OverNews : Bottom;
                (_centre, _size) = (new Vector2((Left + Right) / 2f, (Top + bottom) / 2f), new Vector2(Right - Left, Top - bottom));
                _cards = new BoardCards(_menu, "MapMaker maps", _centre, _size, 5, 3, _font, null);
                Transform tasks = _menu.Find("Weekly Challenges");
                if (tasks != null) _cards.Root.transform.SetSiblingIndex(tasks.GetSiblingIndex() + 1); // under what the game shows over the board
            }
            Refresh();
            _back = HideTasks();
            _cards.Shown = true;
            _setText?.Invoke(ShowTasks);
        }

        /// <summary>The maps that are in the folder now, also those the player just put there.</summary>
        private static void Refresh()
        {
            _away = false;
            TakeIn();
            _maps = EditorWorld.Maps.Names().Select(Look).ToList();
            Fill();
        }

        /// <summary>A shared map that was put in the folder of the maps instead of in "shared".</summary>
        private static void TakeIn()
        {
            try
            {
                if (!Directory.Exists(EditorWorld.Maps.Folder)) return;
                foreach (string file in Directory.GetFiles(EditorWorld.Maps.Folder, "*" + MapPack.Ending))
                {
                    Directory.CreateDirectory(EditorWorld.Share.Folder);
                    string to = Path.Combine(EditorWorld.Share.Folder, Path.GetFileName(file));
                    for (int n = 2; File.Exists(to); n++) to = Path.Combine(EditorWorld.Share.Folder, $"{Path.GetFileNameWithoutExtension(file)} ({n}){MapPack.Ending}");
                    File.Move(file, to);
                }
                var (added, problems) = EditorWorld.Share.TakeIn();
                foreach (string name in added) Core.Log($"The shared map \"{name}\" was added");
                foreach (string problem in problems) Core.Warn("A shared map can't be added: " + problem);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Core.Warn("The shared maps can't be added: " + ex.Message); }
        }

        /// <summary>Opens the folder of the maps, to put one in. The list is made again when the player comes back to the game.</summary>
        private static void OpenFolder()
        {
            Directory.CreateDirectory(EditorWorld.Maps.Folder);
            Process.Start(new ProcessStartInfo(EditorWorld.Maps.Folder) { UseShellExecute = true })?.Dispose();
            Core.Log("CHECK OK  opened the folder of the custom maps");
        }

        private static Info Look(string name)
        {
            string key = $"menu {name} {EditorWorld.Maps.ChangedAt(name).Ticks}";
            Info info = _maps.Find(i => i.Key == key) ?? new Info { Name = name, Key = key };
            (info.HasCover, info.Tries) = (MapPhotos.Has(EditorWorld.Maps, name, MapPhoto.Cover), 0);
            return info;
        }

        private static void Fill()
        {
            _changed = false;
            _marked = Core.Playing?.Name;
            var add = new BoardCards.Entry("", "Upload", "Opens the folder", null, false, OpenFolder) { Plus = true };
            _cards.Set(_maps.Select(i => new BoardCards.Entry(i.Key, i.Name, _opening != null && _opening.Name == i.Name ? $"Getting furniture, {_percent}%" : i.Under,
                () => Picture(i), i.Name == _marked, () => Play(i))).Prepend(add).ToList());
        }

        // ── Pictures and rooms ──────────────────────────────────────────────────

        /// <summary>Asked by a card as long as it has none.</summary>
        private static Texture2D Picture(Info info)
        {
            if (!info.Read) Want(info);
            if (info.HasCover)
            {
                Texture2D cover = Photos.Get(info.Name, MapPhoto.Cover);
                if (cover != null) return cover;
                if (++info.Tries < CoverTries) return null; // they come one by one
                info.HasCover = false; // it can't be read
            }
            if (World.Pictures.HasMap(info.Key)) return World.Pictures.Get(info.Key);
            if (!info.NoPicture) Want(info);
            return null;
        }

        private static void Want(Info info)
        {
            if (_reading != info && !Wanted.Contains(info)) Wanted.Add(info);
        }

        /// <summary>One map after the other, on another thread.</summary>
        private static void Read()
        {
            if (_work != null)
            {
                if (!_work.IsCompleted) return;
                Info info = _reading;
                Task<Found> work = _work;
                (_reading, _work) = (null, null);
                Found found = work.IsFaulted ? new Found("Can't be read", null, (work.Exception?.InnerException ?? work.Exception)?.Message) : work.Result;
                info.Read = true;
                if (found.Problem != null) { info.NoPicture = true; Core.Warn($"The map \"{info.Name}\" on the main menu: {found.Problem}"); }
                if (found.Picture != null)
                    try { World.Pictures.AddMap(info.Key, found.Picture); }
                    catch (Exception ex) { info.NoPicture = true; Core.Fail("A picture of a map couldn't be made: " + ex.Message); }
                if (info.Under != found.Under) (info.Under, _changed) = (found.Under, true);
            }
            if (Wanted.Count == 0) return;
            _reading = Wanted[0];
            Wanted.RemoveAt(0);
            string name = _reading.Name;
            bool draw = !_reading.HasCover && !_reading.NoPicture && !World.Pictures.HasMap(_reading.Key);
            _work = Task.Run(() => ReadMap(name, draw));
        }

        private static Found ReadMap(string name, bool draw)
        {
            MapData map = EditorWorld.Maps.Load(name);
            int rooms = Shape.Mains(map).Count(), floors = map.Rooms.Select(r => r.Floor).Distinct().Count();
            string under = rooms == 0 ? "No rooms yet" : $"{rooms} room{(rooms == 1 ? "" : "s")}, {floors} floor{(floors == 1 ? "" : "s")}";
            if (!draw) return new Found(under, null, null);
            try
            {
                MapImage picture = MapPicture.Card(map, CardSize);
                picture.Levels(); // the slow part of making a texture
                return new Found(under, picture, null);
            }
            catch (Exception ex) { return new Found(under, null, "no picture: " + ex.Message); }
        }

        // ── Playing one ─────────────────────────────────────────────────────────

        private static void Play(Info info)
        {
            if (Fetching || Lobby.Doing != null) return; // one is on its way
            MapData map;
            try { map = EditorWorld.Maps.Load(info.Name); }
            catch (Exception ex)
            {
                Core.Warn($"The map \"{info.Name}\" can't be played: {ex.Message}");
                (info.Read, info.Under, _changed) = (true, "Can't be read", true);
                return;
            }
            Core.Log($"Playing \"{map.Name}\" from the main menu");
            (_opening, _percent, Fetching, _changed) = (map, 0, true, true);
            try { Shelf.Begin(map); Fetch(); }
            catch (Exception ex) { StopOpening(); Core.Fail("CHECK BAD the furniture for the map: " + ex); }
        }

        private static void Fetch()
        {
            try
            {
                Shelf.Frame();
                if (_opening != null)
                {
                    int percent = Shelf.Step(out _);
                    if (percent == 100)
                    {
                        MapData map = _opening;
                        (_opening, _changed) = (null, true);
                        Core.SetPlaying(map);
                        Lobby.Open(); // the player presses Start
                    }
                    else if (percent != _percent) (_percent, _changed) = (percent, true);
                }
            }
            catch (Exception ex) { StopOpening(); Core.Fail("CHECK BAD the furniture for the map: " + ex); }
            if (_opening != null || !Packs.IsQuiet) return;
            Fetching = false;
            Action then = _after;
            _after = null;
            then?.Invoke();
        }

        /// <summary>The player does something else than play the clicked map.</summary>
        public static void StopOpening()
        {
            if (_opening == null) return;
            (_opening, _changed) = (null, true);
            Shelf.Stop();
        }

        // ── The tasks ───────────────────────────────────────────────────────────

        /// <summary>Invisible and not clickable, but still active, so the game's scripts go on.</summary>
        /// <returns>Brings all of it back.</returns>
        private static Action HideTasks()
        {
            Action back = null;
            foreach (string path in new[] { "Daily Challenges", "Weekly Challenges", "Shadows/UI Shadow (2)", "Shadows/UI Shadow (2).1" })
            {
                Transform part = _menu.Find(path);
                if (part == null) { Core.Warn($"\"{path}\" isn't on the main menu"); continue; }
                CanvasGroup group = part.GetComponent<CanvasGroup>();
                bool own = group == null;
                if (own) group = part.gameObject.AddComponent<CanvasGroup>();
                (float alpha, bool blocks, bool clicks) = (group.alpha, group.blocksRaycasts, group.interactable);
                (group.alpha, group.blocksRaycasts, group.interactable) = (0f, false, false);
                back += () =>
                {
                    if (group == null) return;
                    (group.alpha, group.blocksRaycasts, group.interactable) = (alpha, blocks, clicks);
                    if (own) Object.Destroy(group);
                };
                foreach (MeshRenderer pin in part.GetComponentsInChildren<MeshRenderer>(true)) Hide(pin);
            }
            // The string and the loose pins, only where they would be in front of the cards.
            Transform decor = _menu.Find("Pins and decor");
            if (decor != null)
                foreach (MeshRenderer look in decor.GetComponentsInChildren<MeshRenderer>(true))
                    if (_menu.InverseTransformPoint(look.transform.position).z < 0f && IsOverCards(look)) Hide(look);
            return back;

            void Hide(MeshRenderer look)
            {
                if (!look.enabled) return;
                look.enabled = false;
                back += () => { if (look != null) look.enabled = true; };
            }
        }

        private static bool IsOverCards(MeshRenderer look)
        {
            Bounds box = look.bounds;
            Vector3 middle = box.center, half = box.extents;
            Vector2 low = new(float.MaxValue, float.MaxValue), high = new(float.MinValue, float.MinValue);
            for (int i = 0; i < 8; i++)
            {
                Vector3 at = _menu.InverseTransformPoint(middle + new Vector3((i & 1) == 0 ? -half.x : half.x, (i & 2) == 0 ? -half.y : half.y, (i & 4) == 0 ? -half.z : half.z));
                low = new Vector2(Mathf.Min(low.x, at.x), Mathf.Min(low.y, at.y));
                high = new Vector2(Mathf.Max(high.x, at.x), Mathf.Max(high.y, at.y));
            }
            Vector2 from = _centre - _size / 2f, to = _centre + _size / 2f;
            return low.x < to.x && high.x > from.x && low.y < to.y && high.y > from.y;
        }
    }
}
