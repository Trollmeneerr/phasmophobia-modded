using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using MapMaker.Data;

namespace MapMaker.Net
{
    public enum ServerProblem { Offline, TooOld, Refused, NotYours, Gone, Damaged, NameYours }

    /// <summary>Something the server couldn't or wouldn't do. The message is for the player.</summary>
    public sealed class MapServerException : Exception
    {
        public ServerProblem Problem { get; }
        public MapServerException(ServerProblem problem, string message) : base(message) => Problem = problem;
    }

    /// <param name="Tag">Give it with the next question; only a changed list is sent then.</param>
    public sealed record MapList(string Tag, IReadOnlyList<MapOffer> Maps);

    /// <summary>
    /// The maps on the private server. Every call works on another thread and throws only <see cref="MapServerException"/>,
    /// or <see cref="OperationCanceledException"/> when it was stopped with the token.
    /// </summary>
    public interface IMapServer
    {
        /// <summary>address:port</summary>
        string Name { get; }
        /// <param name="tag">Of the list that is here, or null.</param>
        /// <returns>Newest first; null when nothing changed.</returns>
        Task<MapList> List(string tag, CancellationToken stop = default);
        /// <summary>Only the maps that this player put there, known by the player's key. An older server is <see cref="ServerProblem.TooOld"/> for this.</summary>
        Task<IReadOnlyList<MapOffer>> Mine(CancellationToken stop = default);
        /// <summary>Checked: it is the map with this hash.</summary>
        Task<MapPack> Download(string hash, CancellationToken stop = default);
        /// <param name="replaces">The hash of the version it takes the place of, or null.</param>
        /// <returns>False: somebody else put exactly this map there, so this player can't take it off.</returns>
        /// <param name="over">Also in the place of all other maps of this player that have its name there; else that is <see cref="ServerProblem.NameYours"/>.</param>
        Task<bool> Upload(MapPack pack, string replaces, bool over = false, CancellationToken stop = default);
        /// <summary>Also fine when it isn't there any more.</summary>
        Task Remove(string hash, CancellationToken stop = default);

        // Its pictures. Only for a map whose Pictures aren't null in a list: other servers don't know these.
        /// <summary>The file as the server gives it; <see cref="ServerProblem.Gone"/> when it hasn't got it.</summary>
        Task<byte[]> Picture(string hash, MapPhoto kind, CancellationToken stop = default) => Task.FromException<byte[]>(new MapServerException(ServerProblem.TooOld, "The server is too old for pictures"));
        /// <summary>In the place of the one that is there. Only for this player's own maps.</summary>
        Task SendPicture(string hash, MapPhoto kind, byte[] jpg, CancellationToken stop = default) => Task.FromException(new MapServerException(ServerProblem.TooOld, "The server is too old for pictures"));
        /// <summary>Also fine when it isn't there any more.</summary>
        Task RemovePicture(string hash, MapPhoto kind, CancellationToken stop = default) => Task.FromException(new MapServerException(ServerProblem.TooOld, "The server is too old for pictures"));
    }
}
