using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MapMaker.Data;

namespace MapMaker.Net
{
    /// <summary>
    /// The pictures of the maps on the private server, kept on disk under the start of their own SHA-256. One task in the background gets
    /// them, one at a time, and only runs while something is asked for. The main thread never waits for it.
    /// </summary>
    public sealed class PictureCache
    {
        private const string Ending = ".jpg", Fresh = ".new";
        private const double Later = 60;
        private const int KeepDays = 30, MostProblems = 20;
        private const long MostKept = 256L << 20;

        private sealed record Job(string Hash, MapPhoto Kind, string Tag);

        private readonly IMapServer _server;
        private readonly string _folder;
        private volatile IReadOnlyDictionary<string, MapPictures> _listed = new Dictionary<string, MapPictures>();
        /// <summary>Read and checked, for the main thread to take.</summary>
        private readonly ConcurrentDictionary<string, byte[]> _ready = new();
        /// <summary>On disk, as far as the task knows.</summary>
        private readonly ConcurrentDictionary<string, bool> _here = new();

        private readonly object _lock = new();
        // Only inside the lock.
        private readonly LinkedList<(Job job, bool show)> _jobs = new();
        private readonly HashSet<(string tag, bool show)> _asked = new();
        private readonly Dictionary<string, double> _skip = new(); // until when
        private readonly HashSet<string> _problems = new();
        private double _notBefore;
        private bool _runs;

        internal Func<double> Now;
        /// <summary>The task that is getting pictures, or the last one.</summary>
        internal Task Running { get; private set; } = Task.CompletedTask;
        /// <summary>For the log; on any thread.</summary>
        public Action<bool, string> Say = (_, _) => { };

        public PictureCache(IMapServer server, string folder)
        {
            (_server, _folder) = (server, folder);
            var clock = Stopwatch.StartNew();
            Now = () => clock.Elapsed.TotalSeconds;
        }

        /// <summary>The newest list of the server.</summary>
        public void Listed(IReadOnlyDictionary<string, MapPictures> maps) => _listed = maps;

        /// <returns>Null when the server has no such picture.</returns>
        public string TagOf(string hash, MapPhoto kind) => hash != null && _listed.TryGetValue(hash, out MapPictures pictures) ? pictures?[kind] : null;

        /// <summary>Quick enough to ask often.</summary>
        /// <returns>The file, once: then it is forgotten here. Null when it isn't there (yet); it is being got then.</returns>
        public byte[] Take(string hash, MapPhoto kind)
        {
            if (TagOf(hash, kind) is not { } tag) return null;
            if (_ready.TryRemove(tag, out byte[] jpg)) return jpg;
            Ask(new Job(hash, kind, tag), true);
            return null;
        }

        /// <summary>Gets it to the disk, before the pictures that are only on cards.</summary>
        public void Want(string hash, MapPhoto kind)
        {
            if (TagOf(hash, kind) is { } tag && !_here.ContainsKey(tag)) Ask(new Job(hash, kind, tag), false);
        }

        /// <summary>From the disk, now; null when it isn't there.</summary>
        public byte[] Bytes(string hash, MapPhoto kind) => TagOf(hash, kind) is { } tag ? Read(tag) : null;

        /// <summary>The match begins: no more pictures for cards. What is wanted for the loading page still comes.</summary>
        public void Calm()
        {
            lock (_lock)
                for (var at = _jobs.First; at != null;)
                {
                    var next = at.Next;
                    if (at.Value.show) { _asked.Remove((at.Value.job.Tag, true)); _jobs.Remove(at); }
                    at = next;
                }
            _ready.Clear();
        }

        private void Ask(Job job, bool show)
        {
            lock (_lock)
            {
                if (_asked.Contains((job.Tag, show))) return;
                if (!_here.ContainsKey(job.Tag) && (Now() < _notBefore || _skip.TryGetValue(job.Tag, out double until) && Now() < until)) return;
                _asked.Add((job.Tag, show));
                if (show) _jobs.AddLast((job, true)); else _jobs.AddFirst((job, false));
                if (_runs) return;
                _runs = true;
                Running = Task.Run(Run);
            }
        }

        private async Task Run()
        {
            while (true)
            {
                Job job;
                bool show;
                lock (_lock)
                {
                    if (_jobs.First == null) { _runs = false; return; }
                    (job, show) = _jobs.First.Value;
                    _jobs.RemoveFirst();
                }
                try
                {
                    byte[] jpg = Read(job.Tag);
                    if (jpg == null)
                    {
                        bool may;
                        lock (_lock) may = Now() >= _notBefore && !(_skip.TryGetValue(job.Tag, out double until) && Now() < until);
                        if (may) jpg = await Download(job);
                    }
                    if (show && jpg != null) _ready[job.Tag] = jpg;
                }
                catch (Exception ex) { Skip(job.Tag, double.MaxValue); Problem(true, "CHECK BAD a picture of a map on the server: " + ex.Message); }
                finally { lock (_lock) _asked.Remove((job.Tag, show)); }
            }
        }

        private async Task<byte[]> Download(Job job)
        {
            try
            {
                byte[] jpg = await _server.Picture(job.Hash, job.Kind);
                if (jpg == null || MapPictures.TagOf(jpg) != job.Tag) throw new MapServerException(ServerProblem.Damaged, "it isn't the one that was announced");
                if (!MapPictures.IsFine(jpg)) throw new MapServerException(ServerProblem.Damaged, "it can't be shown");
                Write(job.Tag, jpg);
                return jpg;
            }
            // Just replaced or removed: the next list says so. If it stays on the list, it is tried again.
            catch (MapServerException ex) when (ex.Problem == ServerProblem.Gone) { Skip(job.Tag, Now() + Later); }
            catch (MapServerException ex) when (ex.Problem is ServerProblem.Damaged or ServerProblem.TooOld)
            {
                // Perhaps it was replaced a moment ago: then the list has another one soon.
                Skip(job.Tag, Now() + 10 * Later);
                Problem(true, $"The {job.Kind} picture of map {job.Hash[..16]} on the server can't be used: {ex.Message}");
            }
            catch (Exception ex)
            {
                lock (_lock) _notBefore = Now() + Later;
                Problem(false, "The pictures of the server's maps can't be had now: " + ex.Message);
            }
            return null;
        }

        private void Skip(string tag, double until) { lock (_lock) _skip[tag] = until; }

        /// <summary>Each one only once.</summary>
        private void Problem(bool bad, string text)
        {
            lock (_lock) if (_problems.Count >= MostProblems || !_problems.Add(text)) return;
            Say(bad, text);
        }

        // ── The disk ────────────────────────────────────────────────────────────

        private string PathOf(string tag) => Path.Combine(_folder, tag + Ending);

        /// <returns>Null when it isn't there, or is damaged; then it is got again.</returns>
        private byte[] Read(string tag)
        {
            try
            {
                var file = new FileInfo(PathOf(tag));
                byte[] jpg = file.Exists && file.Length <= MapPictures.MostBytes ? File.ReadAllBytes(file.FullName) : null;
                if (jpg != null && MapPictures.TagOf(jpg) == tag && MapPictures.IsFine(jpg)) { _here[tag] = true; return jpg; }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { NoDisk(ex); }
            _here.TryRemove(tag, out _);
            return null;
        }

        private void Write(string tag, byte[] jpg)
        {
            try
            {
                Directory.CreateDirectory(_folder);
                File.WriteAllBytes(PathOf(tag) + Fresh, jpg);
                File.Move(PathOf(tag) + Fresh, PathOf(tag), true);
                _here[tag] = true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { NoDisk(ex); }
        }

        private void NoDisk(Exception ex) => Problem(true, "Pictures of the server's maps can't be kept on disk: " + ex.Message);

        /// <summary>Away with pictures that have been on no list for a month, and with more when all together take too much. Not on the main thread.</summary>
        /// <param name="used">Those on the lists of all servers.</param>
        public void Tidy(HashSet<string> used)
        {
            try
            {
                if (!Directory.Exists(_folder)) return;
                DateTime now = DateTime.UtcNow, old = now.AddDays(-KeepDays);
                var all = new List<(string tag, FileInfo file)>();
                foreach (FileInfo file in new DirectoryInfo(_folder).GetFiles())
                    if (file.Name.EndsWith(Ending, StringComparison.Ordinal) && MapPictures.Tag(file.Name[..^Ending.Length]) is { } tag) all.Add((tag, file));
                    else if (file.Name.EndsWith(Ending + Fresh, StringComparison.Ordinal) && file.LastWriteTimeUtc < now.AddHours(-1)) file.Delete();
                long size = all.Sum(f => f.file.Length);
                foreach (var (tag, file) in all.OrderBy(f => used.Contains(f.tag)).ThenBy(f => f.file.LastWriteTimeUtc))
                    if (size > MostKept || !used.Contains(tag) && file.LastWriteTimeUtc < old)
                    {
                        size -= file.Length;
                        _here.TryRemove(tag, out _);
                        file.Delete();
                    }
                    else if (used.Contains(tag) && file.LastWriteTimeUtc < now.AddDays(-1)) File.SetLastWriteTimeUtc(file.FullName, now); // the month begins when it leaves the list
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { NoDisk(ex); }
        }
    }
}
