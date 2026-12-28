using System;
using System.Collections.Generic;
using System.Linq;

namespace MapMaker.Data
{
    /// <summary>
    /// "Can pick up" and "Can collide": what a thing does when nobody chose, what the maker may change, and why not. Used by the
    /// inspector, the file and the match, so that all three always agree.
    /// </summary>
    public static class Handling
    {
        /// <summary>Bigger than this a thing fills the whole view of the player who holds it, and hits everything around it.</summary>
        public const float MostSide = 1f, MostSpace = 0.25f;
        /// <summary>A thing that can be held needs some thickness, or the physics lets it fall through a table.</summary>
        private const float Thinnest = 0.02f;
        private const int MostBoxes = 6;

        private const string Spot = "Part of a hiding spot, so this can't change", Wall = "An invisible wall has its own settings", Steps = "Stairs always stay as they are",
            Outside = "Part of the surroundings, so it can't be picked up", Working = "It does something in a match, and only works in its place", Loose = "It works in your hand, so it can always be picked up",
            Hangs = "It hangs, so it can't be picked up", Big = "Too big to pick up", Falls = "What can be picked up needs this, or it falls through the floor", Flat = "Nothing bumps into this", Unknown = "This isn't in the game";

        // ── Picking up ──────────────────────────────────────────────────────────

        /// <summary>Why "Can pick up" can't be changed, for the player; null when it can.</summary>
        public static string PickUpLock(ItemData item)
        {
            if (Always(item) is { } always) return always;
            Asset asset = Catalog.Get(item.Asset);
            bool works = Works.Get(item.Asset) != null;
            if (asset.Loose) return works ? Loose : null;
            if (asset.Group == Catalog.OutsideGroup) return Outside;
            if (works || asset.Views > 0 || Wiring.IsLamp(item.Asset) || Works.LenderOf(item.Asset) != null || Leaves.Of(item.Asset).Length > 0) return Working;
            if (asset.Stands is Stands.Wall or Stands.Ceiling) return Hangs;
            var (w, h, d) = Layout.SizeOf(item);
            return MathF.Max(w, MathF.Max(h, d)) > MostSide || w * h * d > MostSpace ? Big : null;
        }

        /// <summary>Whether players can pick it up in a match. What was chosen only counts while it may be chosen: a thing can have grown since.</summary>
        public static bool CanPickUp(ItemData item)
        {
            bool usual = Catalog.Get(item.Asset)?.Loose == true;
            return item.Pickup is { } chosen && chosen != usual && PickUpLock(item) == null ? chosen : usual;
        }

        /// <summary>A decoration of the game that this map lets players take. It needs a working thing to hang on, and one network ID.</summary>
        public static bool IsMadeLoose(ItemData item) => item.Pickup == true && Catalog.Get(item.Asset) is { Loose: false } && CanPickUp(item);
        /// <summary>A loose thing of the game that stays where it is in this map.</summary>
        public static bool IsMadeFixed(ItemData item) => item.Pickup == false && Catalog.Get(item.Asset) is { Loose: true } && !CanPickUp(item);

        // ── Bumping into it ─────────────────────────────────────────────────────

        /// <summary>Why "Can collide" can't be changed; null when it can.</summary>
        public static string CollideLock(ItemData item) => Always(item) ?? (CanPickUp(item) ? Falls : IsFlat(item) ? Flat : null);

        /// <summary>Whether players, loose things and the ghost are stopped by it.</summary>
        public static bool Collides(ItemData item) => !Goes(item) && !IsFlat(item);
        /// <summary>The maker let everything go through it.</summary>
        public static bool Goes(ItemData item) => item.NoCollide && CollideLock(item) == null;

        /// <summary>A rug, or something on the ceiling: it never stopped anybody.</summary>
        private static bool IsFlat(ItemData item) => Catalog.Get(item.Asset) is { } asset && !Barrier.IsBox(item) && !Stairs.Is(item) && !asset.Hides && (asset.Stands == Stands.Ceiling || asset.Boxes is { Length: 0 });

        private static string Always(ItemData item) =>
            Catalog.Get(item.Asset) is not { } asset ? Unknown : Hideout.Is(item) || asset.Hides || item.Hide != 0 || item.Only != HideState.Always ? Spot : Barrier.Is(item) ? Wall : Stairs.Is(item) ? Steps : null;

        // ── Choosing ────────────────────────────────────────────────────────────

        public static void SetPickUp(ItemData item, bool on)
        {
            if (PickUpLock(item) != null) return;
            item.Pickup = on;
            Clean(item);
        }

        public static void SetCollide(ItemData item, bool on)
        {
            if (CollideLock(item) == null) item.NoCollide = !on;
        }

        /// <summary>Forgets what is as usual anyway or can't be, so that a map without choices stays readable for older versions.</summary>
        public static void Clean(ItemData item)
        {
            if (item.Pickup is { } chosen && (chosen == (Catalog.Get(item.Asset)?.Loose == true) || PickUpLock(item) != null)) item.Pickup = null;
            item.NoCollide = Goes(item);
        }

        // ── In a match ──────────────────────────────────────────────────────────

        /// <summary>What a decoration is held and thrown by: straight boxes, seen from the middle of its underside. Its own colliders are hollow, and those can't move.</summary>
        public static List<SolidBox> Grip(ItemData item)
        {
            Asset asset = Catalog.Get(item.Asset);
            var (w, h, d) = Layout.SizeOf(item);
            IEnumerable<SolidBox> all = asset.Boxes is { Length: > 0 and <= MostBoxes } boxes ? boxes.Select(b => Solid.Mirrored(Solid.Grown(b, item.Size), item)) : new[] { Solid.Whole(w, h, d) };
            return all.Select(b => b with { X1 = MathF.Max(b.X1, b.X0 + Thinnest), Y1 = MathF.Max(b.Y1, b.Y0 + Thinnest), Z1 = MathF.Max(b.Z1, b.Z0 + Thinnest) }).ToList();
        }

        /// <summary>In kilograms, by its size: as light as the things of the game that can be thrown.</summary>
        public static float Mass(ItemData item) { var (w, h, d) = Layout.SizeOf(item); return Math.Clamp(w * h * d * 60f, 0.2f, 5f); }

        /// <summary>What the maker may not have thought of, about a thing that stands on another; null when all is well.</summary>
        public static string Advice(ItemData item, ItemData on)
        {
            if (Goes(on) && CanPickUp(item)) return $"falls through {NameOf(on)}: that can't be collided with";
            return IsMadeLoose(on) && !CanPickUp(item) ? $"stays in the air when somebody takes {NameOf(on)}" : null;
        }

        private static string NameOf(ItemData item) => item.Name ?? Catalog.Get(item.Asset)?.Name;
    }
}
