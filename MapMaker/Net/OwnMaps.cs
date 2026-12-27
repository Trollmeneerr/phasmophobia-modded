using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MapMaker.Data;

namespace MapMaker.Net
{
    /// <summary>The maps that this player published, newest first; no others. Reads one file at a time, so that the lobby stays smooth.</summary>
    public sealed class OwnMaps : IMapSource
    {
        private sealed class Known { public DateTime Changed; public MapPack Pack; public MapOffer Offer; }

        private readonly PublishedMaps _maps;
        private readonly Dictionary<string, Known> _known = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Published maps that can't be read.</summary>
        public int Damaged { get; private set; }
        public Action<string> Warn = _ => { };

        public OwnMaps(PublishedMaps maps) => _maps = maps;

        public IReadOnlyList<MapOffer> List()
        {
            List<string> names = _maps.Names().Take(2 * Wire.MostOffers).ToList();
            foreach (string gone in _known.Keys.Except(names, StringComparer.OrdinalIgnoreCase).ToList()) _known.Remove(gone);
            foreach (string name in names)
            {
                DateTime changed = _maps.ChangedAt(name);
                if (_known.TryGetValue(name, out Known known) && known.Changed == changed) continue;
                _known[name] = Read(name, changed);
                break;
            }
            Damaged = _known.Values.Count(k => k.Pack == null);
            return names.Select(n => _known.GetValueOrDefault(n)?.Offer).Where(o => o != null).Take(Wire.MostOffers).ToList();
        }

        private Known Read(string name, DateTime changed)
        {
            var known = new Known { Changed = changed };
            try
            {
                known.Pack = _maps.Load(name);
                known.Offer = OfferOf(known.Pack);
            }
            catch (Exception ex) when (ex is MapFileException or IOException or UnauthorizedAccessException) { Warn($"\"{name}\" can't be on the board: {ex.Message}. Publish it again in the editor."); }
            return known;
        }

        public static MapOffer OfferOf(MapPack pack) =>
            new(pack.Hash, pack.Map.Name, pack.Map.Maker ?? "", Shape.Mains(pack.Map).Count(), pack.Map.Rooms.Select(r => r.Floor).Distinct().Count(), pack.Bytes.Length);

        public MapPack Get(string hash) => _known.Values.FirstOrDefault(k => k.Offer?.Hash == hash)?.Pack;
    }
}
