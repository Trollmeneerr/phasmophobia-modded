using System;
using Il2Cpp;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Game
{
    /// <summary>
    /// Dying while testing a map costs no items, whatever the difficulty says. The match gets a copy of the chosen
    /// difficulty with that one rule off, so what the player has saved never changes.
    /// <para>The game reads the rule from LevelValues in the match. When the menu comes back it first notes that difficulty as
    /// the one of the last match, and takes the items by that note; so the copy goes once the menu is there.</para>
    /// </summary>
    internal static class TestRules
    {
        private static Difficulty _own, _copy, _last;
        private static HideFlags _flags;

        private static LevelValues Level => LevelValues.field_Private_Static_LevelValues_0;
        private static bool Same(Difficulty a, Difficulty b) => a != null && b != null && a.Pointer == b.Pointer;

        /// <summary>Just before the match starts. More than once does no harm.</summary>
        /// <returns>False when items could be lost.</returns>
        public static bool KeepItems()
        {
            try
            {
                LevelValues level = Level;
                Difficulty chosen = level?.field_Public_Difficulty_0;
                if (chosen == null) throw new InvalidOperationException("no difficulty is chosen");
                if (!chosen.loseItemsOnDeath) return true; // also when it's the copy already
                Back();
                Difficulty copy = chosen.Clone(true);
                copy.itemTiers = chosen.itemTiers; // the only thing the game doesn't copy
                copy.loseItemsOnDeath = false;
                (_own, _flags) = (chosen, chosen.hideFlags);
                chosen.hideFlags = _flags | HideFlags.DontUnloadUnusedAsset; // nothing else may hold it during the match
                copy.hideFlags = HideFlags.DontUnloadUnusedAsset;
                _copy = level.field_Public_Difficulty_0 = copy;
                return Same(level.field_Public_Difficulty_0, copy) && !copy.loseItemsOnDeath;
            }
            catch (Exception ex) { Core.Fail("CHECK BAD items can be lost in this test: " + ex); return false; }
        }

        /// <summary>The match has loaded: still the same rules?</summary>
        public static void Check()
        {
            bool kept = Level?.field_Public_Difficulty_0?.loseItemsOnDeath == false || KeepItems();
            if (kept) Core.Log("CHECK OK  test: items are kept on death");
        }

        /// <summary>The player's own difficulty again: in the menu after the match, or when the test doesn't happen.</summary>
        public static void Back()
        {
            if (_copy == null) return;
            try
            {
                LevelValues level = Level;
                if (level != null && Same(level.field_Public_Difficulty_0, _copy) && _own != null) level.field_Public_Difficulty_0 = _own;
                if (_own != null) _own.hideFlags = _flags;
                // The reward page still reads the copy, so that one goes after the next test.
                if (_last != null && !Same(_last, level?.field_Public_Difficulty_1)) Object.Destroy(_last);
                Core.Log("CHECK OK  test: the player's own difficulty is back");
            }
            catch (Exception ex) { Core.Fail("CHECK BAD the difficulty of the test is still chosen: " + ex); }
            (_last, _own, _copy) = (_copy, null, null);
        }
    }
}
