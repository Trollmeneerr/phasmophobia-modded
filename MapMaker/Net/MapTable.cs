using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Net
{
    /// <summary>The room of the lobby, as far as <see cref="MapTable"/> needs it. Players have numbers above 0.</summary>
    public interface IRoom
    {
        int Me { get; }
        int Host { get; }
        /// <summary>Everybody in the room, also this player.</summary>
        IReadOnlyList<int> Players { get; }
        string NameOf(int player);
        /// <param name="to">0: all others.</param>
        void Send(int to, byte[] message);
        /// <summary>The game stops all messages as its loading page opens, out and in, until the level is there.</summary>
        void Hear(bool on);
    }

    /// <summary>
    /// Where maps come from: the player's own folder, and the private server. They are all on the board, and the other
    /// players can get them from this one.
    /// </summary>
    public interface IMapSource
    {
        /// <summary>What it has now; asked about once a second, so it must be quick. Best the same collection as long as nothing changed.</summary>
        IReadOnlyList<MapOffer> List();
        /// <returns>Null when it isn't there (yet).</returns>
        MapPack Get(string hash);
        /// <summary>Everybody on this server has the same: not a map of this player.</summary>
        bool Remote => false;
        /// <summary>It isn't here yet, but the source is getting it by itself.</summary>
        bool Coming(string hash) => false;
        /// <summary>What players voted for or are waiting for, the most urgent first. May have what this source doesn't know.</summary>
        void Want(IReadOnlyList<string> hashes) { }
    }

    /// <summary>Gets the furniture of the game's other maps ready for a map.</summary>
    public interface IShelf
    {
        void Begin(MapData map);
        /// <param name="missing">When it is ready: the ids of what can't be had on this PC.</param>
        /// <returns>From 0 to 100; 100 is ready.</returns>
        int Step(out List<string> missing);
        void Stop();
    }

    /// <summary>What all players agreed on: the same map, and which things everybody leaves out because somebody hasn't got them.</summary>
    public sealed record Agreement(int Number, MapPack Pack, IReadOnlyList<string> LeaveOut);

    /// <summary>
    /// The table with custom maps in the lobby: which maps the players have, who votes for which, and getting everybody
    /// ready before the match starts. Everything that matters is told again until the other side answers, so a lost,
    /// late or doubled message does no harm. The host decides which map is played and when; the others only follow the
    /// host of this moment. It doesn't know Unity or Photon. How it works: Tools/HOW-BOARD.md
    /// </summary>
    public sealed class MapTable
    {
        private const double Often = 3, Soon = 0.2, Again = 1, NoMod = 8, Patience = 100;

        /// <summary>Lets a player send this much, and forgets the rest: nobody can keep this PC busy.</summary>
        private sealed class Tap
        {
            private double _left = 120, _at;
            public bool Take(double now, double cost)
            {
                _left = Math.Min(120, _left + (now - _at) * 40);
                _at = now;
                if (_left < cost) return false;
                _left -= cost;
                return true;
            }
        }

        private sealed class Peer
        {
            public readonly Tap Tap = new();
            public double Since, AskedAt = double.NegativeInfinity, ProgressAt;
            public bool Known;
            public byte Protocol;
            public string Mod = "";
            public ulong Catalogue;
            public int Listed = -1, Newest = -1; // which list of maps is here, and which one the player has
            public List<MapOffer> Offers = new();
            public List<string> Votes = new();
            public int Match, Percent, Round;
            public Stage Step;
            public List<string> Missing;
        }

        /// <summary>The map that everybody is getting ready for, as seen from this PC.</summary>
        private sealed class Match
        {
            public int Number, Round;
            public MapOffer Map;
            public Stage Step = Stage.Getting;
            public int Percent;
            public List<string> Missing, LeaveOut;
            public bool Agreed, Opened;
            public double Since, ToldAt = double.NegativeInfinity, ChangedAt;
            public string Problem;
        }

        private readonly IRoom _room;
        private readonly IShelf _shelf;
        private readonly IMapSource[] _sources;
        private readonly string _mod;
        private readonly Random _random;
        private readonly MapFetch _fetch = new();
        private readonly Dictionary<int, Peer> _peers = new();
        private readonly HashSet<string> _votes = new();
        private readonly IReadOnlyList<MapOffer>[] _lists; // the last answer of each source
        private readonly List<(MapOffer map, bool remote)> _own = new(); // on this PC
        private List<MapOffer> _told = new(); // the part of it that the others hear about
        private Match _match;

        // Made again only when something changed, as there can be hundreds of maps.
        private sealed class Known { public MapOffer Map; public bool Own, Remote; public readonly List<int> Owners = new(); }
        private readonly Dictionary<string, Known> _known = new();
        private readonly List<Known> _order = new(); // as on the board
        private List<Card> _cards;
        private List<(MapOffer map, List<int> owners)> _missing = new();
        private List<string> _wanted = new();
        private bool _stale = true, _choose = true;
        private int _planned = -1;


        private int _listed, _last, _cancelled, _host;
        private double _now, _toldAt = double.NegativeInfinity, _listedAt = double.NegativeInfinity;
        private bool _tell = true, _launch;

        // After building.
        private (int number, ulong ids, ulong house)? _built;
        private double _builtAt, _builtTold, _heardAt;
        private readonly HashSet<int> _compared = new();

        /// <summary>For the log and the players: something that went wrong or was stopped.</summary>
        public Action<string> Tell = _ => { };
        /// <summary>A line about whether another player built the same house, and whether that is right.</summary>
        public Action<bool, string> Compared = (_, _) => { };

        /// <summary>Goes up when a list, vote or map on the table changed.</summary>
        public int Version { get; private set; }
        /// <summary>What was agreed for the match that is about to start; null: nothing.</summary>
        public Agreement Agreed { get; private set; }
        public bool IsHost => _room.Host == _room.Me;
        /// <summary>Everybody is being made ready.</summary>
        public bool Busy => _match != null && !_launch;
        /// <summary>The map that everybody is getting ready for, once it is here.</summary>
        public MapPack Chosen => _match == null ? null : Find(_match.Map.Hash);

        /// <param name="mod">The version; players with another one can't take part, as they could build another house.</param>
        public MapTable(IRoom room, IShelf shelf, string mod, Random random, params IMapSource[] sources)
        {
            (_room, _shelf, _mod, _random, _sources) = (room, shelf, mod, random, sources);
            _lists = new IReadOnlyList<MapOffer>[sources.Length];
            _host = room.Host;
            _fetch.Ask = (to, hash, pieces) => _room.Send(to, Wire.Write(Kind.Want, w => { Wire.Write(w, hash); Wire.Write(w, pieces, w.Write); }));
        }

        // ── What is on the table ────────────────────────────────────────────────

        /// <param name="Owners">The names of who has it, this player first.</param>
        /// <param name="Map">Null as long as it isn't here.</param>
        public sealed record Card(MapOffer Offer, List<string> Owners, int Votes, bool Mine, MapData Map, int Percent)
        {
            /// <summary>From the private server, and not one that this player published.</summary>
            public bool FromServer { get; init; }
        }

        /// <summary>This player's own maps first, then those of the others, then those of the server; each map once. The same list as long as nothing changed.</summary>
        public List<Card> Cards()
        {
            Index();
            if (_cards != null) return _cards;
            Dictionary<string, int> votes = Tally();
            var onlyMe = new List<string> { _room.NameOf(_room.Me) };
            _cards = new List<Card>(_order.Count);
            foreach (Known k in _order)
            {
                MapPack pack = Find(k.Map.Hash);
                _cards.Add(new Card(k.Map, k.Own && k.Owners.Count == 1 ? onlyMe : k.Owners.ConvertAll(_room.NameOf), votes.GetValueOrDefault(k.Map.Hash), _votes.Contains(k.Map.Hash), pack?.Map, pack != null ? 100 : _fetch.Percent(k.Map.Hash)) { FromServer = k.Remote });
            }
            return _cards;
        }

        /// <summary>Which maps there are and who has them.</summary>
        private void Index()
        {
            if (!_stale) return;
            (_stale, _cards) = (false, null);
            _known.Clear();
            Known Add(MapOffer map, int owner)
            {
                if (!_known.TryGetValue(map.Hash, out Known k)) _known[map.Hash] = k = new Known { Map = map };
                k.Owners.Add(owner);
                return k;
            }
            foreach (var (map, remote) in _own) { Known k = Add(map, _room.Me); (k.Own, k.Remote) = (true, remote); }
            foreach (var (player, p) in _peers.Where(p => Fits(p.Value)).OrderBy(p => p.Key == _room.Host ? 0 : p.Key))
                foreach (MapOffer map in p.Offers) Add(map, player);
            foreach (Known k in _known.Values) if (!k.Own) k.Remote = Coming(k.Map.Hash);
            _order.Clear();
            _order.AddRange(_known.Values.OrderBy(k => k.Remote ? 2 : k.Own ? 0 : 1));
        }

        /// <summary>The votes of everybody for each map.</summary>
        private Dictionary<string, int> Tally()
        {
            var votes = new Dictionary<string, int>();
            foreach (string v in _votes) votes[v] = 1;
            foreach (Peer p in _peers.Values)
                if (Fits(p)) foreach (string v in p.Votes) votes[v] = votes.GetValueOrDefault(v) + 1;
            return votes;
        }

        private MapPack Find(string hash)
        {
            foreach (IMapSource source in _sources) if (source.Get(hash) is { } pack) return pack;
            return _fetch.Get(hash);
        }

        private bool Coming(string hash)
        {
            foreach (IMapSource source in _sources) if (source.Coming(hash)) return true;
            return false;
        }

        public int MyVotes => _votes.Count;
        public int AllVotes => _votes.Concat(_peers.Values.Where(Fits).SelectMany(p => p.Votes)).Distinct().Count();

        public void Vote(string hash, bool on)
        {
            Index();
            if (Busy || on && (_votes.Count >= Wire.MostVotes || !_known.ContainsKey(hash))) return;
            if (on ? _votes.Add(hash) : _votes.Remove(hash)) Voted();
        }

        /// <summary>As the game does when another contract is chosen for everybody.</summary>
        public void ForgetVotes() { if (_votes.Count == 0) return; _votes.Clear(); Voted(); }

        private void Voted() { (_choose, _cards) = (true, null); Changed(); }
        private void Changed() { _tell = true; Version++; }

        // ── Who can take part ───────────────────────────────────────────────────

        private bool Fits(Peer p) => p.Known && p.Protocol == Wire.Protocol && p.Mod == _mod && p.Catalogue == MapPack.Catalogue;

        /// <returns>Why a custom map can't be played with these players; null when it can.</returns>
        public string Obstacle()
        {
            foreach (int player in _room.Players)
            {
                if (player == _room.Me) continue;
                string name = _room.NameOf(player);
                if (!_peers.TryGetValue(player, out Peer p) || !p.Known)
                    return p != null && _now - p.Since > NoMod ? $"{name} doesn't have the Map Maker mod" : $"Waiting to hear from {name}...";
                if (p.Mod != _mod || p.Protocol != Wire.Protocol) return $"{name} has Map Maker {p.Mod}, you have {_mod}";
                if (p.Catalogue != MapPack.Catalogue) return $"{name} has another list of furniture";
            }
            return null;
        }

        // ── The host: start with a custom map ───────────────────────────────────

        /// <summary>The map with the most votes, or one of them; gets everybody ready for it. Ask <see cref="Launch"/> when that is done.</summary>
        /// <returns>Why it can't; null when it began.</returns>
        public string Begin()
        {
            if (!IsHost) return "Only the host can start";
            if (Busy) return "Everybody is already getting ready";
            if (Obstacle() is { } why) return why;
            Index();
            var offers = Tally().Where(v => _known.ContainsKey(v.Key)).Select(v => (offer: _known[v.Key].Map, votes: v.Value)).OrderBy(o => o.offer.Hash, StringComparer.Ordinal).ToList();
            if (offers.Count == 0) return AllVotes > 0 ? "The custom map with the votes isn't known here yet; try again in a moment" : "Nobody voted for one of the custom maps";
            int most = offers.Max(o => o.votes);
            var best = offers.Where(o => o.votes == most).ToList();
            Start(++_last, best[_random.Next(best.Count)].offer);
            return null;
        }

        /// <summary>For the player; empty when nothing is going on.</summary>
        public string Status
        {
            get
            {
                if (_match == null) return "";
                string map = $"\"{_match.Map.Name}\"";
                if (!IsHost) return _match.Step switch
                {
                    Stage.Getting => $"Getting {map}: {_match.Percent}%",
                    Stage.Shelving => $"Getting the furniture of {map}: {_match.Percent}%",
                    Stage.Failed => $"{map} can't be played here: {_match.Problem}",
                    _ => $"Ready for {map}, waiting for the others"
                };
                int all = _room.Players.Count, have = _room.Players.Count(p => StepOf(p) is Stage.Shelving or Stage.Ready), ready = _room.Players.Count(p => StepOf(p) == Stage.Ready);
                string slow = string.Join(", ", _room.Players.Where(p => StepOf(p) != Stage.Ready).Take(4).Select(p => $"{_room.NameOf(p)} {PercentOf(p)}%"));
                return have < all ? $"{map}: {have} of {all} players have the map ({slow})" : ready < all ? $"{map}: {ready} of {all} players have all furniture ({slow})" : $"{map}: everybody is ready";
            }
        }

        private Stage StepOf(int player) => player == _room.Me ? _match.Step : _peers.TryGetValue(player, out Peer p) && p.Match == _match.Number ? p.Step : Stage.None;
        private int PercentOf(int player) => player == _room.Me ? _match.Percent : _peers.TryGetValue(player, out Peer p) && p.Match == _match.Number ? p.Percent : 0;

        /// <summary>The host: every player has the map itself, so the game may open its loading page; the furniture comes behind it. Once.</summary>
        public bool Open()
        {
            if (_match == null || !IsHost || _match.Opened || !_room.Players.All(p => StepOf(p) is Stage.Shelving or Stage.Ready)) return false;
            return _match.Opened = true;
        }

        /// <summary>How far the slowest player is with the furniture, 0 to 100.</summary>
        public int Percent => _match == null ? 100 : _room.Players.Min(PercentOf);

        /// <summary>The host: everybody is ready and knows what is played. Once.</summary>
        public bool Launch() { bool now = _launch; _launch = false; return now; }

        /// <summary>The host stops getting ready, or the start went wrong after all.</summary>
        public void Cancel(string why)
        {
            if (_match == null) return;
            if (IsHost) _room.Send(0, Wire.Write(Kind.Cancel, w => { w.Write(_match.Number); w.Write(why); }));
            End(why);
        }

        private void End(string why)
        {
            _shelf.Stop();
            (_match, Agreed, _launch) = (null, null, false);
            Changed();
            if (!string.IsNullOrEmpty(why)) Tell(why);
        }

        private void Start(int number, MapOffer map)
        {
            if (_match != null) _shelf.Stop();
            (_match, Agreed, _launch) = (new Match { Number = number, Map = map, Since = _now, ChangedAt = _now }, null, false);
            foreach (Peer p in _peers.Values) p.ProgressAt = _now;
            Changed();
        }

        // ── Time ────────────────────────────────────────────────────────────────

        /// <summary>About ten times a second in the lobby.</summary>
        public void Update(double now)
        {
            _now = now;
            if (_match != null) _room.Hear(true); // the loading page waits for what the others say
            People();
            Maps();
            Prepare();
            if (_match != null && IsHost) Lead();
            if (now >= _toldAt + (_tell ? Soon : Often)) TellState();
        }

        private void People()
        {
            foreach (int gone in _peers.Keys.Where(p => !_room.Players.Contains(p)).ToList()) { _peers.Remove(gone); _stale = true; Changed(); }
            foreach (int player in _room.Players)
                if (player != _room.Me && _peers.TryAdd(player, new Peer { Since = _now, ProgressAt = _now })) Changed();
            if (_host == _room.Host) return;
            _host = _room.Host;
            if (_match != null) End("The host left, so the custom map isn't started");
        }

        private void Maps()
        {
            bool look = _now >= _listedAt + Again;
            if (look)
            {
                _listedAt = _now;
                Gather();
            }
            if (_choose) Choose();
            foreach (var (player, p) in _peers)
                if (Fits(p) && p.Listed != p.Newest && _now >= p.AskedAt + Again)
                {
                    p.AskedAt = _now;
                    _room.Send(player, Wire.Write(Kind.AskOffers));
                }
            if (look || _stale)
            {
                Index();
                // A vote for a map of somebody who left counts no more.
                if (_votes.Count > 0 && _votes.RemoveWhere(v => !_known.ContainsKey(v) && !Coming(v)) > 0) Voted();
            }
            if (look || _planned != Version) { Plan(); _planned = Version; }

            string first = _match?.Map.Hash;
            int was = first == null ? 0 : _fetch.Percent(first);
            _fetch.Step(_now, _missing, first != null && Find(first) == null ? first : null);
            if (first != null && _fetch.Percent(first) != was) _tell = true;
        }

        /// <summary>What the sources have now.</summary>
        private void Gather()
        {
            bool news = false;
            for (int n = 0; n < _sources.Length; n++)
            {
                IReadOnlyList<MapOffer> list = _sources[n].List();
                if (ReferenceEquals(list, _lists[n])) continue;
                news |= _lists[n] == null || !list.SequenceEqual(_lists[n]);
                _lists[n] = list;
            }
            if (!news) return;
            _own.Clear();
            var seen = new HashSet<string>();
            for (int n = 0; n < _sources.Length; n++)
                foreach (MapOffer map in _lists[n]) if (seen.Add(map.Hash)) _own.Add((map, _sources[n].Remote));
            _stale = _choose = true;
            Changed();
        }

        /// <summary>The others hear about a few maps only: what this player voted for, then published, then the newest of the server, which they mostly have themselves.</summary>
        private void Choose()
        {
            _choose = false;
            var told = _own.OrderBy(o => _votes.Contains(o.map.Hash) ? 0 : o.remote ? 2 : 1).Take(Wire.MostOffers).Select(o => o.map).ToList();
            if (told.Count == _told.Count && new HashSet<MapOffer>(told).SetEquals(_told)) return;
            _told = told;
            _listed++;
            Changed();
        }

        /// <summary>What to get from the other players, the most wanted first, and what to ask the sources for.</summary>
        private void Plan()
        {
            string first = _match?.Map.Hash;
            Dictionary<string, int> votes = Tally();
            _missing.Clear();
            foreach (Known k in _order)
                // What comes from the server doesn't have to come from a player too, unless somebody waits for it.
                if (!k.Own && k.Map.Hash != first && Find(k.Map.Hash) == null && (votes.ContainsKey(k.Map.Hash) || !Coming(k.Map.Hash))) _missing.Add((k.Map, k.Owners));
            if (votes.Count > 0 && _missing.Count > 1) _missing = _missing.OrderByDescending(m => votes.GetValueOrDefault(m.map.Hash)).ToList();
            if (first != null && Find(first) == null)
            {
                // The host has it for sure once it is that far, also when its maker left.
                var owners = _known.TryGetValue(first, out Known chosen) ? chosen.Owners.Where(o => o != _room.Me).ToList() : new List<int>();
                if (!IsHost && !owners.Contains(_room.Host)) owners.Add(_room.Host);
                _missing.Insert(0, (_match.Map, owners));
            }
            if (votes.Count == 0 && first == null && _wanted.Count == 0) return;
            var wanted = votes.OrderByDescending(v => v.Key == first ? int.MaxValue : v.Value).Select(v => v.Key).ToList();
            if (first != null && !votes.ContainsKey(first)) wanted.Insert(0, first);
            if (wanted.SequenceEqual(_wanted)) return;
            _wanted = wanted;
            foreach (IMapSource source in _sources) source.Want(wanted);
        }

        /// <summary>Every player, also the host: get the map, then its furniture.</summary>
        private void Prepare()
        {
            if (_match == null) return;
            var before = (_match.Step, _match.Percent);
            if (_match.Step == Stage.Getting)
            {
                _match.Percent = _fetch.Percent(_match.Map.Hash);
                if (Find(_match.Map.Hash) is { } pack)
                    try { _shelf.Begin(pack.Map); (_match.Step, _match.Percent) = (Stage.Shelving, 0); }
                    catch (Exception ex) { (_match.Step, _match.Problem) = (Stage.Failed, ex.Message); }
            }
            else if (_match.Step == Stage.Shelving)
                try
                {
                    _match.Percent = _shelf.Step(out List<string> missing);
                    if (_match.Percent >= 100) (_match.Step, _match.Percent, _match.Missing) = (Stage.Ready, 100, (missing ?? new List<string>()).Take(Wire.MostIds).ToList());
                }
                catch (Exception ex) { (_match.Step, _match.Problem) = (Stage.Failed, ex.Message); }
            if (before != (_match.Step, _match.Percent)) { _match.ChangedAt = _now; Changed(); }
            if (IsHost) return;
            if (_match.Step == Stage.Ready && _now >= _match.ToldAt + Again)
            {
                _match.ToldAt = _now;
                _room.Send(_room.Host, Wire.Write(Kind.Ready, w => { w.Write(_match.Number); Wire.Write(w, _match.Missing, w.Write); }));
            }
        }

        private void Lead()
        {
            if (_launch) return;
            if (Obstacle() is { } why && !why.StartsWith("Waiting")) { Cancel(why); return; }
            if (_match.Step == Stage.Failed) { Cancel($"\"{_match.Map.Name}\" can't be played: {_match.Problem}"); return; }
            if (_match.Step != Stage.Ready && _now - _match.ChangedAt > Patience) { Cancel("Getting the map ready takes too long"); return; }
            var others = _room.Players.Where(p => p != _room.Me).Select(p => (player: p, peer: _peers[p])).ToList();
            foreach (var (player, p) in others)
            {
                bool here = p.Match == _match.Number;
                if (here && p.Step == Stage.Failed) { Cancel($"{_room.NameOf(player)} can't play \"{_match.Map.Name}\""); return; }
                if (!(here && p.Step == Stage.Ready) && _now - p.ProgressAt > Patience) { Cancel($"{_room.NameOf(player)} isn't ready after {Patience:0} seconds"); return; }
            }
            bool ready = _match.Step == Stage.Ready && others.All(o => o.peer.Match == _match.Number && o.peer.Missing != null);
            if (ready)
            {
                // What one of them hasn't got, everybody leaves out: the things after it would get other network numbers.
                var without = others.SelectMany(o => o.peer.Missing).Concat(_match.Missing).Distinct().OrderBy(id => id, StringComparer.Ordinal).Take(Wire.MostIds).ToList();
                if (_match.LeaveOut == null || !without.SequenceEqual(_match.LeaveOut)) (_match.LeaveOut, _match.Round, _match.ToldAt) = (without, _match.Round + 1, double.NegativeInfinity);
                if (others.All(o => o.peer.Round == _match.Round))
                {
                    (_match.Agreed, _launch) = (true, true);
                    Agreed = new Agreement(_match.Number, Find(_match.Map.Hash), _match.LeaveOut);
                    Version++;
                    return;
                }
            }
            if (_now < _match.ToldAt + Again) return;
            _match.ToldAt = _now;
            _room.Send(0, Wire.Write(Kind.Prepare, w => { w.Write(_match.Number); Wire.Write(w, _match.Map); }));
            if (ready) _room.Send(0, Wire.Write(Kind.Go, w => { w.Write(_match.Number); w.Write(_match.Round); Wire.Write(w, _match.LeaveOut, w.Write); }));
        }

        private void TellState()
        {
            (_toldAt, _tell) = (_now, false);
            if (_room.Players.Count < 2) return;
            _room.Send(0, Wire.Write(Kind.State, w =>
            {
                w.Write(Wire.Protocol);
                w.Write(_mod);
                w.Write(MapPack.Catalogue);
                w.Write(_listed);
                Wire.Write(w, _votes, v => Wire.Write(w, v));
                w.Write(_match?.Number ?? 0);
                w.Write((byte)(_match?.Step ?? Stage.None));
                w.Write(_match?.Percent ?? 0);
            }));
        }

        // ── What the others say ─────────────────────────────────────────────────

        public void Receive(double now, int from, byte[] message)
        {
            _now = now;
            if (from == _room.Me || !_room.Players.Contains(from)) return;
            if (!_peers.TryGetValue(from, out Peer p)) _peers[from] = p = new Peer { Since = now, ProgressAt = now };
            try
            {
                var r = new Wire(message);
                Kind kind = r.Kind();
                if (kind == Kind.Chunk)
                {
                    string hash = r.Hash();
                    int piece = r.Int(0, Wire.MostChunks);
                    // What was asked for may come as fast as it can.
                    if (!_fetch.Wants(from, hash, piece)) { p.Tap.Take(now, 1); return; }
                    byte[] bytes = r.Bytes(Wire.ChunkSize);
                    r.End();
                    _fetch.Piece(now, from, hash, piece, bytes);
                    if (_fetch.Get(hash) != null) { _cards = null; Version++; }
                    return;
                }
                if (!p.Tap.Take(now, 1)) return;
                Read(kind, r, from, p);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or ArgumentException) { p.Tap.Take(now, 10); }
        }

        private void Read(Kind kind, Wire r, int from, Peer p)
        {
            bool host = from == _room.Host;
            switch (kind)
            {
                case Kind.State:
                {
                    byte protocol = r.Byte();
                    string mod = r.Text("?");
                    bool fitted = Fits(p);
                    if (protocol != Wire.Protocol) { _stale = true; (p.Known, p.Protocol, p.Mod) = (true, protocol, mod); Version++; return; } // the rest may look different
                    ulong catalogue = r.Long();
                    int newest = r.Int(0, int.MaxValue);
                    List<string> votes = r.List(Wire.MostVotes, r.Hash);
                    int match = r.Int(0, int.MaxValue);
                    var step = (Stage)r.Byte();
                    int percent = r.Int(0, 100);
                    r.End();
                    bool voted = !votes.SequenceEqual(p.Votes), news = !p.Known || voted;
                    if (!p.Known) _tell = true; // somebody new: they know nothing of us either
                    if (match != p.Match) (p.Missing, p.Round) = (null, 0);
                    if (match != p.Match || step != p.Step || percent != p.Percent) { p.ProgressAt = _now; news = true; }
                    (p.Known, p.Protocol, p.Mod, p.Catalogue, p.Newest, p.Votes, p.Match, p.Step, p.Percent) = (true, protocol, mod, catalogue, newest, votes.Distinct().ToList(), match, step, percent);
                    if (Fits(p) != fitted) _stale = news = true;
                    if (voted) _cards = null;
                    if (news) Version++;
                    // The host's word that it is over may have been lost.
                    if (host && _match != null && !IsHost && match != _match.Number && Agreed == null && _now > _match.Since + 2) End("The host stopped the start of the custom map");
                    return;
                }
                case Kind.AskOffers:
                    r.End();
                    if (!p.Tap.Take(_now, 5)) return;
                    _room.Send(from, Wire.Write(Kind.Offers, w => { w.Write(_listed); Wire.Write(w, _told, o => Wire.Write(w, o)); }));
                    return;
                case Kind.Offers:
                {
                    int listed = r.Int(0, int.MaxValue);
                    List<MapOffer> offers = r.List(Wire.MostOffers, r.Offer);
                    r.End();
                    (p.Listed, p.Offers) = (listed, offers.GroupBy(o => o.Hash).Select(g => g.First()).ToList());
                    _stale = true;
                    p.Newest = Math.Max(p.Newest, listed);
                    Version++;
                    return;
                }
                case Kind.Want:
                {
                    string hash = r.Hash();
                    List<int> pieces = r.List(Wire.MostAtOnce, () => r.Int(0, Wire.MostChunks));
                    r.End();
                    if (Find(hash) is not { } pack) return;
                    foreach (int piece in pieces.Distinct())
                    {
                        int at = piece * Wire.ChunkSize;
                        if (at >= pack.Bytes.Length || !p.Tap.Take(_now, 1)) continue;
                        byte[] part = pack.Bytes[at..Math.Min(pack.Bytes.Length, at + Wire.ChunkSize)];
                        _room.Send(from, Wire.Write(Kind.Chunk, w => { Wire.Write(w, hash); w.Write(piece); w.Write(part.Length); w.Write(part); }));
                    }
                    return;
                }
                case Kind.Prepare:
                {
                    int number = r.Int(1, int.MaxValue - 1);
                    MapOffer map = r.Offer();
                    r.End();
                    if (!host || IsHost || number < _last || number == _cancelled || _match?.Number == number) return;
                    _last = number;
                    Start(number, map);
                    return;
                }
                case Kind.Ready:
                {
                    int number = r.Int(1, int.MaxValue);
                    List<string> missing = r.List(Wire.MostIds, () => r.Text());
                    r.End();
                    if (!IsHost || _match?.Number != number || p.Missing != null) return;
                    (p.Match, p.Step, p.Percent, p.Missing, p.ProgressAt) = (number, Stage.Ready, 100, missing.Where(id => Catalog.Get(id) != null || Doors.Get(id) != null || Windows.Find(id) != null || SwitchStyles.Assets.Concat(BreakerStyles.Assets).Any(a => a.Id == id) || IsLook(id)).ToList(), _now);
                    Version++;
                    return;
                }
                case Kind.Go:
                {
                    int number = r.Int(1, int.MaxValue), round = r.Int(1, int.MaxValue);
                    List<string> without = r.List(Wire.MostIds, () => r.Text());
                    r.End();
                    if (!host || IsHost || _match?.Number != number || _match.Step != Stage.Ready || round < _match.Round) return;
                    (_match.Agreed, _match.Round) = (true, round);
                    Agreed = new Agreement(number, Find(_match.Map.Hash), without);
                    Version++;
                    _room.Send(from, Wire.Write(Kind.GoOk, w => { w.Write(number); w.Write(round); }));
                    return;
                }
                case Kind.GoOk:
                {
                    int number = r.Int(1, int.MaxValue), round = r.Int(1, int.MaxValue);
                    r.End();
                    if (IsHost && _match?.Number == number) p.Round = Math.Max(p.Round, round);
                    return;
                }
                case Kind.Cancel:
                {
                    int number = r.Int(1, int.MaxValue);
                    string why = r.Reason();
                    r.End();
                    if (!host || IsHost || number < _last) return;
                    _cancelled = _last = number;
                    if (_match?.Number == number) End(why);
                    return;
                }
                case Kind.Built:
                {
                    int number = r.Int(1, int.MaxValue);
                    ulong ids = r.Long(), house = r.Long();
                    bool answer = r.Bool();
                    r.End();
                    if (_built is not { } own || own.number != number) return;
                    if (!answer) TellBuilt(from, true); // they came in later
                    _heardAt = _now;
                    if (!_compared.Add(from)) return;
                    Compared(ids == own.ids && house == own.house, ids == own.ids && house == own.house ? $"{_room.NameOf(from)} has the same house and the same network IDs"
                        : $"{_room.NameOf(from)} has {(ids != own.ids ? $"other network IDs ({ids:X16}, here {own.ids:X16})" : "the same network IDs")} and {(house != own.house ? $"another house ({house:X16}, here {own.house:X16})" : "the same house")}");
                    return;
                }
                default: throw new InvalidDataException("kind");
            }
        }

        private static bool IsLook(string id) => Looks.All.Any(l => l.Asset?.Id == id);

        // ── In the match ────────────────────────────────────────────────────────

        /// <summary>
        /// This PC goes to the match: what was agreed is used now, and the votes are done. From here on messages wait again,
        /// or those of a player whose level is there already would come in the lobby and get lost.
        /// </summary>
        public void MatchBegins()
        {
            _room.Hear(false);
            (_match, Agreed, _launch, _built) = (null, null, false, null);
            _votes.Clear();
            (_choose, _cards) = (true, null);
            foreach (Peer p in _peers.Values) (p.Votes, p.Match, p.Step, p.Missing, p.Round) = (new List<string>(), 0, Stage.None, null, 0);
        }

        /// <summary>The house stands. Everybody compares what they made with the others.</summary>
        public void Built(double now, int number, ulong ids, ulong house)
        {
            _built = (number, ids, house);
            _compared.Clear();
            (_builtAt, _builtTold, _heardAt) = (now, double.NegativeInfinity, now);
        }

        /// <summary>Once in a while in a match, instead of <see cref="Update"/>.</summary>
        /// <returns>False when there is nothing left to compare.</returns>
        public bool Compare(double now)
        {
            _now = now;
            if (_built == null) return false;
            var silent = _room.Players.Where(p => p != _room.Me && !_compared.Contains(p)).ToList();
            if (silent.Count == 0)
            {
                if (now < _heardAt + 15) return true; // for who didn't hear the answer
                _built = null;
                return false;
            }
            if (now > _builtAt + 180)
            {
                _built = null;
                Compared(false, $"nothing heard from {string.Join(", ", silent.Select(_room.NameOf))} about the house");
                return false;
            }
            if (now >= _builtTold + 5) { _builtTold = now; TellBuilt(0, false); }
            return true;
        }

        private void TellBuilt(int to, bool answer) => _room.Send(to, Wire.Write(Kind.Built, w => { w.Write(_built.Value.number); w.Write(_built.Value.ids); w.Write(_built.Value.house); w.Write(answer); }));
    }
}
