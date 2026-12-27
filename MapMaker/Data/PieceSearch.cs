using System;
using System.Collections.Generic;
using System.Numerics;

namespace MapMaker.Data
{
    /// <summary>
    /// Which object of a scene the catalogue means. Many have the same name, things that can be picked up have left the
    /// place in the tree they have in the file, and a parent and its child can have the same name at the same spot.
    /// </summary>
    public static class PieceSearch
    {
        /// <summary>Further away than this it is another one with the same name.</summary>
        public const float Near = 0.5f;
        private const float SameSpot = 0.01f;

        /// <param name="Parent">Null: it stands at the top of its scene.</param>
        public readonly record struct Candidate(Vector3 At, string Parent);

        /// <summary>The last part of a path or name; a few names have a / in them.</summary>
        public static string NameOf(string path) => path[(path.LastIndexOf('/') + 1)..].Trim();

        public static string ParentOf(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash < 0 ? null : NameOf(path[..slash]);
        }

        /// <returns>Its number in the list, -1 when that is empty, and how far it is from where it should be.</returns>
        public static (int index, float away) Best(IReadOnlyList<Candidate> found, string path, Vector3? place)
        {
            if (found.Count == 0) return (-1, 0f);
            float nearest = float.MaxValue;
            if (place is { } at) foreach (Candidate one in found) nearest = MathF.Min(nearest, Vector3.Distance(one.At, at));
            string parent = ParentOf(path);
            var (best, rank, away) = (-1, int.MaxValue, 0f);
            for (int n = 0; n < found.Count; n++)
            {
                float far = place is { } spot ? Vector3.Distance(found[n].At, spot) : 0f;
                if (place != null && far > nearest + SameSpot) continue;
                int now = found[n].Parent == parent ? 0 : found[n].Parent == null ? 1 : 2;
                if (now < rank || now == rank && far < away) (best, rank, away) = (n, now, far);
            }
            return (best < 0 ? 0 : best, away);
        }
    }
}
