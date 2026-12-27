using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MapMaker.Data;
using MelonLoader.Utils;
using UnityEngine;
using UnityEngine.Bindings;
using Object = UnityEngine.Object;

namespace MapMaker.World
{
    /// <summary>
    /// Opens furniture of another map without opening that map. <see cref="PackWriter"/> writes the wanted pieces to a small
    /// file, next to the game's own thread, and the engine opens that. Nothing in it wakes up, and no mod hears of a map.
    /// When it doesn't work for a map, <see cref="Packs"/> opens the whole map, as it did before. Tools/HOW-PACKS.md
    /// </summary>
    internal static unsafe class SmallPacks
    {
        private enum Step { Idle, Making, Opening, Taking, Open }
        private const float TooLong = 30f;

        private sealed class Made { public string Path; public HashSet<string> Asked; public List<PackWriter.Got> Got; public long Took; }
        /// <summary>As the engine wants a text: where, and how many letters.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct Letters { public char* Begin; public int Length; }

        private static readonly string Data = MelonEnvironment.UnityGameDataDirectory;
        private static readonly string Folder = Path.Combine(MelonEnvironment.UserDataDirectory, "MapMaker", "opened");
        private static readonly HashSet<string> Whole = new(StringComparer.Ordinal); // these maps are opened whole
        private static readonly Dictionary<string, PackWriter> Writers = new(StringComparer.Ordinal); // each is used by one task at a time
        private static readonly Dictionary<string, Task<Made>> Coming = new(StringComparer.Ordinal);
        private static Dictionary<string, int> _levels;
        private static Step _step;
        private static string _pack;
        private static Made _made;
        private static IntPtr _work, _bundle; // what the engine is busy with stays its own: a few bytes that are never freed
        private static float _since;
        private static int _number;
        private static long _openedIn;
        private static readonly Stopwatch Watch = new();

        /// <summary>What the pieces should have, by the asset's id.</summary>
        public static Dictionary<string, PackWriter.Got> Got { get; private set; } = new();
        /// <summary>All that was looked for; it may be less than what is wanted by now.</summary>
        public static bool Asked(string id) => _made?.Asked.Contains(id) == true;
        /// <summary>For the log.</summary>
        public static string Times => $"file made in {_made?.Took ?? 0} ms, opened in {_openedIn} ms";

        public static bool Can(string pack) => !Whole.Contains(pack);

        /// <summary>From now on the whole map is opened for it.</summary>
        public static void Not(string pack, string why)
        {
            if (pack != null && Whole.Add(pack)) Core.Fail($"CHECK BAD small file of {pack}: {why}; the whole map is opened for it instead");
        }

        /// <summary>Begins to write the file, so that it is ready when it is this map's turn.</summary>
        public static void Prepare(string pack, IEnumerable<Asset> wanted)
        {
            if (Coming.ContainsKey(pack)) return;
            if (_levels == null)
            {
                _levels = GameFile.Levels(Data);
                try { if (Directory.Exists(Folder)) foreach (string old in Directory.GetFiles(Folder, "*.pack")) File.Delete(old); } // of a game that was closed halfway
                catch (Exception) { } // they are small
            }
            if (!_levels.TryGetValue(pack, out int level)) throw new InvalidDataException("the game doesn't have it");
            string name = $"mapmaker-{pack.ToLowerInvariant()}-{++_number}", path = Path.Combine(Folder, name + ".pack"); // the engine refuses a name twice
            var wishes = wanted.Select(a => new PackWriter.Wish(a.Id, a.Look?.Material ?? a.Path, a.Place, a.Look != null)).ToList();
            PackWriter writer;
            lock (Writers) Writers.TryGetValue(pack, out writer);
            Coming[pack] = Task.Run(() =>
            {
                var watch = Stopwatch.StartNew();
                if (writer == null)
                {
                    var all = Catalog.All.Concat(Surroundings.Assets).Concat(Doors.Assets).Concat(Windows.Assets).Concat(SwitchStyles.Assets).Concat(BreakerStyles.Assets).Where(a => a.Pack == pack);
                    writer = new PackWriter(Data, level, all.Select(a => PieceSearch.NameOf(a.Path)), Looks.All.Where(l => l.Pack == pack).Select(l => l.Material));
                    lock (Writers) Writers[pack] = writer;
                }
                List<PackWriter.Got> got = writer.Write(path, name, wishes);
                return new Made { Path = path, Asked = wishes.Select(w => w.Id).ToHashSet(StringComparer.Ordinal), Got = got, Took = watch.ElapsedMilliseconds };
            });
        }

        public static void Begin(string pack, IEnumerable<Asset> wanted)
        {
            Prepare(pack, wanted);
            (_pack, _step, _since, _made) = (pack, Step.Making, Time.realtimeSinceStartup, null);
        }

        /// <summary>Every frame after <see cref="Begin"/>, until there is an answer. Throws when it doesn't work.</summary>
        /// <returns>The pieces, in the places where they stand in their map; null: not ready yet.</returns>
        public static GameObject[] Look()
        {
            if (Time.realtimeSinceStartup > _since + TooLong) throw new TimeoutException($"still busy with {_step} after {TooLong:0} s");
            switch (_step)
            {
                case Step.Making:
                    Task<Made> task = Coming[_pack];
                    if (!task.IsCompleted) return null;
                    Coming.Remove(_pack);
                    if (task.IsFaulted) throw task.Exception!.InnerException ?? task.Exception;
                    _made = task.Result;
                    Got = _made.Got.ToDictionary(g => g.Id);
                    if (Got.Count == 0) throw new InvalidDataException("nothing of what is wanted is in the level's file");
                    Watch.Restart();
                    fixed (char* path = _made.Path)
                    {
                        var letters = new Letters { Begin = path, Length = _made.Path.Length };
                        _work = AssetBundle.LoadFromFileAsync_Internal_Injected(ref *(ManagedSpanWrapper*)&letters, 0, 0);
                    }
                    if (_work == IntPtr.Zero) throw new InvalidDataException("the engine doesn't open it");
                    _step = Step.Opening;
                    return null;
                case Step.Opening:
                    if (!AsyncOperation.get_isDone_Injected(_work)) return null;
                    // The engine gives a handle of the bundle's object, and its functions want what is in there, after the two pointers that every object begins with.
                    IntPtr handle = AssetBundleCreateRequest.get_assetBundle_Injected(_work), held = handle == IntPtr.Zero ? IntPtr.Zero : IL2CPP.il2cpp_gchandle_get_target(handle);
                    _bundle = held == IntPtr.Zero ? IntPtr.Zero : Marshal.ReadIntPtr(held, 2 * IntPtr.Size);
                    if (_bundle == IntPtr.Zero) throw new InvalidDataException("the engine refuses it; Player.log says why");
                    fixed (char* none = "\0")
                    {
                        var letters = new Letters { Begin = none, Length = 0 }; // no name: all that is in it
                        _work = AssetBundle.LoadAssetWithSubAssetsAsync_Internal_Injected(_bundle, ref *(ManagedSpanWrapper*)&letters, Il2CppType.Of<GameObject>());
                    }
                    if (_work == IntPtr.Zero) throw new InvalidDataException("the engine doesn't read it");
                    _step = Step.Taking;
                    return null;
                case Step.Taking:
                    if (!AsyncOperation.get_isDone_Injected(_work)) return null;
                    Il2CppReferenceArray<Object> all = AssetBundleRequest.get_allAssets_Injected(_work);
                    var tops = new List<GameObject>();
                    if (all != null)
                        foreach (Object one in all)
                            if (one != null && one.TryCast<GameObject>() is { } top && top.transform.parent == null && !tops.Exists(t => t.Pointer == top.Pointer)) tops.Add(top);
                    if (tops.Count == 0) throw new InvalidDataException("the engine finds nothing in it");
                    _openedIn = Watch.ElapsedMilliseconds;
                    _step = Step.Open;
                    return tops.ToArray();
            }
            return null;
        }

        /// <summary>The pieces are copied, or it went wrong. What the copies use stays in memory.</summary>
        public static void Close()
        {
            if (_bundle != IntPtr.Zero)
                try { AssetBundle.Unload_Injected(_bundle, false); }
                catch (Exception ex) { Core.Fail("A small file can't be closed: " + ex.Message); }
            try { if (_made != null) File.Delete(_made.Path); }
            catch (Exception) { } // next time
            (_step, _pack, _made, _work, _bundle, Got) = (Step.Idle, null, null, IntPtr.Zero, IntPtr.Zero, new Dictionary<string, PackWriter.Got>());
        }

        /// <summary>Nobody waits for what is being made for other maps.</summary>
        public static void Forget()
        {
            Close();
            foreach (string pack in Coming.Keys.ToList())
                if (Coming[pack] is { IsCompleted: true } old)
                {
                    Coming.Remove(pack);
                    try { if (old.IsCompletedSuccessfully) File.Delete(old.Result.Path); } catch (Exception) { }
                }
            // The lists of what is in the game's files take some memory, and are read again in a moment.
            lock (Writers)
                foreach (string pack in Writers.Keys.ToList())
                    if (!Coming.ContainsKey(pack)) { Writers[pack].Dispose(); Writers.Remove(pack); }
        }

        /// <summary>The engine left out a shape or material that the piece has in the game's file.</summary>
        public static bool IsBare(GameObject copy, Asset asset)
        {
            if (!Got.TryGetValue(asset.Id, out PackWriter.Got got)) return true;
            var (shapes, materials) = (0, 0);
            foreach (MeshFilter shape in copy.GetComponentsInChildren<MeshFilter>(true)) if (shape.sharedMesh != null) shapes++;
            foreach (MeshRenderer look in copy.GetComponentsInChildren<MeshRenderer>(true))
                foreach (Material material in look.sharedMaterials) if (material != null && material.shader != null) materials++;
            return shapes < got.Shapes || materials < got.Materials;
        }
    }
}
