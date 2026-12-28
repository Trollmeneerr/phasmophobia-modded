using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using MapMaker.Data;

namespace MapMaker.Net
{
    /// <summary>Of one published map on one server: not there, another version, on its way, or exactly this one.</summary>
    public enum Online { No, Older, Busy, Here }

    /// <param name="Pack">Null when there was nothing to upload, as the file couldn't be made or read.</param>
    /// <param name="Ours">False: somebody else had put exactly this map there already.</param>
    /// <param name="Problem">Null: it is there.</param>
    /// <param name="NameYours">It isn't there, because another map of this player there has that name. Send it with "over" to put it in the place of that one.</param>
    public sealed record Sent(MapPack Pack, bool Ours, string Problem, bool NameYours = false);

    /// <param name="Maps">Null when the server didn't say.</param>
    /// <param name="TooOld">It never will: it is an older server.</param>
    public sealed record OnServer(IReadOnlyList<MapOffer> Maps, bool TooOld);

    /// <param name="Was">This player had it on the server that was asked.</param>
    /// <param name="Theirs">It stays there: it is somebody else's.</param>
    /// <param name="Elsewhere">Another server that still has it; it goes off there when that one is used again.</param>
    /// <param name="Problem">Why it is still there. It is tried again later.</param>
    /// <param name="OtherKey">It stays there: it was put there with a key that this player hasn't got any more.</param>
    public sealed record Removed(bool Was, bool Theirs, string Elsewhere, string Problem, bool OtherKey = false);

    /// <summary>
    /// What this player put on which private server, in the file "online.json". Uploads and removals go one after the other
    /// on another thread, and go on when the editor closes. A removal that didn't work is kept for later.
    /// No task from here ever fails: what went wrong is in the answer.
    /// </summary>
    public sealed class Uploads
    {
        private sealed class Entry
        {
            public string Hash { get; set; }
            public bool Ours { get; set; }
            /// <summary>Was being uploaded, and no answer came: perhaps it is there.</summary>
            public string Tried { get; set; }
            /// <summary>The pictures that were the same here and there the last time, by kind; <see cref="ToGet"/> for one that still has to come from the server.</summary>
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<MapPhoto, string> Pictures { get; set; }
            /// <summary>How many uploads are waiting or running.</summary>
            [JsonIgnore] public int Busy;
            /// <summary>Unpublished while an upload was waiting or running.</summary>
            [JsonIgnore] public volatile bool Gone;
        }

        private sealed class Place
        {
            /// <summary>By the file name of the published map.</summary>
            public Dictionary<string, Entry> Maps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
            /// <summary>Hashes that still have to go off this server.</summary>
            public HashSet<string> Leaving { get; set; } = new();
            /// <summary>The comparing of the pictures that is waiting for its turn, if any.</summary>
            [JsonIgnore] public Task Comparing;
            /// <summary>It is an older server; true for the rest of the session.</summary>
            [JsonIgnore] public bool NoPictures;
        }

        private readonly string _file;
        private readonly object _lock = new();
        private Dictionary<string, Place> _places;
        private bool _locked; // the file is there and can't be read now: then it isn't replaced either
        private Task _last = Task.CompletedTask, _checking = Task.CompletedTask;
        private string _checks;
        private volatile int _version;
        private int _waiting; // work that is in the queue and hasn't begun
        private readonly Dictionary<string, (DateTime written, long size, string tag)> _tags = new(); // of the pictures on this PC, by path; only for the task
        private readonly HashSet<string> _told = new();
        private const string ToGet = "?";

        /// <summary>The player's own maps, with their pictures; null: pictures aren't sent.</summary>
        public MapStore Photos;
        /// <summary>For the log; nothing went wrong.</summary>
        public Action<string> Tell = _ => { };
        public Action<string> Warn = _ => { };
        /// <summary>Goes up when an answer of <see cref="Look"/> may have changed.</summary>
        public int Version => _version;

        public Uploads(string file) => _file = file;

        /// <param name="hash">Of the published map on this PC; null when that is damaged.</param>
        public Online Look(string server, string name, string hash)
        {
            lock (_lock)
            {
                if (!Places.TryGetValue(server, out Place place) || !place.Maps.TryGetValue(MapStore.FileName(name), out Entry entry)) return Online.No;
                return entry.Busy > 0 ? Online.Busy : entry.Hash == null ? Online.No : entry.Hash == hash ? Online.Here : Online.Older;
            }
        }

        /// <summary>Puts it on the server, in the place of the version that this player had there.</summary>
        /// <param name="pack">May still be in the making.</param>
        /// <param name="over">The player chose to put it in the place of whatever map of theirs has this name there.</param>
        /// <returns>Null when it was unpublished in the meantime.</returns>
        public Task<Sent> Send(IMapServer server, string name, Task<MapPack> pack, bool over = false)
        {
            Entry entry;
            Place place;
            lock (_lock)
            {
                if (!Places.TryGetValue(server.Name, out place)) Places[server.Name] = place = new Place();
                if (!place.Maps.TryGetValue(name = MapStore.FileName(name), out entry)) place.Maps[name] = entry = new Entry();
                entry.Busy++;
                _version++;
            }
            return Next(() => Put(server, place, entry, pack, over));
        }

        private async Task<Sent> Put(IMapServer server, Place place, Entry entry, Task<MapPack> making, bool over)
        {
            MapPack pack = null;
            string replaces = null;
            try
            {
                pack = await making;
                await Settle(server, place, entry, pack.Hash);
                lock (_lock)
                {
                    if (entry.Gone) return null;
                    string tried = entry.Tried;
                    entry.Tried = pack.Hash; // written before it goes: the game may stop halfway
                    if (tried != pack.Hash) Leave(place, tried);
                    place.Leaving.Remove(pack.Hash);
                    replaces = entry.Ours && entry.Hash != pack.Hash && !Others(place, entry, entry.Hash) ? entry.Hash : null; // also when it was removed from this PC meanwhile
                    Keep();
                }
                await Clean(server, place); // first, as a player can have only so many maps there
                if (entry.Gone) return null;
                bool ours = await server.Upload(pack, replaces, over);
                bool left;
                lock (_lock)
                {
                    (entry.Hash, entry.Ours, entry.Tried) = (pack.Hash, ours, null);
                    // When this map was there already the server changed nothing, so the old version has to go off by itself.
                    if (!ours || Others(place, entry, pack.Hash)) Leave(place, replaces);
                    if (entry.Gone && ours) Leave(place, pack.Hash);
                    left = place.Leaving.Count > 0;
                    Keep();
                }
                if (left) try { await Clean(server, place); } catch (Exception) { } // later then; the upload itself is done
                if (ours) _ = ComparePictures(server); // after this, so whatever happens to them the map is there
                return entry.Gone ? null : new Sent(pack, ours, null);
            }
            catch (Exception ex)
            {
                lock (_lock)
                    if (pack != null && entry.Tried == pack.Hash)
                    {
                        if (ex is MapServerException { Problem: ServerProblem.Refused or ServerProblem.TooOld or ServerProblem.NotYours or ServerProblem.NameYours }) entry.Tried = null;
                        else if (entry.Gone) Leave(place, pack.Hash);
                        // The key is another one than when this was uploaded. Otherwise it would be asked for ever, also under a new name.
                        if (ex is MapServerException { Problem: ServerProblem.NotYours } && replaces != null && replaces == entry.Hash) entry.Ours = false;
                        Keep();
                    }
                return entry.Gone ? null : new Sent(pack, false, ex.Message, ex is MapServerException { Problem: ServerProblem.NameYours });
            }
            finally
            {
                lock (_lock)
                {
                    entry.Busy--;
                    DropEmpty(place);
                    _version++;
                }
            }
        }

        /// <summary>
        /// The answer to the last upload was lost: perhaps it is there, in the place of the one before it. Asks which it is, as
        /// taking it off first would leave nothing there when the next upload fails.
        /// </summary>
        private async Task Settle(IMapServer server, Place place, Entry entry, string next)
        {
            string tried = entry.Tried;
            if (tried == null || tried == next) return;
            HashSet<string> there;
            try { there = (await server.Mine()).Select(m => m.Hash).ToHashSet(StringComparer.OrdinalIgnoreCase); }
            catch (MapServerException ex) when (ex.Problem == ServerProblem.TooOld) { return; }
            lock (_lock)
            {
                if (entry.Tried != tried) return;
                if (there.Contains(tried) && !(entry.Hash != null && there.Contains(entry.Hash))) (entry.Hash, entry.Ours, entry.Tried) = (tried, true, null);
                else if (!there.Contains(tried)) entry.Tried = null;
                Keep();
            }
        }

        /// <summary>The map isn't published any more: off every server where this player put it, as soon as that can be done.</summary>
        /// <param name="server">The one that is used now, or null.</param>
        public Task<Removed> Remove(IMapServer server, string name)
        {
            name = MapStore.FileName(name);
            var mine = new List<string>();
            bool was = false, theirs = false, busy = false;
            string elsewhere = null, own = null;
            Place here = null;
            lock (_lock)
            {
                foreach (var (at, place) in Places)
                {
                    bool now = at == server?.Name;
                    if (now) here = place;
                    if (!place.Maps.Remove(name, out Entry entry)) continue;
                    entry.Gone = true;
                    Leave(place, entry.Tried);
                    if (entry.Ours) Leave(place, entry.Hash);
                    if (!now) { if (entry.Ours && entry.Hash != null) elsewhere ??= at; continue; }
                    (was, theirs, busy) = (entry.Hash != null || entry.Busy > 0, entry.Hash != null && !entry.Ours, entry.Busy > 0);
                    if (entry.Ours) mine.Add(own = entry.Hash);
                    if (busy) mine.Add(entry.Tried);
                    _version++;
                    Keep();
                }
                if (elsewhere != null) Keep();
                if (here == null || here.Leaving.Count == 0 && !busy) return Task.FromResult(new Removed(was, theirs, elsewhere, null));
            }
            return Next(async () =>
            {
                string problem;
                var refused = new List<string>();
                try { problem = await Clean(server, here, refused); }
                catch (Exception ex) { problem = ex.Message; }
                lock (_lock) return new Removed(was, theirs, elsewhere, mine.Any(h => h != null && here.Leaving.Contains(h)) ? problem : null, own != null && refused.Contains(own));
            });
        }

        /// <summary>The maps that this player has on the server, also those that aren't on this PC any more.</summary>
        public Task<OnServer> Mine(IMapServer server) => Next(async () =>
        {
            try { return new OnServer(await server.Mine(), false); }
            catch (MapServerException ex) { return new OnServer(null, ex.Problem == ServerProblem.TooOld); }
            catch (Exception) { return new OnServer(null, false); }
        });

        /// <summary>The file names of the maps on this PC that this map on the server belongs to.</summary>
        public List<string> NamesOf(string server, string hash)
        {
            lock (_lock) return Places.TryGetValue(server, out Place place) ? place.Maps.Where(m => m.Value.Hash == hash || m.Value.Tried == hash).Select(m => m.Key).ToList() : new List<string>();
        }

        /// <summary>The player removed the map from this PC only. On the server it stays, and <see cref="Mine"/> still knows it.</summary>
        /// <param name="server">The one that is used now, or null.</param>
        /// <returns>This player has it on that server, or it is on its way there.</returns>
        public bool Forget(string name, string server)
        {
            name = MapStore.FileName(name);
            lock (_lock)
            {
                bool any = false, there = false;
                foreach (var (at, place) in Places)
                {
                    if (!place.Maps.Remove(name, out Entry entry)) continue;
                    any = true;
                    there |= at == server && (entry.Ours || entry.Busy > 0);
                }
                if (!any) return false;
                _version++;
                Keep();
                return there;
            }
        }

        /// <summary>An own map came back from the server: the next version goes in its place.</summary>
        /// <param name="pictures">Those that the server has of it; <see cref="ComparePictures"/> then gets them.</param>
        public void Adopt(string server, string name, string hash, MapPictures pictures = null)
        {
            lock (_lock)
            {
                if (!Places.TryGetValue(server, out Place place)) Places[server] = place = new Place();
                foreach (string old in place.Maps.Where(m => m.Value.Hash == hash && m.Value.Busy == 0).Select(m => m.Key).ToList()) place.Maps.Remove(old);
                place.Maps[MapStore.FileName(name)] = new Entry { Hash = hash, Ours = true };
                if (pictures != null) foreach (MapPhoto kind in MapPhotos.All) if (pictures[kind] != null) Know(place.Maps[MapStore.FileName(name)], kind, ToGet);
                place.Leaving.Remove(hash);
                _version++;
                Keep();
            }
        }

        /// <summary>Takes off a map that is only on the server.</summary>
        /// <returns>Why it is still there, or null.</returns>
        public Task<string> TakeOff(IMapServer server, string hash) => Next(async () =>
        {
            try { await server.Remove(hash); return null; }
            catch (Exception ex) { return ex.Message; }
        });

        /// <summary>The published map is in a file with another name now; what is on the servers stays as it is.</summary>
        public void Rename(string from, string to)
        {
            (from, to) = (MapStore.FileName(from), MapStore.FileName(to));
            if (from == to) return;
            lock (_lock)
            {
                bool any = false;
                foreach (Place place in Places.Values)
                {
                    if (!place.Maps.Remove(from, out Entry entry)) continue;
                    any = true;
                    if (place.Maps.Remove(to, out Entry old)) // its file was written over
                    {
                        old.Gone = true;
                        Leave(place, old.Tried);
                        if (old.Ours) Leave(place, old.Hash);
                    }
                    place.Maps[to] = entry;
                    place.Leaving.ExceptWith(new[] { entry.Hash, entry.Tried });
                }
                if (!any) return;
                _version++;
                Keep();
            }
        }

        /// <summary>Does the removals that are left, and looks whether the maps are still there: the owner of the server can take them off too.</summary>
        public Task Check(IMapServer server)
        {
            lock (_lock)
            {
                if (!_checking.IsCompleted && _checks == server.Name) return _checking;
                if (!Places.TryGetValue(server.Name, out Place place) || place.Maps.Count == 0 && place.Leaving.Count == 0) return Task.CompletedTask;
                _checks = server.Name;
                return _checking = Next(() => CheckNow(server, place));
            }
        }

        private async Task<bool> CheckNow(IMapServer server, Place place)
        {
            try
            {
                await Clean(server, place);
                if (await server.List(null) is not { } list) return false;
                _ = ComparePictures(server); // what didn't work the last time, or was changed without a server
                var there = new HashSet<string>(list.Maps.Select(m => m.Hash), StringComparer.OrdinalIgnoreCase);
                lock (_lock)
                {
                    bool any = false;
                    foreach (Entry entry in place.Maps.Values.Where(e => e.Hash != null && !there.Contains(e.Hash)))
                    {
                        if (entry.Ours) entry.Tried ??= entry.Hash; // to be sure it still goes off when it is unpublished
                        (entry.Hash, entry.Ours, any) = (null, false, true);
                    }
                    if (!any) return true;
                    DropEmpty(place);
                    _version++;
                    Keep();
                }
                return true;
            }
            catch (Exception) { return false; } // the next time then
        }

        // ── Pictures ────────────────────────────────────────────────────────────

        /// <summary>
        /// Makes the pictures of this player's maps on the server the same as those on this PC, after the work that is waiting. Only
        /// what differs is sent. What doesn't work is only in the log, and is tried again the next time.
        /// </summary>
        public Task ComparePictures(IMapServer server)
        {
            lock (_lock)
            {
                if (Photos == null || server == null || !Places.TryGetValue(server.Name, out Place place) || place.NoPictures || !place.Maps.Values.Any(e => e.Ours && e.Hash != null)) return Task.CompletedTask;
                return place.Comparing ??= Next(async () =>
                {
                    lock (_lock) place.Comparing = null;
                    try { await Compare(server, place); }
                    catch (Exception ex) { TellOnce("The pictures of your maps aren't all on the private server: " + ex.Message); }
                    return true;
                });
            }
        }

        private async Task Compare(IMapServer server, Place place)
        {
            List<(string name, Entry entry)> mine;
            if (place.NoPictures) return; // heard while this was waiting
            lock (_lock) mine = place.Maps.Where(m => m.Value.Ours && m.Value.Hash != null).Select(m => (m.Key, m.Value)).ToList();
            // Without any picture there is nothing to ask. A map that isn't on this PC (any more) says nothing about its pictures.
            mine.RemoveAll(m => !Photos.Exists(m.name) || m.entry.Pictures == null && !MapPhotos.All.Any(k => MapPhotos.Has(Photos, m.name, k)));
            if (mine.Count == 0) return;
            IReadOnlyList<MapOffer> all;
            try { all = await server.Mine(); }
            catch (MapServerException ex) when (ex.Problem == ServerProblem.TooOld) { Without(place); return; }
            var there = all.GroupBy(m => m.Hash).ToDictionary(g => g.Key, g => g.First().Pictures, StringComparer.OrdinalIgnoreCase);
            foreach (var (name, entry) in mine)
            {
                string hash;
                lock (_lock) hash = entry.Ours && !entry.Gone && place.Maps.GetValueOrDefault(name) == entry ? entry.Hash : null; // or it got another name just now
                if (hash == null || !there.TryGetValue(hash, out MapPictures pictures)) continue;
                if (pictures == null) { Without(place); return; }
                foreach (MapPhoto kind in MapPhotos.All)
                {
                    bool moved;
                    try { moved = await Compare(server, entry, name, hash, kind, pictures[kind]); }
                    catch (MapServerException ex) when (ex.Problem == ServerProblem.Gone) { continue; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MapFileException or MapServerException { Problem: ServerProblem.Damaged or ServerProblem.NotYours })
                    {
                        TellOnce($"The {kind} picture of \"{name}\" isn't the same on the private server: {ex.Message}");
                        continue;
                    }
                    if (!moved || Volatile.Read(ref _waiting) == 0) continue;
                    _ = ComparePictures(server); // a map mustn't wait for all pictures: go on after it
                    return;
                }
            }
        }

        /// <returns>True when something went over the network.</returns>
        private async Task<bool> Compare(IMapServer server, Entry entry, string name, string hash, MapPhoto kind, string there)
        {
            string path = MapPhotos.PathOf(Photos, name, kind), here = TagHere(path), known;
            lock (_lock) known = entry.Pictures?.GetValueOrDefault(kind);
            if (here == there) { Know(entry, kind, here); return false; }
            if (here == null)
            {
                if (known == null) return false; // it came there without this PC
                if (known == ToGet)
                {
                    byte[] got = await server.Picture(hash, kind);
                    if (MapPictures.TagOf(got) != there || !MapPictures.IsFine(got)) throw new MapServerException(ServerProblem.Damaged, "the picture there is damaged");
                    if (entry.Gone || File.Exists(path)) return true; // the player just took one
                    MapPhotos.Save(Photos, name, kind, got);
                    Know(entry, kind, there);
                    Tell($"CHECK OK  the {kind} picture of \"{name}\" is back from the private server");
                    return true;
                }
                if (!Photos.Exists(name)) return false; // the whole map just went
                await server.RemovePicture(hash, kind);
                Know(entry, kind, null);
                Tell($"CHECK OK  the {kind} picture of \"{name}\" is off the private server");
                return true;
            }
            if (there != null && here == known) return false; // changed from another PC of this player
            byte[] jpg = await File.ReadAllBytesAsync(path);
            if (!MapPictures.IsFine(jpg)) throw new MapFileException("it isn't a JPEG of at most 1.5 MB and 2048 x 2048");
            await server.SendPicture(hash, kind, jpg);
            Know(entry, kind, MapPictures.TagOf(jpg));
            Tell($"CHECK OK  the {kind} picture of \"{name}\" is on the private server, {jpg.Length / 1024} kB");
            return true;
        }

        /// <summary>Null when there is no picture. Only read again when the file changed.</summary>
        private string TagHere(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists) { _tags.Remove(path); return null; }
            if (_tags.TryGetValue(path, out var last) && last.written == file.LastWriteTimeUtc && last.size == file.Length) return last.tag;
            string tag = file.Length > MapPictures.MostBytes ? "" : MapPictures.TagOf(File.ReadAllBytes(path)); // "": like no picture on the server, so it is told
            _tags[path] = (file.LastWriteTimeUtc, file.Length, tag);
            return tag;
        }

        private void Know(Entry entry, MapPhoto kind, string tag)
        {
            lock (_lock)
            {
                if (entry.Pictures?.GetValueOrDefault(kind) == tag) return;
                if (tag != null) (entry.Pictures ??= new())[kind] = tag;
                else if (entry.Pictures.Remove(kind) && entry.Pictures.Count == 0) entry.Pictures = null;
                Keep();
            }
        }

        private void Without(Place place)
        {
            lock (_lock) { if (place.NoPictures) return; place.NoPictures = true; }
            Tell("CHECK      the private server is too old for pictures of maps");
        }

        private void TellOnce(string text)
        {
            lock (_lock) if (_told.Count > 50 || !_told.Add(text)) return;
            Tell(text);
        }

        /// <summary>Takes off what has to go. Stops with an exception when the server isn't there.</summary>
        /// <param name="refused">Gets what the server says is somebody else's.</param>
        /// <returns>Why something had to stay, or null.</returns>
        private async Task<string> Clean(IMapServer server, Place place, List<string> refused = null)
        {
            string problem = null;
            string[] leaving;
            lock (_lock) leaving = place.Leaving.ToArray();
            foreach (string hash in leaving)
            {
                bool off;
                lock (_lock) off = place.Leaving.Contains(hash) && Users(place, hash) == 0; // or it was published again
                if (off)
                    try { await server.Remove(hash); }
                    catch (MapServerException ex) when (ex.Problem == ServerProblem.NotYours) { refused?.Add(hash); }
                    catch (MapServerException ex) when (ex.Problem == ServerProblem.Gone) { }
                    catch (MapServerException ex) when (ex.Problem != ServerProblem.Offline) { problem ??= ex.Message; continue; }
                lock (_lock) { place.Leaving.Remove(hash); Keep(); }
            }
            return problem;
        }

        /// <summary>One after the other, never on the thread of the game.</summary>
        private Task<T> Next<T>(Func<Task<T>> work)
        {
            lock (_lock)
            {
                Task before = _last;
                Interlocked.Increment(ref _waiting);
                Task<T> next = Task.Run(async () => { await before; Interlocked.Decrement(ref _waiting); return await work(); });
                _last = next;
                return next;
            }
        }

        // ── Only inside the lock ────────────────────────────────────────────────

        /// <summary>Another published map can be exactly the same one: then it has to stay.</summary>
        private static void Leave(Place place, string hash) { if (hash != null && Users(place, hash) == 0) place.Leaving.Add(hash); }

        private static bool Others(Place place, Entry than, string hash) => place.Maps.Values.Any(e => e != than && (e.Tried == hash || e.Ours && e.Hash == hash));

        private static int Users(Place place, string hash) => place.Maps.Values.Count(e => e.Tried == hash || e.Ours && e.Hash == hash);

        private static void DropEmpty(Place place)
        {
            foreach (string name in place.Maps.Where(m => m.Value.Hash == null && m.Value.Tried == null && m.Value.Busy == 0).Select(m => m.Key).ToList()) place.Maps.Remove(name);
        }

        private Dictionary<string, Place> Places => _places ??= Read();

        private Dictionary<string, Place> Read()
        {
            var good = new Dictionary<string, Place>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (!File.Exists(_file)) return good;
                foreach (var (server, read) in JsonSerializer.Deserialize<Dictionary<string, Place>>(File.ReadAllText(_file)) ?? throw new JsonException("it is empty"))
                {
                    Place place = good[server] = new Place();
                    if (read?.Maps != null)
                        foreach (var (name, e) in read.Maps)
                            if (e != null && (IsHash(e.Hash) || IsHash(e.Tried))) place.Maps[name] = new Entry { Hash = IsHash(e.Hash) ? e.Hash : null, Ours = e.Ours && IsHash(e.Hash), Tried = IsHash(e.Tried) ? e.Tried : null, Pictures = Good(e.Pictures) };
                    if (read?.Leaving != null) place.Leaving.UnionWith(read.Leaving.Where(IsHash));
                }
            }
            catch (JsonException ex)
            {
                good.Clear();
                try { File.Move(_file, _file + ".damaged", true); }
                catch (Exception why) when (why is IOException or UnauthorizedAccessException) { _locked = true; }
                Warn($"What is on the private server isn't known any more, the file is damaged: {ex.Message}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _locked = true;
                Warn("What is on the private server can't be read: " + ex.Message);
            }
            return good;
        }

        private static Dictionary<MapPhoto, string> Good(Dictionary<MapPhoto, string> read)
        {
            var good = read?.Where(p => Enum.IsDefined(p.Key) && (p.Value == ToGet || MapPictures.Tag(p.Value) == p.Value && p.Value != null)).ToDictionary(p => p.Key, p => p.Value);
            return good?.Count > 0 ? good : null;
        }

        private static bool IsHash(string hash) => hash is { Length: 2 * MapPack.HashBytes } && hash.All(Uri.IsHexDigit);

        /// <summary>Beside the old file first, so that a crash never leaves half a file.</summary>
        private void Keep()
        {
            if (_locked) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_file)));
                File.WriteAllText(_file + ".new", JsonSerializer.Serialize(_places, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(_file + ".new", _file, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Warn("What is on the private server can't be saved: " + ex.Message); }
        }
    }
}
