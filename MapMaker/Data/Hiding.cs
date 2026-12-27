using System;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>What can be worked out about hiding places without the game. How they work there: Tools/HOW-HIDING.md</summary>
    public static class Hiding
    {
        public static int Count(MapData map) => map.WallParts.Count(p => p.Kind == WallKind.Closet) + map.Items.Count(i => Catalog.Get(i.Asset)?.Hides == true || Hideout.Is(i));

        /// <summary>Fewer than this is worth a remark.</summary>
        public static int Wanted(MapData map) => Math.Max(1, Shape.Mains(map).Count() / 2);

        /// <summary>
        /// How many of the places are blocked with a high, medium and low "amount of hiding places": about a third, half and
        /// more than two thirds, as in Tanglewood, Edgefield and Willow, and one always stays open. ("Very high" blocks none
        /// and "none" all of them.) More than there are would break off the start of the match.
        /// </summary>
        public static (int high, int medium, int low) Blocked(int places)
        {
            int most = Math.Max(0, places - 1);
            return (Math.Min(most, places / 3), Math.Min(most, (places + 1) / 2), Math.Min(most, (int)MathF.Ceiling(places * 0.7f)));
        }

        /// <summary>In the game's hunt: how far a hidden player may be from where the ghost can walk.</summary>
        public const float GhostLooks = 1.5f;

        /// <summary>What an own hiding place still lacks, or null.</summary>
        /// <param name="walk">Of its floor when all are open, with the places themselves open too.</param>
        public static string Problem(MapData map, ItemData box, Walkable walk)
        {
            const float step = 0.1f, near = GhostLooks - 0.1f; // the walkable places are an estimate
            if (Layout.RoomAt(map, box) == null) return "has to be in a room";
            var (w, _, d) = Layout.SizeOf(box);
            bool enter = false, ghost = false;
            for (float r = -w / 2f + step / 2f; r < w / 2f && !enter; r += step)
                for (float f = -d / 2f + step / 2f; f < d / 2f && !enter; f += step) enter = Placing.InWorld(box, r, f) is var (x, z) && walk.Reaches(x, z);
            if (!enter) return "is too full or too narrow: nobody can get into it";
            for (float dx = -near; dx <= near && !ghost; dx += step)
                for (float dz = -near; dz <= near && !ghost; dz += step) ghost = dx * dx + dz * dz <= near * near && !Layout.Covers(box, box.X + dx, box.Z + dz, 0.05f) && walk.Reaches(box.X + dx, box.Z + dz);
            if (!ghost) return $"needs free floor around it, within {GhostLooks} m of its middle, or the ghost can't come near";
            return Hideout.CanBlock(map, box) ? null : "looks the same when the game blocks it: add something that blocks it, or let it turn";
        }

        /// <summary>There is a wall right behind the niche; seen in the middle of its back.</summary>
        public static bool HasWall(MapData map, ItemData item)
        {
            const float gap = 0.35f;
            Asset asset = Catalog.Get(item.Asset);
            float turn = (Placing.LooksTo(item) + 180f) * MathF.PI / 180f, far = asset.Depth * item.Size / 2f + gap;
            RoomData room = Layout.RoomAt(map, item);
            return room != null && !Shape.Together(Layout.RoomAt(map, item.X + MathF.Sin(turn) * far, item.Z + MathF.Cos(turn) * far, item.Floor), room);
        }
    }
}
