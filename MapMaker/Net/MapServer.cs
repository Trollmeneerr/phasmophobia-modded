using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MapMaker.Data;

namespace MapMaker.Net
{
    /// <summary>
    /// The maps on the private server, over HTTPS. What the server says is believed as little as what players send:
    /// everything has a limit, and a map is only taken when it is the one that was asked for.
    /// </summary>
    public sealed class MapServer : IMapServer, IDisposable
    {
        public const int MostMaps = 500;
        private const int MostList = 1024 * 1024, MostAnswer = 16 * 1024, MostTag = 200, MostReason = 200;
        private const string Files = "maps/v1/files/", OfPictures = "maps/v1/pictures/";
        private static readonly TimeSpan ConnectTime = TimeSpan.FromSeconds(5), NextAddress = TimeSpan.FromSeconds(2);

        private readonly string _host, _key;
        private readonly Uri _root;
        private readonly TimeSpan _patience;
        private readonly Lazy<HttpClient> _client;
        private readonly Func<byte[], bool> _accepts;
        private string _trouble;

        public string Name { get; }

        /// <summary>Hears why the server couldn't be reached, for the log: only the kind of fault, no address or key. On any thread, and not twice in a row the same.</summary>
        public Action<string> Trouble = _ => { };

        /// <param name="name">address:port</param>
        /// <param name="key">64 hex: what this player's maps are known by. Only sent along to add or remove a map.</param>
        /// <param name="serverKey">What the server knows its password by; null when it isn't known.</param>
        /// <param name="accepts">Whether a certificate is that of the server; null with a Private Server mod from before 0.9.2, which can't tell.</param>
        /// <param name="handler">For tests: instead of the network.</param>
        /// <param name="patience">How long one question may take in all; 20 seconds when left out.</param>
        public MapServer(string name, string key, HttpMessageHandler handler = null, TimeSpan? patience = null, string serverKey = null, Func<byte[], bool> accepts = null)
        {
            int colon = name?.LastIndexOf(':') ?? -1;
            if (colon <= 0 || !ushort.TryParse(name[(colon + 1)..], out ushort port) || port == 0 || Uri.CheckHostName(name[..colon]) == UriHostNameType.Unknown
                || !Uri.TryCreate($"https://{name}/", UriKind.Absolute, out _root)) throw new ArgumentException("This isn't the address of a server");
            _key = HashOf(key) ?? throw new ArgumentException("This isn't a key");
            (Name, _host, _patience) = (name, name[..colon], patience ?? TimeSpan.FromSeconds(20));
            _accepts = accepts;
            _client = new Lazy<HttpClient>(() =>
            {
                var client = new HttpClient(handler ?? Network()) { Timeout = Timeout.InfiniteTimeSpan }; // the time is kept in Ask, with the reading of the answer
                if (serverKey != null) client.DefaultRequestHeaders.Add("X-Server-Key", serverKey);
                return client;
            });
        }

        public void Dispose() { if (_client.IsValueCreated) _client.Value.Dispose(); }

        // ── The connection ──────────────────────────────────────────────────────

        private SocketsHttpHandler Network() => new()
        {
            UseProxy = false, AllowAutoRedirect = false, UseCookies = false, ActivityHeadersPropagator = null,
            MaxConnectionsPerServer = 3, ConnectTimeout = ConnectTime, PooledConnectionIdleTimeout = TimeSpan.FromSeconds(15),
            MaxResponseHeadersLength = 16, MaxResponseDrainSize = 0,
            // The server makes its own certificate, which nobody vouches for: the Private Server mod knows which one it is.
            SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = IsServer },
            ConnectCallback = Connect
        };

        private bool IsServer(object connection, X509Certificate certificate, X509Chain chain, SslPolicyErrors errors) =>
            certificate != null && connection is SslStream to && string.Equals(to.TargetHostName, _root.IdnHost, StringComparison.OrdinalIgnoreCase)
            && (_accepts == null || _accepts(certificate.GetRawCertData()));

        /// <summary>
        /// The Private Server mod only lets through the addresses that it saw an ordinary lookup of its server give; of the kind .NET
        /// uses here by itself it can't see the outcome. So the lookup is an ordinary one, with the name as that mod knows it.
        /// </summary>
        private async ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken stop)
        {
            IPAddress[] found = await Task.Run(() => Dns.GetHostAddresses(_host), stop).WaitAsync(stop).ConfigureAwait(false);
            IPAddress[] all = found.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ToArray();
            for (int n = 0; n < all.Length; n++)
            {
                var socket = new Socket(all[n].AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                bool last = n == all.Length - 1;
                if (!last) limit.CancelAfter(NextAddress);
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(all[n], _root.Port), limit.Token).ConfigureAwait(false);
                    return new NetworkStream(socket, true);
                }
                catch (Exception ex)
                {
                    socket.Dispose();
                    if (last || stop.IsCancellationRequested || ex is not (SocketException or OperationCanceledException)) throw;
                }
            }
            throw new SocketException((int)SocketError.HostNotFound);
        }

        /// <summary>One question and its answer, on another thread. Everything that goes wrong becomes a <see cref="MapServerException"/>.</summary>
        private Task<T> Ask<T>(HttpMethod how, string path, Action<HttpRequestMessage> add, Func<HttpResponseMessage, CancellationToken, Task<T>> read, CancellationToken stop, int slower = 1) => Task.Run(async () =>
        {
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
                limit.CancelAfter(_patience * slower);
                using var question = new HttpRequestMessage(how, new Uri(_root, path));
                add?.Invoke(question);
                using HttpResponseMessage answer = await _client.Value.SendAsync(question, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
                return await read(answer, limit.Token).ConfigureAwait(false);
            }
            catch (MapServerException) { throw; }
            catch (Exception) when (stop.IsCancellationRequested) { throw new OperationCanceledException(stop); }
            catch (OperationCanceledException) { throw Offline("no answer in time", "The server doesn't answer"); }
            catch (Exception ex) { throw Offline(KindOf(ex), "The server can't be reached"); }
        });

        private MapServerException Offline(string kind, string message)
        {
            if (Interlocked.Exchange(ref _trouble, kind) != kind) Trouble(kind);
            return new MapServerException(ServerProblem.Offline, message);
        }

        private static string KindOf(Exception ex)
        {
            while (ex.InnerException != null && ex is not SocketException) ex = ex.InnerException;
            return ex is SocketException socket ? "socket " + socket.SocketErrorCode : ex.GetType().Name;
        }

        /// <summary>Never more than that, whatever length the server gives.</summary>
        private static async Task<byte[]> Body(HttpResponseMessage answer, int most, CancellationToken stop)
        {
            if (answer.Content.Headers.ContentLength > most) throw TooMuch();
            using Stream from = await answer.Content.ReadAsStreamAsync(stop).ConfigureAwait(false);
            using var all = new MemoryStream();
            var part = new byte[16 * 1024];
            for (int n; (n = await from.ReadAsync(part.AsMemory(), stop).ConfigureAwait(false)) > 0;)
            {
                if (all.Length + n > most) throw TooMuch();
                all.Write(part, 0, n);
            }
            return all.ToArray();
        }

        private static MapServerException TooMuch() => new(ServerProblem.Damaged, "The server sent more than it should");
        private static MapServerException Unclear() => new(ServerProblem.Damaged, "The server's answer can't be read");

        /// <summary>Why the server didn't do it, in its own words when it gave any.</summary>
        private async Task<MapServerException> Refusal(HttpResponseMessage answer, CancellationToken stop)
        {
            int status = (int)answer.StatusCode;
            var (problem, message) = status switch
            {
                < 400 => (ServerProblem.Damaged, "The server's answer can't be read"),
                400 => (ServerProblem.Refused, "The server didn't accept the map"),
                401 => (ServerProblem.Refused, "The server doesn't accept your key"),
                403 => (ServerProblem.NotYours, "Somebody else put this map on the server"),
                404 or 405 or 501 => (ServerProblem.TooOld, "The server is too old for custom maps"),
                409 => (ServerProblem.Refused, "The name is already used there, or you have too many maps on the server"),
                413 => (ServerProblem.Refused, "The map is too big for the server"),
                429 => (ServerProblem.Refused, "That was too often; try again later"),
                507 => (ServerProblem.Refused, "The server is full"),
                408 or 502 or 503 or 504 => (ServerProblem.Offline, "The server isn't available now"),
                _ => (ServerProblem.Refused, "Something went wrong on the server")
            };
            if (status < 400 || problem == ServerProblem.TooOld) return new MapServerException(problem, message);
            string own = null;
            bool nameYours = false;
            try
            {
                using JsonDocument text = Parse(await Body(answer, MostAnswer, stop).ConfigureAwait(false));
                own = MapFile.CleanName(TextOf(text.RootElement, "detail"), "", MostReason);
                nameYours = status == 409 && TextOf(text.RootElement, "title") == "NAME_YOURS";
            }
            catch (Exception) when (!stop.IsCancellationRequested) { } // then without its words
            bool shown = !string.IsNullOrEmpty(own) && !own.Contains(_key, StringComparison.OrdinalIgnoreCase) && !own.Contains(_host, StringComparison.OrdinalIgnoreCase);
            return new MapServerException(nameYours ? ServerProblem.NameYours : problem, shown ? own : message);
        }

        // ── What can be asked ───────────────────────────────────────────────────

        public Task<MapList> List(string tag, CancellationToken stop = default)
        {
            tag = TagOf(tag);
            return Ask(HttpMethod.Get, "maps/v1/list", q => { if (tag != null) q.Headers.TryAddWithoutValidation("If-None-Match", tag); }, async (answer, limit) =>
            {
                if (answer.StatusCode == HttpStatusCode.NotModified && tag != null) return null;
                if (answer.StatusCode != HttpStatusCode.OK) throw await Refusal(answer, limit).ConfigureAwait(false);
                string now = answer.Headers.TryGetValues("ETag", out var tags) ? TagOf(tags.FirstOrDefault()) : null;
                return new MapList(now, Offers(await Body(answer, MostList, limit).ConfigureAwait(false)));
            }, stop);
        }

        public Task<IReadOnlyList<MapOffer>> Mine(CancellationToken stop = default) =>
            Ask<IReadOnlyList<MapOffer>>(HttpMethod.Get, "maps/v1/mine", q => q.Headers.Add("X-Map-Key", _key), async (answer, limit) =>
                answer.StatusCode == HttpStatusCode.OK ? Offers(await Body(answer, MostList, limit).ConfigureAwait(false)) : throw await Refusal(answer, limit).ConfigureAwait(false), stop);

        public Task<MapPack> Download(string hash, CancellationToken stop = default)
        {
            string asked = HashOf(hash);
            if (asked == null) return Task.FromException<MapPack>(NoMap());
            return Ask(HttpMethod.Get, Files + asked, null, async (answer, limit) =>
            {
                if (answer.StatusCode == HttpStatusCode.NotFound) throw new MapServerException(ServerProblem.Gone, "The map isn't on the server any more");
                if (answer.StatusCode != HttpStatusCode.OK) throw await Refusal(answer, limit).ConfigureAwait(false);
                byte[] bytes = await Body(answer, MapPack.MaxPacked, limit).ConfigureAwait(false);
                MapPack pack;
                try { pack = MapPack.Read(bytes); }
                catch (MapFileException ex) { throw new MapServerException(ServerProblem.Damaged, ex.Message); }
                catch (Exception) { throw new MapServerException(ServerProblem.Damaged, "The map on the server is damaged"); }
                if (pack.Hash != asked) throw new MapServerException(ServerProblem.Damaged, "The server sent another map");
                // Also with an older furniture list it stays as it is. Packing it again, as with the player's own maps, could give it another
                // hash and size than all players know it by; and the map in it has already been read by the rules of this Map Maker.
                return pack;
            }, stop);
        }

        public Task<bool> Upload(MapPack pack, string replaces, bool over = false, CancellationToken stop = default)
        {
            string hash = HashOf(pack?.Hash), old = HashOf(replaces);
            if (hash == null || pack.Bytes == null) return Task.FromException<bool>(NoMap());
            return Ask(HttpMethod.Put, Files + hash, q =>
            {
                q.Headers.Add("X-Map-Key", _key);
                if (old != null && old != hash) q.Headers.Add("X-Map-Replaces", old);
                if (over) q.Headers.Add("X-Map-Over", "1");
                q.Content = new ByteArrayContent(pack.Bytes);
                q.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            }, async (answer, limit) =>
            {
                if (answer.StatusCode != HttpStatusCode.OK) throw await Refusal(answer, limit).ConfigureAwait(false);
                using JsonDocument text = Parse(await Body(answer, MostAnswer, limit).ConfigureAwait(false));
                if (HashOf(TextOf(text.RootElement, "hash")) != hash || !text.RootElement.TryGetProperty("yours", out JsonElement yours) || yours.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw Unclear();
                return yours.GetBoolean();
            }, stop);
        }

        public Task Remove(string hash, CancellationToken stop = default)
        {
            string asked = HashOf(hash);
            if (asked == null) return Task.FromException(NoMap());
            return Ask(HttpMethod.Delete, Files + asked, q => q.Headers.Add("X-Map-Key", _key), async (answer, limit) =>
                answer.IsSuccessStatusCode || answer.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone ? true : throw await Refusal(answer, limit).ConfigureAwait(false), stop);
        }

        /// <summary>Pictures are larger than maps.</summary>
        private const int Slower = 3;
        private static string PathOf(string hash, MapPhoto kind) => $"{OfPictures}{hash}/{kind.ToString().ToLowerInvariant()}";

        public Task<byte[]> Picture(string hash, MapPhoto kind, CancellationToken stop = default)
        {
            string asked = HashOf(hash);
            if (asked == null) return Task.FromException<byte[]>(NoMap());
            return Ask(HttpMethod.Get, PathOf(asked, kind), null, async (answer, limit) =>
            {
                if (answer.StatusCode == HttpStatusCode.NotFound) throw NoPicture();
                return answer.StatusCode == HttpStatusCode.OK ? await Body(answer, MapPictures.MostBytes, limit).ConfigureAwait(false) : throw await Refusal(answer, limit).ConfigureAwait(false);
            }, stop, Slower);
        }

        public Task SendPicture(string hash, MapPhoto kind, byte[] jpg, CancellationToken stop = default)
        {
            string asked = HashOf(hash);
            if (asked == null || jpg == null) return Task.FromException(NoMap());
            return Ask(HttpMethod.Put, PathOf(asked, kind), q =>
            {
                q.Headers.Add("X-Map-Key", _key);
                q.Content = new ByteArrayContent(jpg);
                q.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            }, async (answer, limit) => answer.StatusCode == HttpStatusCode.OK ? true
                : throw (answer.StatusCode == HttpStatusCode.NotFound ? NoPicture() : await Refusal(answer, limit).ConfigureAwait(false)), stop, Slower);
        }

        public Task RemovePicture(string hash, MapPhoto kind, CancellationToken stop = default)
        {
            string asked = HashOf(hash);
            if (asked == null) return Task.FromException(NoMap());
            return Ask(HttpMethod.Delete, PathOf(asked, kind), q => q.Headers.Add("X-Map-Key", _key), async (answer, limit) =>
                answer.IsSuccessStatusCode || answer.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone ? true : throw await Refusal(answer, limit).ConfigureAwait(false), stop);
        }

        private static MapServerException NoPicture() => new(ServerProblem.Gone, "The map or its picture isn't on the server any more");

        private static MapServerException NoMap() => new(ServerProblem.Damaged, "This isn't a map for the server");

        // ── Reading what it says ────────────────────────────────────────────────

        private static JsonDocument Parse(byte[] text)
        {
            JsonDocument read;
            try { read = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 8 }); }
            catch (JsonException) { throw Unclear(); }
            if (read.RootElement.ValueKind == JsonValueKind.Object) return read;
            read.Dispose();
            throw Unclear();
        }

        /// <summary>The good ones, in the order of the server.</summary>
        private static List<MapOffer> Offers(byte[] list)
        {
            using JsonDocument text = Parse(list);
            if (!text.RootElement.TryGetProperty("format", out JsonElement format) || !text.RootElement.TryGetProperty("maps", out JsonElement maps)) throw Unclear();
            if (NumberOf(format) is not 1) throw new MapServerException(ServerProblem.Refused, "The server needs another version of the Map Maker");
            if (maps.ValueKind != JsonValueKind.Array) throw Unclear();
            var all = new List<MapOffer>();
            var known = new HashSet<string>();
            foreach (JsonElement one in maps.EnumerateArray())
            {
                if (OfferOf(one) is { } offer && known.Add(offer.Hash)) all.Add(offer);
                if (all.Count == MostMaps) break;
            }
            return all;
        }

        /// <summary>The same limits as for what players offer, see <see cref="Wire.Offer"/>. Null when it doesn't fit in them.</summary>
        private static MapOffer OfferOf(JsonElement one)
        {
            if (one.ValueKind != JsonValueKind.Object || HashOf(TextOf(one, "hash")) is not { } hash || TextOf(one, "name") is not { } name) return null;
            return Number("rooms", MapFile.MaxRooms) is { } rooms && Number("floors", 20) is { } floors && Number("size", MapPack.MaxPacked) is { } size
                ? new MapOffer(hash, MapFile.CleanName(name, "Map"), MapFile.CleanName(TextOf(one, "maker"), ""), rooms, floors, size) { Pictures = PicturesOf(one) } : null;

            int? Number(string what, int most) => one.TryGetProperty(what, out JsonElement value) && NumberOf(value) is { } n && n >= 1 && n <= most ? n : null;
        }

        /// <summary>Null when the server doesn't speak of pictures at all.</summary>
        private static MapPictures PicturesOf(JsonElement one)
        {
            if (!one.TryGetProperty("pictures", out JsonElement all) || all.ValueKind != JsonValueKind.Object) return null;
            return new MapPictures(MapPictures.Tag(TextOf(all, "cover")), MapPictures.Tag(TextOf(all, "loading")), MapPictures.Tag(TextOf(all, "support")));
        }

        private static int? NumberOf(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) ? n : null;

        /// <summary>Null when there is no such text, or it is damaged.</summary>
        private static string TextOf(JsonElement of, string what)
        {
            if (!of.TryGetProperty(what, out JsonElement value) || value.ValueKind != JsonValueKind.String) return null;
            try { return value.GetString(); }
            catch (InvalidOperationException) { return null; } // half a character
        }

        /// <returns>As everywhere in the Map Maker, in capitals; null when it isn't one.</returns>
        private static string HashOf(string text) => text?.Length == 2 * MapPack.HashBytes && text.All(Uri.IsHexDigit) ? text.ToUpperInvariant() : null;

        private static string TagOf(string text) => text is { Length: <= MostTag } && EntityTagHeaderValue.TryParse(text, out _) ? text : null;
    }
}
