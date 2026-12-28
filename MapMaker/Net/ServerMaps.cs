using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MapMaker.Data;

namespace MapMaker.Net
{
    /// <summary>
    /// The maps on the private server, as a source for the board. While a lobby is open one task in the background asks for
    /// the list and gets what is missing, one map at a time, and keeps it on disk for the next time. The main thread only
    /// reads what that task has made ready, so it never waits. How it works: Tools/HOW-BOARD.md
    /// </summary>
    public sealed class ServerMaps : IMapSource
    {
        private const double Every = 60, Slowest = 900, Early = 10, Pause = 10, Later = 300;
        private const int Most = 500, KeepDays = 30, Batch = 25, MostProblems = 40;
        private const long MostKept = 64L << 20;
        private const string Fresh = ".new", ListStart = "server-", ListEnding = ".txt";

        private sealed record Entry(MapPack Pack, MapOffer Offer, bool OnDisk);

        /// <summary>What the main thread sees of one lobby. A task that is still stopping writes in its own, so never in that of the next lobby.</summary>
        private sealed class Visit
        {
            public readonly ConcurrentDictionary<string, Entry> Here = new();
            public volatile IReadOnlyList<MapOffer> Shown = Array.Empty<MapOffer>();
            public volatile HashSet<string> Coming = new(); // never changed, only replaced
            public volatile IReadOnlyList<string> Wanted = Array.Empty<string>();
            public volatile string State = "";
            private TaskCompletionSource _woken = new();

            /// <summary>Before the task looks at what is wanted; so whatever is asked after that wakes it.</summary>
            public Task Listen()
            {
                var next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); // never the task's work on the main thread
                Interlocked.Exchange(ref _woken, next);
                return next.Task;
            }

            public void Wake() => Interlocked.CompareExchange(ref _woken, null, null).TrySetResult();
        }

        private readonly string _folder;
        private readonly ConcurrentQueue<(bool bad, string text)> _news = new();
        private volatile Visit _visit = new();
        private volatile bool _tooOld;
        private CancellationTokenSource _stop;

        // Only for the task; a new one starts when the one before it has ended.
        private List<string> _list = new(); // newest first
        private HashSet<string> _listed = new(), _files = new();
        private Dictionary<string, MapPictures> _pictures = new(); // of the maps on the list; without the server's older ones that have none
        private readonly HashSet<string> _asked = new(), _problems = new();
        private readonly Dictionary<string, double> _skip = new(); // until when
        private string _tag;
        private bool _known, _saved, _online, _tidied;
        private ServerProblem? _trouble;
        private int _failed, _round, _got;
        private double _nextAsk, _askedAt, _notBefore;

        /// <summary>Seconds that go by, and waiting for some; other ones in the tests.</summary>
        internal Func<double> Now;
        internal Func<double, CancellationToken, Task> Sleep = (seconds, stop) => Task.Delay(TimeSpan.FromSeconds(seconds), stop);
        /// <summary>The task of this lobby, or of the last one.</summary>
        internal Task Running { get; private set; } = Task.CompletedTask;

        public IMapServer Server { get; }
        /// <summary>The pictures of these maps. They stay when the lobby closes, for the loading page.</summary>
        public PictureCache Pictures { get; }
        /// <summary>The one of the server that is used now; null before the first lobby.</summary>
        public static ServerMaps Latest { get; private set; }

        public ServerMaps(IMapServer server, string folder)
        {
            (Server, _folder) = (server, folder);
            Pictures = new PictureCache(server, Path.Combine(folder, "pictures")) { Say = Say };
            Latest = this;
            var clock = Stopwatch.StartNew();
            Now = () => clock.Elapsed.TotalSeconds;
        }

        // ── For the main thread ─────────────────────────────────────────────────

        public bool Remote => true;
        public IReadOnlyList<MapOffer> List() => _visit.Shown;
        public MapPack Get(string hash) => _visit.Here.TryGetValue(hash, out Entry entry) ? entry.Pack : null;
        public bool Coming(string hash) => _visit.Coming.Contains(hash);
        public void Want(IReadOnlyList<string> hashes) { _visit.Wanted = hashes; _visit.Wake(); }

        /// <summary>For the player; empty when all is well, null when this server has no maps.</summary>
        public string State => _tooOld ? null : _visit.State;

        /// <summary>A line for the log. They wait here, so that nothing is called from another thread.</summary>
        public bool News(out bool bad, out string text)
        {
            bool any = _news.TryDequeue(out var line);
            (bad, text) = line;
            return any;
        }

        /// <summary>A lobby opened.</summary>
        public void Open()
        {
            if (_stop != null || _tooOld) return;
            _stop = new CancellationTokenSource();
            (Task before, Visit visit, CancellationToken stop) = (Running, _visit, _stop.Token);
            Running = Task.Run(() => Run(before, visit, stop));
        }

        /// <summary>No more questions and downloads. What is here stays, as the match that begins may need it.</summary>
        public void Stop()
        {
            _stop?.Cancel();
            _stop = null;
            Pictures.Calm();
        }

        /// <summary>The lobby is gone: also lets go of the maps, except those that couldn't be put on disk.</summary>
        public void Close()
        {
            Stop();
            var next = new Visit();
            foreach (var (hash, entry) in _visit.Here) if (!entry.OnDisk) next.Here[hash] = entry;
            _visit = next;
        }

        // ── The task ────────────────────────────────────────────────────────────

        private async Task Run(Task before, Visit visit, CancellationToken stop)
        {
            await before; // it never fails
            Task<MapList> asking = null;
            try
            {
                Begin();
                Publish(visit);
                for (int read = 0; !_tooOld;)
                {
                    stop.ThrowIfCancellationRequested();
                    Task woken = visit.Listen();
                    AskEarlier(visit);
                    if (asking == null && Now() >= _nextAsk)
                    {
                        _askedAt = Now();
                        asking = Ask(stop);
                    }
                    if (asking is { IsCompleted: true })
                    {
                        Task<MapList> answer = asking;
                        asking = null;
                        await Heard(visit, answer, stop);
                        Publish(visit);
                    }
                    else if (Next(visit) is { } hash)
                    {
                        if (_files.Contains(hash))
                        {
                            Read(visit, hash);
                            if (++read % Batch == 0) Publish(visit);
                            continue;
                        }
                        await Download(visit, hash, stop);
                        Publish(visit);
                    }
                    else
                    {
                        Publish(visit);
                        if (_online && !_tidied) Tidy();
                        await Rest(asking, woken, stop);
                    }
                }
                Publish(visit);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                visit.State = "";
                Problem(true, "CHECK BAD the maps of the server aren't followed any more in this lobby: " + ex);
            }
            finally { _ = asking?.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default); }
        }

        /// <summary>What is on disk, and the list that this server had the last time.</summary>
        private void Begin()
        {
            (_online, _trouble, _failed, _round, _got, _nextAsk, _notBefore) = (false, null, 0, 0, 0, 0, 0);
            _files = new HashSet<string>();
            try
            {
                if (Directory.Exists(_folder))
                    foreach (string path in Directory.EnumerateFiles(_folder, "*" + MapPack.Ending))
                        if (HashOf(Path.GetFileName(path), MapPack.Ending) is { } hash) _files.Add(hash);
                if (!_known && ReadList(ListPath) is { } last && last.name == Server.Name) SetList(last.hashes, last.tag, last.pictures);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { NoDisk(ex); }
            _known = true;
        }

        /// <summary>Somebody voted for a map that isn't on the list: it may be new there. Once for each map, so nobody can keep the server busy.</summary>
        private void AskEarlier(Visit visit)
        {
            if (!_online) return;
            foreach (string hash in visit.Wanted)
                if (!_listed.Contains(hash) && !_files.Contains(hash) && !visit.Here.ContainsKey(hash) && _asked.Count < 200 && _asked.Add(hash)) _nextAsk = Math.Min(_nextAsk, _askedAt + Early);
        }

        private async Task<MapList> Ask(CancellationToken stop) => await Server.List(_tag, stop);

        private async Task Heard(Visit visit, Task<MapList> answer, CancellationToken stop)
        {
            try
            {
                MapList list = await answer;
                (_online, _trouble, _failed, _nextAsk) = (true, null, 0, Now() + Every);
                if (list != null)
                {
                    List<MapOffer> maps = list.Maps.Where(m => IsHash(m.Hash)).DistinctBy(m => m.Hash).Take(Most).ToList();
                    SetList(maps.Select(m => m.Hash).ToList(), list.Tag, maps.Where(m => m.Pictures != null).ToDictionary(m => m.Hash, m => m.Pictures));
                    if (maps.Count > 0 && _pictures.Count == 0) Problem(false, "CHECK      the server is too old for pictures of maps, so the drawn cards are used");
                }
                if (list != null || !_saved)
                {
                    _saved = true;
                    SaveList(); // also when it is the same: its date says that this server is still used
                    Say(false, $"CHECK OK  list of the server received: {_list.Count} maps, {_list.Count(h => visit.Here.ContainsKey(h) || _files.Contains(h))} here already");
                }
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
            catch (MapServerException ex) when (ex.Problem == ServerProblem.TooOld)
            {
                _tooOld = true;
                SetList(new List<string>(), null, new Dictionary<string, MapPictures>());
                Problem(false, "CHECK      no maps from the server: " + ex.Message);
            }
            catch (Exception ex) { Fail(ex); }
        }

        private void SetList(List<string> hashes, string tag, Dictionary<string, MapPictures> pictures)
        {
            (_list, _listed, _tag, _pictures) = (hashes, new HashSet<string>(hashes), tag, pictures);
            Pictures.Listed(pictures);
            _skip.Clear();
        }

        /// <summary>Tried again after a minute, and later each time it fails once more.</summary>
        private void Fail(Exception ex)
        {
            _online = false;
            _trouble = (ex as MapServerException)?.Problem ?? ServerProblem.Offline;
            _nextAsk = Now() + Math.Min(Slowest, Every * Math.Pow(2, Math.Min(_failed++, 10)));
            Problem(true, "The maps of the server can't be had now: " + ex.Message);
        }

        /// <summary>What was asked for by name, then what is on disk, then the newest.</summary>
        private string Next(Visit visit)
        {
            bool may = _online && Now() >= _notBefore;
            foreach (string hash in visit.Wanted)
                if (!visit.Here.ContainsKey(hash) && (_files.Contains(hash) || may && _listed.Contains(hash) && !Skipped(hash))) return hash;
            foreach (string hash in _list)
                if (_files.Contains(hash) && !visit.Here.ContainsKey(hash)) return hash;
            if (may)
                foreach (string hash in _list)
                    if (!visit.Here.ContainsKey(hash) && !Skipped(hash)) return hash;
            return null;
        }

        private bool Skipped(string hash) => _skip.TryGetValue(hash, out double until) && Now() < until;

        private void Read(Visit visit, string hash)
        {
            string path = PathOf(hash);
            try
            {
                if (new FileInfo(path).Length > MapPack.MaxPacked) throw new MapFileException("The file is too big for a shared map");
                visit.Here[hash] = Check(MapPack.Read(File.ReadAllBytes(path)), hash, true);
            }
            catch (Exception ex)
            {
                _files.Remove(hash); // so it is downloaded again
                if (ex is IOException or UnauthorizedAccessException) { NoDisk(ex); return; }
                Say(true, $"The file of map {hash[..16]} of the server is damaged, so it is downloaded again: {ex.Message}");
                Remove(path);
            }
        }

        private async Task Download(Visit visit, string hash, CancellationToken stop)
        {
            try
            {
                Entry entry = Check(await Server.Download(hash, stop), hash, false);
                visit.Here[hash] = Write(PathOf(hash), entry.Pack.Bytes) ? entry with { OnDisk = true } : entry;
                _got++;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { throw; }
            catch (MapServerException ex) when (ex.Problem == ServerProblem.Gone) { _skip[hash] = double.MaxValue; }
            catch (Exception ex) when (ex is MapFileException or MapServerException { Problem: ServerProblem.Damaged })
            {
                _skip[hash] = double.MaxValue;
                Problem(true, $"CHECK BAD map {hash[..16]} on the server is damaged: {ex.Message}");
            }
            catch (MapServerException ex) when (ex.Problem == ServerProblem.Refused)
            {
                (_skip[hash], _notBefore) = (Now() + Later, Now() + Pause); // too many questions, or something with this map
                Problem(true, "The server doesn't give a map: " + ex.Message);
            }
            catch (Exception ex) { Fail(ex); }
        }

        private static Entry Check(MapPack pack, string hash, bool onDisk)
        {
            if (pack?.Hash != hash) throw new MapFileException("It is another map");
            MapOffer offer = OwnMaps.OfferOf(pack);
            // The other players' games refuse a list with such a map in it.
            if (offer.Rooms is < 1 or > MapFile.MaxRooms || offer.Floors is < 1 or > 20) throw new MapFileException("The map can't be right");
            return new Entry(pack, offer, onDisk);
        }

        private async Task Rest(Task asking, Task woken, CancellationToken stop)
        {
            using var both = CancellationTokenSource.CreateLinkedTokenSource(stop);
            double until = asking != null ? double.MaxValue : _nextAsk;
            if (_online && _notBefore > Now()) until = Math.Min(until, _notBefore);
            Task slept = Sleep(Math.Clamp(until - Now(), 0.01, 3600), both.Token);
            await (asking == null ? Task.WhenAny(slept, woken) : Task.WhenAny(slept, woken, asking));
            both.Cancel();
            stop.ThrowIfCancellationRequested();
        }

        /// <summary>Makes ready what the main thread reads.</summary>
        private void Publish(Visit visit)
        {
            var shown = new List<MapOffer>(_list.Count);
            var coming = new HashSet<string>();
            int missing = 0;
            foreach (string hash in _list)
                if (visit.Here.TryGetValue(hash, out Entry entry)) shown.Add(entry.Offer);
                else if (_files.Contains(hash)) coming.Add(hash);
                else if (_online && !Skipped(hash)) { coming.Add(hash); missing++; }
            if (!shown.SequenceEqual(visit.Shown)) visit.Shown = shown;
            if (!coming.SetEquals(visit.Coming)) visit.Coming = coming;
            if (_online && coming.Count == 0 && _got > 0)
            {
                Say(false, $"CHECK OK  {_got} maps downloaded from the server, {_list.Count - shown.Count} of its maps can't be had");
                _got = 0;
            }
            _round = missing == 0 ? 0 : Math.Max(_round, missing);
            string head = _trouble == ServerProblem.Offline ? "The server can't be reached" : "The server doesn't give its maps now";
            visit.State = _trouble != null ? shown.Count + coming.Count == 0 ? head + ", so its maps are missing." : head + "; its maps are as last seen."
                : !_online ? shown.Count + coming.Count == 0 ? "Asking the server for its maps..." : ""
                : missing == 0 ? "" : _round == 1 ? "Getting a map from the server..." : $"Getting {_round - missing + 1} of {_round} maps from the server...";
        }

        private void Say(bool bad, string text) => _news.Enqueue((bad, text));

        /// <summary>Each one only once.</summary>
        private void Problem(bool bad, string text) { if (_problems.Count < MostProblems && _problems.Add(text)) Say(bad, text); }

        // ── The disk ────────────────────────────────────────────────────────────

        // Only files with exactly these names are ours.
        private string PathOf(string hash) => Path.Combine(_folder, hash + MapPack.Ending);
        private string ListPath => Path.Combine(_folder, ListStart + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Server.Name)))[..16] + ListEnding);

        private static bool IsHex(ReadOnlySpan<char> text) { foreach (char c in text) if (c is not (>= '0' and <= '9' or >= 'A' and <= 'F')) return false; return true; }
        private static bool IsHash(string text) => text?.Length == 2 * MapPack.HashBytes && IsHex(text);
        private static string HashOf(string file, string ending) => file.EndsWith(ending, StringComparison.Ordinal) && IsHash(file[..^ending.Length]) ? file[..^ending.Length] : null;
        private static bool IsList(string file) => file.Length == ListStart.Length + 16 + ListEnding.Length && file.StartsWith(ListStart, StringComparison.Ordinal) && file.EndsWith(ListEnding, StringComparison.Ordinal) && IsHex(file.AsSpan(ListStart.Length, 16));

        private void NoDisk(Exception ex) => Problem(true, "Maps of the server can't be kept on disk, so they are downloaded each time: " + ex.Message);

        /// <summary>Beside it first, so that a crash never leaves half a file.</summary>
        private bool Write(string path, byte[] bytes)
        {
            try
            {
                Directory.CreateDirectory(_folder);
                File.WriteAllBytes(path + Fresh, bytes);
                File.Move(path + Fresh, path, true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { NoDisk(ex); return false; }
        }

        private void Remove(string path)
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { NoDisk(ex); }
        }

        /// <summary>The name of the server, its tag for the list, and the hashes with their pictures; a line each.</summary>
        private void SaveList()
        {
            string tag = _tag != null && _tag.IndexOfAny(new[] { '\r', '\n' }) < 0 ? _tag : "";
            Write(ListPath, Encoding.UTF8.GetBytes(string.Join('\n', _list.Select(LineOf).Prepend(tag).Prepend(Server.Name))));
        }

        /// <summary>The hash and the three pictures, "-" for none; or "?" behind it when the server has no pictures at all.</summary>
        private string LineOf(string hash) => !_pictures.TryGetValue(hash, out MapPictures p) ? hash + " ?" : $"{hash} {p.Cover ?? "-"} {p.Loading ?? "-"} {p.Support ?? "-"}";

        /// <returns>Null when there is none, or it is damaged.</returns>
        private static (string name, string tag, List<string> hashes, Dictionary<string, MapPictures> pictures)? ReadList(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length > 128 * 1024) return null;
            string[] lines = File.ReadAllText(path).Split('\n');
            if (lines.Length < 2 || lines.Length > Most + 2) return null;
            var hashes = new List<string>();
            var pictures = new Dictionary<string, MapPictures>();
            bool older = false; // from a Map Maker without pictures: the server has to say everything again
            foreach (string line in lines.Skip(2))
            {
                string[] parts = line.Split(' ');
                if (!IsHash(parts[0])) return null;
                hashes.Add(parts[0]);
                older |= parts.Length == 1;
                if (parts.Length == 4) pictures[parts[0]] = new MapPictures(MapPictures.Tag(parts[1]), MapPictures.Tag(parts[2]), MapPictures.Tag(parts[3]));
            }
            return (lines[0], lines[1] == "" || older ? null : lines[1], hashes.Distinct().ToList(), pictures);
        }

        /// <summary>Once a session: away with maps that have been on no list for a month, and the oldest of those when all together take too much.</summary>
        private void Tidy()
        {
            _tidied = true;
            try
            {
                if (!Directory.Exists(_folder)) return;
                DateTime now = DateTime.UtcNow, old = now.AddDays(-KeepDays);
                var used = new HashSet<string>(_list);
                var shown = new List<MapPictures>(_pictures.Values);
                var loose = new List<FileInfo>();
                var maps = new List<(string hash, FileInfo file)>();
                string own = Path.GetFileName(ListPath);
                foreach (FileInfo file in new DirectoryInfo(_folder).GetFiles())
                {
                    if (HashOf(file.Name, MapPack.Ending) is { } hash) maps.Add((hash, file));
                    else if (HashOf(file.Name, MapPack.Ending + Fresh) != null) { if (file.LastWriteTimeUtc < now.AddHours(-1)) Remove(file.FullName); }
                    else if (IsList(file.Name) && file.Name != own)
                    {
                        if (file.LastWriteTimeUtc < old) Remove(file.FullName); // a server that isn't used any more
                        else if (ReadList(file.FullName) is { } other) { used.UnionWith(other.hashes); shown.AddRange(other.pictures.Values); }
                    }
                }
                Pictures.Tidy(shown.SelectMany(p => new[] { p.Cover, p.Loading, p.Support }).Where(t => t != null).ToHashSet());
                long size = maps.Sum(m => m.file.Length);
                foreach (var (hash, file) in maps)
                    if (!used.Contains(hash)) loose.Add(file);
                    else if (file.LastWriteTimeUtc < now.AddDays(-1)) File.SetLastWriteTimeUtc(file.FullName, now); // the month begins when it leaves the list
                int gone = 0;
                foreach (FileInfo file in loose.OrderBy(f => f.LastWriteTimeUtc))
                {
                    if (file.LastWriteTimeUtc >= old && size <= MostKept) break;
                    size -= file.Length;
                    _files.Remove(HashOf(file.Name, MapPack.Ending));
                    Remove(file.FullName);
                    gone++;
                }
                if (gone > 0) Say(false, $"{gone} old maps of the server removed from the disk, {size / 1024} kB left");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { NoDisk(ex); }
        }
    }
}
