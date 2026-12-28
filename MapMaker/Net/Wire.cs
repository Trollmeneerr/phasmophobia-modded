using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MapMaker.Data;

namespace MapMaker.Net
{
    /// <summary>A map somebody has: enough for its card, and to ask for the map itself.</summary>
    public sealed record MapOffer(string Hash, string Name, string Maker, int Rooms, int Floors, int Size)
    {
        /// <summary>Only in the lists of a server: which pictures it has of this map. Null: it is a server without pictures. Players don't send it to each other.</summary>
        public MapPictures Pictures { get; init; }
    }

    internal enum Kind : byte { State = 1, AskOffers, Offers, Want, Chunk, Prepare, Ready, Go, GoOk, Cancel, Built }

    /// <summary>How far a player is with the map that is about to be played.</summary>
    public enum Stage : byte { None, Getting, Shelving, Ready, Failed }

    /// <summary>
    /// Writes and reads what players send each other. Whatever comes in may be damaged or made to do harm, so every
    /// number and length has a limit, and anything that doesn't fit throws <see cref="InvalidDataException"/>.
    /// </summary>
    internal sealed class Wire
    {
        /// <summary>Goes up when players with an older one can't understand it any more.</summary>
        public const byte Protocol = 1;
        public const int ChunkSize = 8 * 1024, MostChunks = (MapPack.MaxPacked + ChunkSize - 1) / ChunkSize;
        public const int MostOffers = 30, MostVotes = 10, MostIds = MapFile.MaxItems + 100, MostAtOnce = 8, MostBytes = 60 * 1024;

        private readonly BinaryReader _r;
        private readonly int _length;

        public Wire(byte[] message)
        {
            if (message == null || message.Length is 0 or > MostBytes) throw new InvalidDataException("size");
            (_r, _length) = (new BinaryReader(new MemoryStream(message, false), Encoding.UTF8), message.Length);
        }

        public static byte[] Write(Kind kind, Action<BinaryWriter> rest = null)
        {
            using var made = new MemoryStream();
            using (var w = new BinaryWriter(made, Encoding.UTF8, true)) { w.Write((byte)kind); rest?.Invoke(w); }
            return made.ToArray();
        }

        public Kind Kind() => (Kind)Byte();
        public byte Byte() => _r.ReadByte();
        public bool Bool() => _r.ReadByte() != 0;
        public int Int(int least, int most) => _r.ReadInt32() is var n && n >= least && n <= most ? n : throw new InvalidDataException("number");
        public ulong Long() => _r.ReadUInt64();
        public string Text(string fallback = "") => MapFile.CleanName(_r.ReadString(), fallback);

        /// <summary>A longer text, for a reason.</summary>
        public string Reason() => MapFile.CleanName(_r.ReadString(), "", 200);

        public string Hash()
        {
            byte[] hash = _r.ReadBytes(MapPack.HashBytes);
            return hash.Length == MapPack.HashBytes ? Convert.ToHexString(hash) : throw new InvalidDataException("hash");
        }

        public byte[] Bytes(int most)
        {
            int n = Int(1, most);
            byte[] all = _r.ReadBytes(n);
            return all.Length == n ? all : throw new InvalidDataException("bytes");
        }

        public List<T> List<T>(int most, Func<T> one)
        {
            int n = Int(0, most);
            var all = new List<T>(n);
            for (int i = 0; i < n; i++) all.Add(one());
            return all;
        }

        public MapOffer Offer() => new(Hash(), Text("Map"), Text(), Int(1, MapFile.MaxRooms), Int(1, 20), Int(1, MapPack.MaxPacked));

        /// <summary>Nothing may be left: that isn't one of ours.</summary>
        public void End() { if (_r.BaseStream.Position != _length) throw new InvalidDataException("too long"); }

        public static void Write(BinaryWriter w, string hash) => w.Write(Convert.FromHexString(hash));

        public static void Write<T>(BinaryWriter w, IReadOnlyCollection<T> all, Action<T> one)
        {
            w.Write(all.Count);
            foreach (T it in all) one(it);
        }

        public static void Write(BinaryWriter w, MapOffer o)
        {
            Write(w, o.Hash);
            w.Write(o.Name);
            w.Write(o.Maker ?? "");
            w.Write(o.Rooms);
            w.Write(o.Floors);
            w.Write(o.Size);
        }
    }
}
