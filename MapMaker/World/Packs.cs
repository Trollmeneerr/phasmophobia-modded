using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MapMaker.Build;
using MapMaker.Data;
using MapMaker.Editor;
using MapMaker.Game;
using MelonLoader.Utils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MapMaker.World
{
    /// <summary>
    /// The furniture of the game's other maps. While the editor is open, a map that something is needed from is loaded next
    /// to it, asleep, one at a time and in the background. The things are copied to a shelf that stays until the game is
    /// closed, so that a match has them without loading anything. Copies on the shelf never wake up. The maps used last stay
    /// asleep in memory as long as the PC has plenty, so that going back and forth between two maps doesn't load them again.
    /// That is the old way, for when <see cref="SmallPacks"/>, that opens only the furniture, doesn't work for a map.
    /// </summary>
    internal static class Packs
    {
        private enum Step { Idle, Small, Loading, Unloading, LettingGo, Cleaning }
        private const float TooLong = 90f;
        private const int WorkPerFrame = 6; // milliseconds, so that the editor doesn't stutter
        private const int SearchPerFrame = 12; // milliseconds for reading a new map's names: longer, as the player waits for it
        private const int BehindPage = 40; // milliseconds for both behind the game's loading page, where nothing moves
        private const int MostAsleep = 3;
        private const float KeepFor = 180f; // seconds on the shelf for what isn't in the map: it may be on the mouse, or come back with undo
        private const long Spare = 4L << 30; // of the PC's memory; a map takes 0.3 to 0.9 GB, and a match needs some too
        private const long Room = 2L << 30; // enough for a second map for a moment: what the player waits for comes first, cleaning up after it
        private const long Tight = 3L << 29; // with less than 1.5 GB also the last map goes, when nothing of it was needed for a while
        private const float Calm = 3f, Unused = 30f; // seconds after something was last copied

        private sealed class SleepingMap { public string Name; public Originals Things; public GameObject[] Roots; public Dictionary<string, Material> Materials; public HashSet<string> Has; /* only these: a small file; null: the whole map */ }

        private static readonly Dictionary<string, GameObject> Shelf = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, float> Used = new(StringComparer.Ordinal); // when each was last asked for
        private static readonly HashSet<string> Missing = new(StringComparer.Ordinal);
        private static readonly List<Asset> Queue = new();
        private static readonly List<string> NotFound = new(), Moved = new();
        private static Transform _shelf;
        private static readonly List<SleepingMap> Asleep = new(); // the one used last at the end
        private static SleepingMap _from; // the things are copied from this one now
        private static Step _step;
        private static string _busyWith; // being loaded
        private static Originals _originals; // of that one
        private static GameObject[] _roots; // and of that one
        private static AsyncOperation _work;
        private static bool _seen, _report, _stuck;
        private static float _since, _took, _usedAt, _lookAt;
        private static int _found, _loose, _looks, _searches;
        private static long _longest, _sleepTook; // milliseconds, for the log

        /// <summary>Goes up when something came or turned out to be missing.</summary>
        public static int Arrived { get; private set; }
        /// <summary>The engine is busy with a map; better not to leave the editor now.</summary>
        public static bool Busy => _step != Step.Idle && !_stuck;
        /// <summary>For the log.</summary>
        public static string Doing => _step == Step.Idle ? _from != null && Queue.Count > 0 ? "copying" : "no map busy" : _step.ToString();
        /// <summary>In the lobby: no level stays asleep next to the menu longer than its furniture is needed.</summary>
        public static bool Lone { get; set; }
        /// <summary>It is the level that is being loaded, and it hasn't been put to sleep yet.</summary>
        public static bool IsWakingUp(string scene) => _busyWith != null && !_seen && scene == _busyWith;
        /// <summary>Nothing is loaded, wanted or asleep.</summary>
        public static bool IsQuiet => _stuck || _step == Step.Idle && Queue.Count == 0 && Asleep.Count == 0 && _from?.Has == null;
        /// <summary>What all players of a match agreed not to use, because somebody hasn't got it. Only while that match is built.</summary>
        public static HashSet<string> LeftOut { get; } = new(StringComparer.Ordinal);
        /// <summary>For the player; empty when there is nothing to wait for.</summary>
        public static string Status => _stuck || _step is not (Step.Loading or Step.Small) && Queue.Count == 0 ? ""
            : $"Getting furniture from {Nice(_step is Step.Loading or Step.Small ? _busyWith : Queue.Count > 0 ? Queue[^1].Pack : _from?.Name)}...";

        /// <returns>The copy on the shelf; null when it isn't there (yet).</returns>
        public static GameObject Get(Asset asset)
        {
            if (!Shelf.TryGetValue(asset.Id, out GameObject piece) || piece == null || LeftOut.Contains(asset.Id)) return null;
            Used[asset.Id] = Time.realtimeSinceStartup;
            return piece;
        }

        /// <returns>The wall, floor or ceiling of another map; null when it isn't there (yet).</returns>
        public static Material Get(LookData look) => Get(look.Asset)?.GetComponent<MeshRenderer>().sharedMaterial;

        /// <summary>It is there, or it will never come.</summary>
        public static bool Settled(Asset asset) => Missing.Contains(asset.Id) || Get(asset) != null;

        /// <param name="first">The player just took or chose it: it goes before what was already waiting.</param>
        public static void Want(Asset asset, bool first = false)
        {
            if (asset == null || asset.Pack == "" || Settled(asset)) return;
            if (first) Queue.Remove(asset); // the last one is loaded first
            else if (Queue.Contains(asset)) return;
            if (_stuck || Crashes.IsBad(asset.Pack)) { Missing.Add(asset.Id); Arrived++; return; }
            Queue.Add(asset);
        }

        /// <returns>True when all furniture of the map that can come has come; otherwise it is asked for.</returns>
        public static bool Ready(MapData map)
        {
            bool ready = true;
            foreach (Asset asset in Needed(map))
            {
                if (asset is not { Pack: not "" } || Settled(asset)) continue;
                Want(asset);
                ready &= Settled(asset);
            }
            return ready;
        }

        /// <returns>How many kinds of things the map takes from other maps, how many of those are settled, and which will never come.</returns>
        public static (int all, int settled, List<string> missing) CountOf(MapData map)
        {
            var assets = Needed(map).Where(a => a is { Pack: not "" }).Distinct().ToList();
            return (assets.Count, assets.Count(Settled), assets.Where(a => Get(a) == null).Select(a => a.Id).ToList());
        }

        /// <summary>Nobody waits for it any more. What is being loaded still has to finish.</summary>
        public static void Unwant() => Queue.Clear();

        /// <summary>All that the map shows and a match with it takes, also what is in the game's own level; some may be null.</summary>
        private static IEnumerable<Asset> Needed(MapData map) =>
            map.Items.Select(i => i.Asset).Concat(map.Items.Select(i => Works.LenderOf(i.Asset)?.Asset)).Concat(map.Items.SelectMany(i => Leaves.LendersOf(i.Asset))).Concat(map.Items.Select(i => Works.TapeFor(i.Asset))).Concat(map.Rooms.Where(r => !r.OwnLight).Select(r => r.LampStyle)).Distinct().Select(Catalog.Get)
                .Concat(map.WallParts.Where(p => p.Kind == WallKind.Door).Select(p => Doors.Get(p.Style)).Distinct())
                .Concat(map.WallParts.Where(p => p.Kind == WallKind.Window).Select(p => Windows.Get(p.Style).Asset).Distinct())
                .Concat(map.WallParts.Where(p => p.Kind == WallKind.Switch).Select(p => SwitchStyles.Get(p.Style)?.Asset).Distinct())
                .Concat(map.WallParts.Select(p => BreakerStyles.Of(p)?.Asset).Distinct()).Concat(map.WallParts.Select(p => Curtains.Get(p.Curtain)?.Asset).Distinct()).Concat(Looks.FromElsewhere(map).Select(l => l.Asset)).Concat(Surroundings.AssetsOf(map));

        /// <summary>Takes away what was only tried: every piece keeps its pictures in memory. It is loaded again when it is wanted again.</summary>
        /// <returns>How many.</returns>
        private static int ClearShelf(MapData map)
        {
            var needed = Needed(map).Where(a => a != null).Select(a => a.Id).ToHashSet();
            float now = Time.realtimeSinceStartup;
            var old = Shelf.Keys.Where(id => !needed.Contains(id) && now - Used.GetValueOrDefault(id) > KeepFor).ToList();
            foreach (string id in old)
            {
                if (Shelf[id] != null) Object.Destroy(Shelf[id]);
                Shelf.Remove(id);
                Used.Remove(id);
            }
            if (old.Count > 0) Core.Log($"Other maps: {old.Count} piece(s) that the map doesn't use are gone from memory, {Shelf.Count} stay");
            return old.Count;
        }

        // ── Loading ─────────────────────────────────────────────────────────────

        /// <summary>One small step; every frame while the editor is open.</summary>
        /// <param name="leaving">Finish what is going on, but don't start anything.</param>
        /// <param name="map">What is being built: its furniture stays.</param>
        public static void Update(bool leaving, MapData map)
        {
            Leftovers.Update(leaving);
            if (_stuck) return;
            try { Advance(leaving, map); }
            catch (Exception ex) { Fail(ex.Message); }
        }

        private static void Advance(bool leaving, MapData map)
        {
            float busy = Time.realtimeSinceStartup - _since;
            switch (_step)
            {
                case Step.Idle:
                    if (_report && !Queue.Exists(a => Takes(_from, a))) Report();
                    if (_from?.Has != null && !_report && !Queue.Exists(a => Takes(_from, a))) { SmallPacks.Close(); _from = null; }
                    if (Queue.Count == 0 && Asleep.Count == 0 && !leaving && !Lone && IsTight() && ClearShelf(map) > 0)
                    {
                        Leftovers.Before("furniture that was only tried");
                        Leftovers.LetGo();
                        Begin(Step.LettingGo, null);
                        return;
                    }
                    if (Queue.Count == 0 && Asleep.Count > 0 && (Lone || !leaving && TooMany())) _from = null;
                    else if (leaving || Queue.Count == 0) return;
                    if (Queue.Count > 0 && (_from == null || !Queue.Exists(a => Takes(_from, a)))) Use(Asleep.Find(m => Queue.Exists(a => Takes(m, a))));
                    if (_from != null) { FillShelf(); return; }
                    if (Queue.Count > 0 && CanBeSmall(Queue[^1].Pack)) { OpenSmall(Queue[^1].Pack); return; }
                    if (Queue.Count > 0 && (Asleep.Count == 0 || MayLoadFirst())) { Load(Queue[^1].Pack); return; } // the newest wish first: that is what the player holds
                    string old = LetGoOfOldest();
                    ClearShelf(map);
                    ErrorWatch.OtherMap = true;
                    Leftovers.Before(old);
                    Begin(Step.Unloading, SceneManager.UnloadSceneAsync(old));
                    return;
                case Step.Small:
                    try
                    {
                        if (SmallPacks.Look() is not { } tops) return;
                        Use(new SleepingMap { Name = _busyWith, Roots = tops, Has = SmallPacks.Got.Keys.ToHashSet(StringComparer.Ordinal), Things = new Originals(tops, Queue.Where(a => a.Pack == _busyWith && a.Look == null)) });
                    }
                    catch (Exception ex) { NotSmall(_busyWith, ex.Message); return; }
                    foreach (Asset absent in Queue.Where(a => a.Pack == _busyWith && !_from.Has.Contains(a.Id) && SmallPacks.Asked(a.Id)).ToList()) { Queue.Remove(absent); Missing.Add(absent.Id); NotFound.Add(absent.Id); Arrived++; }
                    (_busyWith, _step, _took) = (null, Step.Idle, busy);
                    return;
                case Step.Loading:
                    if (busy > TooLong) { GiveUp(); return; }
                    if (!_work.isDone) return;
                    if (!_seen) SceneLoaded(_busyWith); // nobody told us; late, but it has to sleep
                    Asleep.Add(new SleepingMap { Name = _busyWith, Things = _originals, Roots = _roots });
                    Use(Asleep[^1]);
                    (_busyWith, _originals, _roots, _step, _took) = (null, null, null, Step.Idle, busy);
                    return;
                case Step.Unloading:
                    if (busy > TooLong) { GiveUp(); return; }
                    if (_work != null && !_work.isDone) return;
                    // What the game and the mods still know of the old map's objects keeps their textures in memory.
                    Leftovers.LetGo();
                    Begin(Step.LettingGo, null);
                    return;
                case Step.LettingGo:
                    if (Leftovers.AreGone || busy > 3f) Begin(Step.Cleaning, Resources.UnloadUnusedAssets());
                    return;
                case Step.Cleaning:
                    if (busy > TooLong) { GiveUp(); return; }
                    if (_work != null && !_work.isDone) return;
                    _step = Step.Idle;
                    ErrorWatch.OtherMap = false;
                    if (!Lone) Leftovers.Count(Asleep.Count, Shelf.Count);
                    return;
            }
        }

        private static bool Takes(SleepingMap map, Asset asset) => asset.Pack == map.Name && (map.Has == null || map.Has.Contains(asset.Id));

        // ── Only the furniture ──────────────────────────────────────────────────

        /// <summary>When the game closed while it was busy with this map, the old way gets its turn.</summary>
        private static bool CanBeSmall(string pack)
        {
            if (SmallPacks.Can(pack) && Crashes.Before(pack)) SmallPacks.Not(pack, "the game closed while it was opened");
            return SmallPacks.Can(pack);
        }

        private static void OpenSmall(string pack)
        {
            _busyWith = pack;
            Begin(Step.Small, null);
            try
            {
                // The files for the other maps can be written in the meantime.
                foreach (var other in Queue.GroupBy(a => a.Pack).ToList()) if (other.Key != pack && CanBeSmall(other.Key)) SmallPacks.Prepare(other.Key, other);
                Crashes.Start(pack);
                SmallPacks.Begin(pack, Queue.Where(a => a.Pack == pack));
            }
            catch (Exception ex) { NotSmall(pack, ex.Message); }
        }

        private static void NotSmall(string pack, string why)
        {
            SmallPacks.Not(pack, why);
            SmallPacks.Close();
            Crashes.End(pack);
            (_busyWith, _step) = (null, Step.Idle); // what is wanted is still in the queue
        }

        /// <summary>Little memory is left, and nothing was needed for a while.</summary>
        private static bool IsTight()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _lookAt || now < _usedAt + Unused || Mouse.current?.leftButton.isPressed == true) return false;
            _lookAt = now + 10f;
            return MemoryFree() is > 0 and < Tight;
        }

        /// <summary>Nothing of it may still be in a variable while the mods' memory is cleaned, so this is a method of its own.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string LetGoOfOldest()
        {
            SleepingMap old = Asleep[0];
            Asleep.RemoveAt(0);
            (old.Things, old.Roots, old.Materials) = (null, null, null);
            return old.Name;
        }

        /// <summary>Before another one is unloaded. That comes when the player has what they wanted: see <see cref="TooMany"/>.</summary>
        private static bool MayLoadFirst()
        {
            if (Lone) return false;
            long free = MemoryFree();
            return Asleep.Count <= MostAsleep && free > Spare || Asleep.Count == 1 && free > Room;
        }

        /// <summary>Nothing is wanted now, and more maps are asleep than the PC has room for. Cleaning up stops the picture for a moment, so not while something is dragged.</summary>
        private static bool TooMany()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _lookAt || now < _usedAt + Calm || Mouse.current?.leftButton.isPressed == true) return false;
            _lookAt = now + 1f;
            long free = MemoryFree();
            return Asleep.Count > MostAsleep || Asleep.Count > 1 && free < Spare || now > _usedAt + Unused && free is > 0 and < Tight;
        }

        private static void Use(SleepingMap map)
        {
            _usedAt = Time.realtimeSinceStartup;
            (_from, _found, _loose, _looks, _took, _searches, _longest) = (map, 0, 0, 0, 0f, 0, 0);
            if (map != null && Asleep.Remove(map)) Asleep.Add(map);
        }

        private static void Begin(Step step, AsyncOperation work) => (_step, _work, _since) = (step, work, Time.realtimeSinceStartup);

        private static void Load(string pack)
        {
            (_busyWith, _originals, _roots, _seen) = (pack, null, null, false);
            Core.Log($"Other maps: loading {pack} for {Queue.Count(a => a.Pack == pack)} piece(s); {EditorWorld.Memory()}");
            Crashes.Start(pack);
            ErrorWatch.OtherMap = true;
            Begin(Step.Loading, SceneManager.LoadSceneAsync(pack, LoadSceneMode.Additive));
            if (_work == null) Fail("the game doesn't have it");
        }

        /// <summary>Right after the other map's Awake and before its Start, which would begin a match in it.</summary>
        /// <returns>True when it was the map that is being loaded.</returns>
        public static bool SceneLoaded(string name)
        {
            if (_busyWith == null || name != _busyWith) return false;
            var watch = Stopwatch.StartNew();
            Scene scene = SceneManager.GetSceneByName(name);
            GameObject[] roots = scene.GetRootGameObjects();
            int failed = 0;
            foreach (GameObject root in roots)
                try { root.SetActive(false); }
                catch (Exception) { failed++; } // the others must go to sleep all the same
            _seen = true;
            _roots = roots;
            try
            {
                Sleep.FreeIds(scene);
                _originals = new Originals(roots, Catalog.All.Concat(Surroundings.Assets).Concat(Doors.Assets).Concat(Windows.Assets).Concat(SwitchStyles.Assets).Concat(BreakerStyles.Assets).Where(a => a.Pack == name), true); // this picture is long enough already
            }
            catch (Exception ex) { Core.Fail($"CHECK BAD {name}: {ex}"); }
            if (failed > 0) Core.Fail($"CHECK BAD {name}: {failed} part(s) couldn't be put to sleep");
            EditorWorld.OwnAir();
            _sleepTook = watch.ElapsedMilliseconds;
            return true;
        }

        private static void FillShelf()
        {
            _report = true;
            _usedAt = Time.realtimeSinceStartup;
            var watch = Stopwatch.StartNew();
            do
            {
                Asset asset = Queue.FindLast(a => Takes(_from, a));
                if (asset == null) break;
                if (asset.Look == null && _from.Things?.Search(watch, Lone ? BehindPage : SearchPerFrame) == false) { _searches++; break; }
                Queue.Remove(asset);
                Keep(asset);
            } while (watch.ElapsedMilliseconds < (Lone ? BehindPage : WorkPerFrame));
            _longest = Math.Max(_longest, watch.ElapsedMilliseconds);
        }

        private static void Keep(Asset asset)
        {
            GameObject copy = null;
            try
            {
                if (_shelf == null)
                {
                    var shelf = new GameObject("MapMaker Furniture");
                    shelf.SetActive(false); // nothing on it ever wakes up
                    Object.DontDestroyOnLoad(shelf);
                    _shelf = shelf.transform;
                }
                if (asset.Look != null)
                {
                    if (!Materials(_from).TryGetValue(asset.Look.Material, out Material material)) throw new InvalidOperationException("not found");
                    // Something has to use it, or the engine throws it away with its map.
                    copy = new GameObject(asset.Id);
                    copy.transform.SetParent(_shelf, false);
                    copy.AddComponent<MeshRenderer>().sharedMaterial = material;
                    Shelf[asset.Id] = copy;
                    Used[asset.Id] = Time.realtimeSinceStartup;
                    _looks++;
                    Arrived++;
                    return;
                }
                float away = 0f;
                Transform original = _from.Things?.Find(asset, out away);
                if (original == null) throw new InvalidOperationException("not found");
                copy = Object.Instantiate((Object)original.gameObject, _shelf, true).Cast<GameObject>();
                copy.name = asset.Id;
                if (_from.Has != null && SmallPacks.IsBare(copy, asset))
                {
                    Object.Destroy(copy);
                    _from.Has.Remove(asset.Id);
                    SmallPacks.Not(_from.Name, $"a part of \"{asset.Id}\" has no shape or material");
                    Queue.Insert(0, asset); // again, out of the whole map
                    return;
                }
                if (Pieces.Prepare(copy, asset)) _loose++;
                Shelf[asset.Id] = copy;
                Used[asset.Id] = Time.realtimeSinceStartup;
                _found++;
                if (asset.Place != null && away > PieceSearch.Near) Moved.Add($"{asset.Id} ({away:0.0} m)");
            }
            catch (Exception ex)
            {
                if (copy != null) Object.Destroy(copy);
                Missing.Add(asset.Id);
                NotFound.Add(ex.Message == "not found" ? asset.Id : $"{asset.Id} ({ex.Message})");
            }
            Arrived++;
        }

        /// <summary>By name, those that are wanted; looked for once per map.</summary>
        private static Dictionary<string, Material> Materials(SleepingMap map)
        {
            if (map.Materials != null) return map.Materials;
            map.Materials = new Dictionary<string, Material>(StringComparer.Ordinal);
            var wanted = Looks.All.Where(l => l.Pack == map.Name).Select(l => l.Material).ToHashSet();
            var known = new HashSet<IntPtr>(); // thousands of things share a few hundred materials
            foreach (GameObject root in map.Roots)
            {
                if (root == null) continue;
                foreach (MeshRenderer look in root.GetComponentsInChildren<MeshRenderer>(true))
                    foreach (Material material in look.sharedMaterials)
                        if (material != null && known.Add(material.Pointer) && material.name is var name && wanted.Contains(name)) map.Materials.TryAdd(name, material);
            }
            return map.Materials;
        }

        private static void Report()
        {
            _report = false;
            ErrorWatch.OtherMap = false;
            Crashes.End(_from.Name);
            string text = $"{_from.Name}: {(_from.Has != null ? $"only its furniture, {SmallPacks.Times}, there after {_took:0.00} s" : _took > 0f ? $"loaded in {_took:0.0} s, put to sleep in {_sleepTook} ms, names read in {_searches + 1} pictures" : "was still asleep")}, {_found} piece(s) copied, {_loose} of them can be picked up, {_looks} wall(s) and floor(s), at most {_longest} ms of copying per picture; {Asleep.Count} map(s) asleep, {EditorWorld.Memory()}, {MemoryFree() >> 20} MB free";
            (_found, _loose, _looks, _took, _searches, _longest) = (0, 0, 0, 0f, 0, 0);
            if (Moved.Count > 0) text += $"; not at their place: {Some(Moved)}";
            if (NotFound.Count == 0) Core.Log("CHECK OK  other map " + text);
            else
            {
                Core.Fail($"CHECK BAD other map {text}; missing {NotFound.Count}: {Some(NotFound)}");
                Tell($"{NotFound.Count} thing(s) of {Nice(_from.Name)} couldn't be found. They stay boxes and are left out when you play.");
            }
            NotFound.Clear();
            Moved.Clear();
        }

        // ── When it goes wrong ──────────────────────────────────────────────────

        /// <summary>Nothing of this map will come; the others can still.</summary>
        private static void Fail(string why)
        {
            string pack = _busyWith ?? _from?.Name;
            Core.Fail($"CHECK BAD other map {pack}: {why}");
            Crashes.End(pack);
            ErrorWatch.OtherMap = false;
            Drop(a => a.Pack == pack || pack == null);
            if (_from?.Has != null) SmallPacks.Close();
            (_busyWith, _from, _step, _work, _report) = (null, null, Step.Idle, null, false);
            Tell($"The furniture of {Nice(pack)} can't be shown.");
        }

        /// <summary>The engine doesn't finish. Nothing more is loaded until the editor is opened again.</summary>
        private static void GiveUp()
        {
            Core.Fail($"CHECK BAD other map {_busyWith ?? "that is being removed"}: still busy with {_step} after {TooLong:0} s; no more furniture of other maps until the editor is opened again");
            _stuck = true;
            ErrorWatch.OtherMap = false;
            Drop(_ => true);
            Tell("The game doesn't finish loading furniture of another map. Close the editor and open it again to get the rest.");
        }

        private static void Drop(Predicate<Asset> which)
        {
            foreach (Asset asset in Queue.Where(a => which(a))) Missing.Add(asset.Id);
            Queue.RemoveAll(which);
            Arrived++;
        }

        /// <summary>The editor opens or closes: all other maps are gone from memory, what is on the shelf stays.</summary>
        public static void Reset()
        {
            if (_busyWith != null) Crashes.End(_busyWith);
            if (_from != null) Crashes.End(_from.Name);
            SmallPacks.Forget();
            Leftovers.StopCounting();
            Queue.Clear();
            Asleep.Clear();
            Missing.Clear();
            NotFound.Clear();
            Moved.Clear();
            ErrorWatch.OtherMap = Lone = false;
            (_step, _from, _busyWith, _originals, _roots, _work, _seen, _report, _stuck) = (Step.Idle, null, null, null, null, null, false, false, false);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatus { public uint Length, Load; public ulong Total, Free, TotalPage, FreePage, TotalVirtual, FreeVirtual, FreeExtended; }
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        /// <returns>What the whole PC has left, in bytes; 0 when Windows doesn't say.</returns>
        private static long MemoryFree()
        {
            var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
            return GlobalMemoryStatusEx(ref status) ? (long)status.Free : 0L;
        }

        /// <summary>For the player; not over the game's loading page, where the log is enough.</summary>
        private static void Tell(string text) { if (!Lone) EditorWindow.Tell(text); }
        private static string Nice(string pack) => (pack ?? "the game").Replace('_', ' ');
        public static string Some(List<string> names) => string.Join(", ", names.Take(12)) + (names.Count > 12 ? ", ..." : "");

        /// <summary>
        /// Remembers on disk which map was being loaded. When the game closed twice during the same one, it is left out:
        /// a missing chair is better than an editor that can't be used.
        /// </summary>
        private static class Crashes
        {
            private static readonly string Place = Path.Combine(MelonEnvironment.UserDataDirectory, "MapMaker", "othermaps.txt");
            private static readonly HashSet<string> Told = new();
            private static readonly HashSet<string> Bad = new();
            private static Dictionary<string, int> _times;

            private static Dictionary<string, int> Times
            {
                get
                {
                    if (_times != null) return _times;
                    _times = new Dictionary<string, int>();
                    try
                    {
                        if (File.Exists(Place) && File.ReadAllLines(Place) is { Length: > 1 } lines && lines[0] == Core.Version) // a new version may do better
                            foreach (string line in lines.Skip(1))
                                if (line.Split(' ') is { Length: 2 } parts && int.TryParse(parts[1], out int times))
                                {
                                    _times[parts[0]] = times;
                                    if (times >= 2) Bad.Add(parts[0]);
                                }
                    }
                    catch (Exception ex) { Core.Fail("Which maps went wrong before can't be read: " + ex.Message); }
                    return _times;
                }
            }

            public static bool IsBad(string pack)
            {
                _ = Times;
                if (!Bad.Contains(pack)) return false;
                if (Told.Add(pack))
                {
                    Core.Fail($"CHECK BAD other map {pack}: left out, the game closed twice while loading it. Remove {Place} to try again.");
                    Tell($"The furniture of {Nice(pack)} is left out: the game closed twice while loading it.");
                }
                return true;
            }

            /// <summary>The game closed while it was busy with it.</summary>
            public static bool Before(string pack) => Times.ContainsKey(pack);
            public static void Start(string pack) { Times[pack] = Times.GetValueOrDefault(pack) + 1; Write(); }
            public static void End(string pack) { if (pack != null && Times.Remove(pack)) Write(); }

            private static void Write()
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Place));
                    File.WriteAllLines(Place, Times.Select(t => $"{t.Key} {t.Value}").Prepend(Core.Version));
                }
                catch (Exception ex) { Core.Fail("Which map is being loaded can't be written down: " + ex.Message); }
            }
        }
    }
}
