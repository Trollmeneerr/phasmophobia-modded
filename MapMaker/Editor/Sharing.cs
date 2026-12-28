using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MapMaker.Data;
using MapMaker.Net;

namespace MapMaker.Editor
{
    /// <summary>
    /// Publishing: a frozen copy of a map for the board in the lobby, that also goes to the private server when there is
    /// one. Also giving a published map away as a file, and taking in the ones that were dropped in the folder "shared".
    /// </summary>
    public sealed partial class EditorSession
    {
        /// <summary>Null: there is no folder for them, and then no buttons either.</summary>
        public MapShare Share { get; set; }
        public PublishedMaps Published { get; set; }

#if !OFFLINE
        /// <summary>The private server; null: there is none, and then publishing is only for the board on this PC.</summary>
        public IMapServer Server
        {
            get => _server;
            set { if (ReferenceEquals(_server, value)) return; _server = value; CheckOnline(); }
        }
        /// <summary>What this player put on which server. Without it nothing is uploaded.</summary>
        public Uploads Uploads { get; set; }

#endif
        private sealed class Known
        {
            public object From;
            public PublishState State;
            public string Hash;
#if !OFFLINE
            public Online Online;
            public IMapServer Server;
            public int Version = -1;
#endif
        }

#if !OFFLINE
        private IMapServer _server;
#endif
        private string _maker;
        private Task<MapPack> _publishing;
        private readonly Dictionary<(string name, bool open), Known> _states = new();
#if !OFFLINE
        private bool _uploadsToo; // what is being published
        private readonly List<(Task<Sent> task, bool published)> _sending = new();
        private readonly List<(Task<Removed> task, string name)> _removing = new();
        /// <summary>Asked: put it over the player's other map there with this name?</summary>
        private string _askedOver;

        // The player's maps on the server, and the cards of those that aren't on this PC.
        private IReadOnlyList<MapOffer> _there = Array.Empty<MapOffer>();
        private Task<OnServer> _asking;
        private IMapServer _askingAt;
        private bool _serverTooOld;
        private Task<MapPack> _getting;
        private IMapServer _gettingAt;
        private MapPictures _gettingWith;
        private Task _taking;
        private Task<string> _takingOff;
        private string _askedTakeOff;
        private List<MapCard> _myCards, _myCardsOf;
        private int _myCardsVersion = -1;

#else
        private string _askedTakeOff; // always null: there is no server to take a map off
        private readonly object _getting; // the same: nothing is ever being got

#endif
#if OFFLINE
        private const bool HasServer = false;
#else
        private bool HasServer => _server != null && Uploads != null;
#endif

        /// <summary>For the map that is open. Free to put anywhere.</summary>
        private void PublishButton(Ui ui, float x, float y, float w, float h, int size = 14)
        {
            if (Published == null) return;
            string text = PublishText(out bool can, out string tip);
            if (ui.Button(x, y, w, h, text, text == "Published", can, Align.Middle, 0, size, "share", tip)) PublishClick(text);
        }

        /// <summary>What the button says now, and whether it can be used; null when there is none.</summary>
        private string PublishText(out bool can, out string tip)
        {
            (can, tip) = (false, null);
            if (Published == null) return null;
            Known now = StateOf(Map.Name, Map, _lastText, true);
#if OFFLINE
            string text = _publishing != null ? "Publishing..." : now.State switch { PublishState.No => "Publish", PublishState.Changed => "Publish again", _ => "Published" };
            can = text is "Publish" or "Publish again" && Map.Rooms.Count > 0;
            tip = "The map that is open, as it is now, behind the pin \"Custom maps\" in the lobby";
#else
            string text = _publishing != null ? "Publishing..." : now.Online == Online.Busy ? "Uploading..." : now.State switch
            {
                PublishState.No => "Publish", PublishState.Changed => "Publish again", _ => HasServer && now.Online != Online.Here ? "Upload" : "Published"
            };
            if (text == "Upload" && _askedOver == Map.Name) text = "Replace online";
            can = text is "Replace online" or "Publish" or "Publish again" or "Upload" && Map.Rooms.Count > 0;
            tip = HasServer ? "Everybody on your private server can then get this map, and sees the name that you filled in at \"Your name\"" : "The map that is open, as it is now, behind the pin \"Custom maps\" in the lobby";
#endif
            return text;
        }

        private void PublishClick(string text)
        {
            StopTyping(); // this can give the map another name
#if !OFFLINE
            if (text is "Upload" or "Replace online" && StateOf(Map.Name, Map, _lastText, true).State == PublishState.Published) { Upload(text == "Replace online" && _askedOver == Map.Name); return; }
#endif
            Publish();
        }

        /// <summary>On the start screen, above the player's own maps.</summary>
        private void SharingBar(DrawList d, Ui ui, float x, float y, float w)
        {
            if (Share == null) return;
            _maker ??= MakerName();
            float third = (w - 16f) / 3f;
            TextField(d, ui, "maker", x, y, third, 28f, _maker, "Your name");
            PublishButton(ui, x + third + 8f, y, third, 28f, third < 128f ? 13 : 14);
            if (ui.Button(x + 2f * (third + 8f), y, third, 28f, "Export file", false, _publishing == null && Published != null && StateOf(Map.Name, Map, _lastText, true).State != PublishState.No, Align.Middle, 0, third < 128f ? 13 : 14, "download", "The published map as a file, for somebody else")) { StopTyping(); ExportMap(); }
        }

        /// <summary>On the card of one of the player's own maps: whether it is published, and where. Only drawn when it is.</summary>
        /// <returns>True when it has to go off the board.</returns>
        private bool PublishedMark(DrawList d, Ui ui, string name, MapData map, float x, float y, float w)
        {
            if (Published == null || map == null) return false;
            Known now = StateOf(name, map, map, false);
            if (now.State == PublishState.No) return false;
            bool same = now.State == PublishState.Published;
#if OFFLINE
            string text = same ? "Published" : "Changed since";
            bool good = same;
#else
            string text = !HasServer ? same ? "Published" : "Changed since" : now.Online switch
            {
                Online.Busy => "Uploading...", Online.Older => "Older on server", Online.Here => same ? "On the server" : "Older on server", _ => same ? "Only on this PC" : "Older, only here"
            };
            bool good = same && (!HasServer || now.Online is Online.Here or Online.Busy);
#endif
            d.Fill(x + 8f, y + 8f, w - 104f, 24f, Theme.Glass, Theme.Round);
            d.Text(x + 14f, y + 8f, w - 112f, 24f, Ui.Cut(text, w - 112f, 13, false), 13, good ? Theme.Good : Theme.Warn);
#if OFFLINE
            return ui.Button(x + w - 92f, y + 8f, 84f, 24f, "Unpublish", false, _publishing == null, Align.Middle, 0, 13);
#else
            return ui.Button(x + w - 92f, y + 8f, 84f, 24f, "Unpublish", false, _publishing == null, Align.Middle, 0, 13, null, HasServer ? "Off the board, and off the private server when you put it there. Your map stays." : null);
#endif
        }

        /// <summary>Read from the disk only when the map is another one than the last time.</summary>
        /// <param name="open">The one that is open, and not the one on a card.</param>
        private Known StateOf(string name, MapData map, object from, bool open)
        {
            if (!_states.TryGetValue((name, open), out Known known) || !ReferenceEquals(known.From, from))
            {
                _states[(name, open)] = known = new Known { From = from };
                try { known.State = Published.StateOf(name, map, out known.Hash); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { known.State = PublishState.No; }
            }
#if !OFFLINE
            if (!HasServer) { (known.Online, known.Server) = (Online.No, null); return known; }
            int version = Uploads.Version;
            if (known.Version != version || known.Server != _server) (known.Online, known.Server, known.Version) = (Uploads.Look(_server.Name, name, known.Hash), _server, version);
#endif
            return known;
        }

        private void Publish()
        {
            Cancel();
#if !OFFLINE
            _askedOver = null;
#endif
            if (_findings.Find(f => f.Fault) is { } fault) { Say($"Not yet: {fault.Text}. \"Finish for me\" can add what is missing.", true); return; }
            if (Unsaved && !Save()) return;
            _publishing = Published.Publish(Map);
#if !OFFLINE
            // At once, and not when it is ready: by then the player can have closed the editor.
            if (_uploadsToo = HasServer) _sending.Add((Uploads.Send(_server, Map.Name, _publishing), true));
#endif
        }

#if !OFFLINE
        /// <summary>What was published, exactly as it is on this PC.</summary>
        /// <param name="over">In the place of the player's other map there with this name.</param>
        private void Upload(bool over)
        {
            Cancel();
            _messageTime = 0f; // why it didn't work the last time
            string name = Map.Name;
            _askedOver = null;
            _sending.Add((Uploads.Send(_server, name, Task.Run(() => Published.Load(name)), over), false));
        }

        private void CheckOnline()
        {
            (_there, _myCards, _askedTakeOff, _serverTooOld) = (Array.Empty<MapOffer>(), null, null, false);
            if (!HasServer) return;
            Uploads.Check(_server);
            AskMine();
        }

        // ── The player's maps that are only on the server ───────────────────────

        /// <summary>A picture was taken or removed: the server gets it at once when this map is there.</summary>
        private void PhotosChanged() { if (HasServer) Uploads.ComparePictures(_server); }

        private void AskMine()
        {
            if (HasServer && !_serverTooOld) (_asking, _askingAt) = (Uploads.Mine(_server), _server);
        }

        /// <summary>The maps on this PC, and behind them the ones that are only on the server. Made again only after a change.</summary>
        private List<MapCard> MyCards()
        {
            int version = HasServer ? Uploads.Version : 0;
            if (_myCards != null && ReferenceEquals(_myCardsOf, _ownMaps) && _myCardsVersion == version) return _myCards;
            (_myCards, _myCardsOf, _myCardsVersion) = (new List<MapCard>(_ownMaps), _ownMaps, version);
            if (HasServer)
                foreach (MapOffer map in _there)
                    if (!Uploads.NamesOf(_server.Name, map.Hash).Any(_maps.Exists))
                        _myCards.Add(new MapCard { Name = map.Name, There = map, Done = true, Size = $"{map.Rooms} {(map.Rooms == 1 ? "room" : "rooms")}" });
            return _myCards;
        }

        private void GetBack(MapOffer map)
        {
            if (_getting != null || !HasServer) return;
            _askedTakeOff = null;
            (_getting, _gettingAt, _gettingWith) = (_server.Download(map.Hash), _server, map.Pictures);
            Say($"Getting \"{map.Name}\" from the private server...");
        }

        /// <summary>It is an own map again, under its own name when that is free. What is published next takes its place on the server.</summary>
        private void PutBack(MapPack pack)
        {
            MapData map = MapFile.Copy(pack.Map);
            map.Name = _maps.FreeName(map.Name);
            _maps.Save(map);
            Uploads.Adopt(_gettingAt.Name, map.Name, pack.Hash, _gettingWith);
            Uploads.ComparePictures(_gettingAt); // brings them here too
            // Under another name it has to be published again anyway, and its pictures would come over those of the map that has this name here.
            if (map.Name == pack.Map.Name) _taking = Published?.Take(pack, map.Name);
            _ownMaps = null;
            _states.Clear();
            Say(map.Name == pack.Map.Name ? $"\"{map.Name}\" is back in your maps. Change it and publish it again, and everybody gets the new version."
                : $"It is back in your maps as \"{map.Name}\", as there already was a map with its name.");
        }

        private void TakeOff(MapOffer map)
        {
            if (!HasServer || _takingOff != null) return;
            if (_askedTakeOff != map.Hash)
            {
                _askedTakeOff = map.Hash;
                Say($"\"{map.Name}\" isn't on this PC, so off the server it is gone for good. Click \"Sure?\" to do it.", true);
                return;
            }
            _askedTakeOff = null;
            _takingOff = Uploads.TakeOff(_server, map.Hash);
        }

        private void WatchServer()
        {
            if (_asking is { IsCompleted: true } asked)
            {
                _asking = null;
                if (_askingAt == _server)
                {
                    _serverTooOld = asked.Result.TooOld;
                    if (asked.Result.Maps is { } maps) (_there, _myCards) = (maps, null);
                }
            }
            if (_taking is { IsCompleted: true } taken)
            {
                _taking = null;
                _states.Clear();
                if (taken.Exception?.InnerException is { } ex) Say("It is back, but isn't published on this PC: " + ex.Message, true);
            }
            if (_getting is { IsCompleted: true } got && _taking == null && _publishing == null)
            {
                _getting = null;
                try { PutBack(got.GetAwaiter().GetResult()); }
                catch (Exception ex) { Say("It can't be put back: " + ex.Message, true); }
                AskMine();
            }
            if (_takingOff is { IsCompleted: true } off)
            {
                _takingOff = null;
                if (off.Result != null) Say("It is still on the private server: " + off.Result, true);
                else Say("It is off the private server");
                AskMine();
            }
        }

#else
        // Nothing is ever put anywhere else in this build; the list of maps asks for these.
        private List<MapCard> MyCards() => _ownMaps;
        private void GetBack(MapOffer map) { }
        private void TakeOff(MapOffer map) { }
        private void PhotosChanged() { }
        private void CheckOnline() { }

#endif
        /// <summary>Every frame: what became ready on the other threads.</summary>
        private void WatchPublishing()
        {
#if OFFLINE
            if (_publishing is { IsCompleted: true } done)
            {
                _publishing = null;
                _states.Clear();
                if (done.Exception?.InnerException is { } ex) Say("It can't be published: " + ex.Message, true);
                else Say($"\"{done.Result.Map.Name}\" is published: it is behind the pin \"Custom maps\" in the lobby.");
            }
        }

#else
            WatchServer();
            int waiting = _sending.Count + _removing.Count;
            if (_publishing is { IsCompleted: true } done)
            {
                _publishing = null;
                _states.Clear();
                if (done.Exception?.InnerException is { } ex) Say("It can't be published: " + ex.Message, true);
                else if (!_uploadsToo) Say($"\"{done.Result.Map.Name}\" is published: it is behind the pin \"Custom maps\" in the lobby. Nothing was put on the internet.");
            }
            for (int n = _sending.Count - 1; n >= 0; n--)
                if (_sending[n].task.IsCompleted)
                {
                    var (task, published) = _sending[n];
                    _sending.RemoveAt(n);
                    if (task.Result is { } sent) Tell(sent, published);
                }
            for (int n = _removing.Count - 1; n >= 0; n--)
                if (_removing[n].task.IsCompleted)
                {
                    var (task, name) = _removing[n];
                    _removing.RemoveAt(n);
                    Tell(task.Result, name);
                }
            if (_sending.Count + _removing.Count < waiting) AskMine();
        }

        private void Tell(Sent sent, bool published)
        {
            if (sent.Pack == null) { if (!published) Say("It can't be uploaded: " + sent.Problem, true); return; } // else it was told that it can't be published
            string name = sent.Pack.Map.Name;
            if (sent.NameYours)
            {
                _askedOver = name;
                Say($"You have another map called \"{name}\" on the private server. Give this one another name, or click \"Replace online\" to put it in the place of that one.", true);
            }
            else if (sent.Problem != null) Say($"\"{name}\" is published on this PC, but isn't on the private server: {sent.Problem.TrimEnd('.')}. \"Upload\" tries it again.", true);
            else if (sent.Ours) Say($"\"{name}\" is published: it is on the board of everybody on the private server.");
            else Say($"\"{name}\" is published. Somebody else put exactly this map on the private server before, so you can't take it off there.");
        }

        private void Tell(Removed removed, string name)
        {
            if (removed.Theirs) Say($"\"{name}\" isn't published any more. Somebody else put exactly this map on the private server, so there it stays.");
            else if (removed.OtherKey) Say($"\"{name}\" isn't published any more, but is still on the private server: it was put there with another key. Only the owner of the server can take it off.", true);
            else if (removed.Problem != null) Say($"\"{name}\" is still on the private server: {removed.Problem.TrimEnd('.')}. It is tried again when you open the editor or publish.", true);
            else if (removed.Elsewhere != null) Say($"\"{name}\" is still on the server {removed.Elsewhere}. It goes off when you open the editor while you use that one.", true);
            else if (removed.Was) Say($"\"{name}\" isn't published any more, and is off the private server.");
        }

#endif
        private void Unpublish(string name)
        {
            Published?.Unpublish(name);
            _states.Clear();
#if !OFFLINE
            TakeOffline(name);
#endif
        }

#if !OFFLINE
        private void TakeOffline(string name) { if (Uploads != null) _removing.Add((Uploads.Remove(_server, name), name)); }
#endif

        /// <summary>Its file is written in that second or so, and mustn't get another name or go away then.</summary>
        private bool StillPublishing()
        {
            #if OFFLINE
            if (_publishing == null) return false;
#else
            if (_publishing == null && _taking == null) return false;
#endif
            Say("One moment: a map is being published", true);
            return true;
        }

        /// <summary>An own map got another name, or none any more because it was removed.</summary>
        /// <returns>It was removed here, and is still on the server.</returns>
        private bool PublishedFollows(string name, string to)
        {
            bool stays = false;
            if (Published == null) return false;
            try
            {
                if (to == null)
                {
#if OFFLINE
                    Published.Unpublish(name);
                }
                else Published.Rename(name, to);
            }
#else
                    Published.Unpublish(name);
                    if (_serverTooOld) TakeOffline(name); // it couldn't be found there again
                    else if (Uploads != null)
                    {
                        stays = Uploads.Forget(name, HasServer ? _server.Name : null);
                        AskMine();
                    }
                }
                else { Published.Rename(name, to); Uploads?.Rename(name, to); }
            }
#endif
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say($"The published \"{name}\": {ex.Message}", true); }
            _states.Clear();
            return stays;
        }

        private void TakeInShared()
        {
            if (Share == null) return;
            try
            {
                var (added, problems) = Share.TakeIn();
                if (problems.Count > 0) Say(problems[0], true);
                else if (added.Count > 0) Say(added.Count == 1 ? $"\"{added[0]}\" was added to your maps" : $"{added.Count} shared maps were added to your maps");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say("The folder with shared maps: " + ex.Message, true); }
        }

        private void ExportMap()
        {
            try { Say($"Saved for others, as it was published: {Path.GetFileName(Share.Export(Published.Load(Map.Name)))} in {Share.ForOthers}"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MapFileException) { Say("It can't be exported: " + ex.Message, true); }
        }

        private string MakerName()
        {
            try { return Share.Maker; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
        }

        private void SetMaker(string name)
        {
            try { Share.Maker = name; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say("Your name can't be saved: " + ex.Message, true); }
            _maker = null;
        }
    }
}
