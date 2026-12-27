using System;
using System.Collections.Generic;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Net
{
    /// <summary>
    /// Gets maps from the other players, one at a time and in pieces, and keeps them. A piece that doesn't come is asked
    /// for again, and after a few times somebody else is asked.
    /// </summary>
    internal sealed class MapFetch
    {
        private const double Patience = 2.5, Rest = 20;
        private const int Together = 4, Tries = 4;
        private const long MostKept = 24L << 20;

        private sealed class Load
        {
            public string Hash;
            public int From, Got, Failed;
            public byte[] Bytes;
            public bool[] Have;
            public double AskedAt = double.NegativeInfinity;
        }

        private readonly Dictionary<string, MapPack> _kept = new();
        private readonly List<string> _order = new(); // oldest first
        private readonly Dictionary<(string, int), double> _notBefore = new();
        private long _size;
        private Load _now;

        /// <summary>Asks a player for some pieces of a map.</summary>
        public Action<int, string, List<int>> Ask;

        public MapPack Get(string hash) => _kept.GetValueOrDefault(hash);
        public int Percent(string hash) => _kept.ContainsKey(hash) ? 100 : _now?.Hash == hash ? 100 * _now.Got / _now.Have.Length : 0;
        public bool Wants(int from, string hash, int piece) => _now != null && _now.From == from && _now.Hash == hash && piece >= 0 && piece < _now.Have.Length && !_now.Have[piece];

        /// <param name="wanted">Most wanted first, with who has each.</param>
        /// <param name="first">This one goes before what is being fetched now.</param>
        public void Step(double now, List<(MapOffer map, List<int> owners)> wanted, string first)
        {
            if (_now != null && first != null && _now.Hash != first && !_kept.ContainsKey(first)) _now = null;
            if (_now != null && !StillThere(wanted)) _now = null; // that player left, or it came from the server
            if (_now == null)
                foreach (var (map, owners) in wanted)
                {
                    if (_kept.ContainsKey(map.Hash) || _size > MostKept / 4 * 3 && map.Hash != first) continue; // enough for the cards
                    int from = owners.FirstOrDefault(o => _notBefore.GetValueOrDefault((map.Hash, o)) <= now);
                    if (from == 0) continue;
                    _now = new Load { Hash = map.Hash, From = from, Bytes = new byte[map.Size], Have = new bool[(map.Size + Wire.ChunkSize - 1) / Wire.ChunkSize] };
                    break;
                }
            if (_now == null || now < _now.AskedAt + Patience) return;
            if (_now.AskedAt > 0 && ++_now.Failed > Tries) { Refuse(now + Rest); return; }
            AskMore(now);
        }

        private bool StillThere(List<(MapOffer map, List<int> owners)> wanted)
        {
            foreach (var (map, owners) in wanted) if (map.Hash == _now.Hash) return owners.Contains(_now.From);
            return false;
        }

        private void AskMore(double now)
        {
            var missing = new List<int>();
            for (int n = 0; n < _now.Have.Length && missing.Count < Together; n++) if (!_now.Have[n]) missing.Add(n);
            _now.AskedAt = now;
            Ask(_now.From, _now.Hash, missing);
        }

        private void Refuse(double until)
        {
            _notBefore[(_now.Hash, _now.From)] = until;
            _now = null;
        }

        public void Piece(double now, int from, string hash, int piece, byte[] bytes)
        {
            if (!Wants(from, hash, piece)) return; // late or twice
            int at = piece * Wire.ChunkSize;
            if (bytes.Length != Math.Min(Wire.ChunkSize, _now.Bytes.Length - at)) { Refuse(double.MaxValue); return; }
            Buffer.BlockCopy(bytes, 0, _now.Bytes, at, bytes.Length);
            _now.Have[piece] = true;
            _now.Got++;
            _now.Failed = 0;
            if (_now.Got < _now.Have.Length) { if (_now.Got % Together == 0) AskMore(now); return; }
            try
            {
                MapPack pack = MapPack.Read(_now.Bytes);
                if (pack.Hash != hash) throw new MapFileException("It is another map");
                Keep(pack);
                _now = null;
            }
            catch (MapFileException) { Refuse(double.MaxValue); } // it won't get better
        }

        private void Keep(MapPack pack)
        {
            _kept[pack.Hash] = pack;
            _order.Add(pack.Hash);
            _size += pack.Bytes.Length;
            while (_size > MostKept && _order.Count > 1)
            {
                _size -= _kept[_order[0]].Bytes.Length;
                _kept.Remove(_order[0]);
                _order.RemoveAt(0);
            }
        }
    }
}
