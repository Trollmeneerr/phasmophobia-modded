using System;
using MapMaker.Editor;
using UnityEngine;

namespace MapMaker.Game
{
    /// <summary>
    /// The way from the editor's Play button to the singleplayer lobby.
    /// <para>Half a second after the main menu has loaded, the game turns to its first page, wherever the player is by then
    /// (MainManager.Start, the signal "FirstLoad"). A lobby that was opened before that is gone from the screen, but its room
    /// stays open, and from then on Singleplayer only loads the menu again, with the same room. So this waits until that page
    /// is there, looks whether the lobby really came, and otherwise leaves the room and tries again.</para>
    /// The rule for the player: as long as the menu says that a custom map is next, Singleplayer plays that map.
    /// </summary>
    internal static class Lobby
    {
        private enum Step { Idle, Waiting, Opening }
        private const int MostTries = 3, CalmFrames = 40;
        private const float Calm = 2f, MenuPatience = 40f, NetworkPatience = 15f, LobbyPatience = 15f, Lasting = 2f;

        private static Step _step;
        private static int _tries, _left;
        private static float _since;
        private static Moment _calm, _lasting;
        private static bool _own;

        /// <summary>For the player; null when there is nothing going on.</summary>
        public static string Doing => _step switch { Step.Waiting => "waiting for the main menu...", Step.Opening => "opening the lobby...", _ => null };
        /// <summary>No scene has come or gone for a while: the menu has finished with itself.</summary>
        public static bool IsCalm => _calm.Passed;

        /// <summary>Opens the lobby as soon as that is possible.</summary>
        public static void Open()
        {
            (_step, _tries, _left) = (Step.Waiting, 0, 0);
            _since = Time.realtimeSinceStartup;
        }

        public static void Stop() => _step = Step.Idle;

        /// <summary>A scene came or went.</summary>
        public static void Stir()
        {
            _calm = Moment.In(Calm, CalmFrames);
            _since = Time.realtimeSinceStartup;
        }

        /// <summary>Every frame in the main menu.</summary>
        public static void Update()
        {
            if (GameAccess.SceneIsLoading) Stir();
            if (_step == Step.Idle) return;
            float waited = Time.realtimeSinceStartup - _since;
            if (_step == Step.Opening) { Look(waited); return; }
            if (!IsCalm) return;
            if (!MenuEntry.FirstPageShown || !GameAccess.MenuIsQuiet && waited < NetworkPatience)
            {
                if (waited > MenuPatience) GiveUp("the first page of the main menu isn't there");
                return;
            }
            if (GameAccess.InRoom)
            {
                if (_left++ >= MostTries) { GiveUp("the game doesn't leave the room"); return; }
                Core.Log("A room is still open behind the main menu; leaving it first");
                GameAccess.LeaveRoom(); // the game loads its menu again then
                Stir();
                return;
            }
            if (_tries >= MostTries) { GiveUp($"it didn't come in {MostTries} tries"); return; }
            Opening();
            _own = true;
            try { MenuEntry.Singleplayer(); }
            finally { _own = false; }
        }

        private static void Opening()
        {
            _tries++;
            (_step, _since, _lasting) = (Step.Opening, Time.realtimeSinceStartup, default);
            Core.Log($"Opening the lobby for {(Core.Playing == null ? "the game's own maps" : $"\"{Core.Playing.Name}\"")}, try {_tries}");
        }

        /// <summary>Is the lobby really there, and does it stay?</summary>
        private static void Look(float waited)
        {
            if (GameAccess.LobbyShown && GameAccess.InRoom)
            {
                if (!_lasting.IsSet) _lasting = Moment.In(Lasting, CalmFrames);
                bool picked = Core.Playing == null || Core.Picked;
                if (!_lasting.Passed || !picked && waited < LobbyPatience) return;
                _step = Step.Idle;
                if (picked) Core.Log($"CHECK OK  lobby open{(Core.Playing == null ? "" : " with the custom map picked")}, try {_tries}");
                else
                {
                    Core.Fail("CHECK BAD lobby open, but no contract could be picked");
                    EditorWindow.Tell("Choose any contract yourself: every map is your own map now.");
                }
                return;
            }
            // The player was quick and is choosing the difficulty or a contract already.
            if (_lasting.IsSet && !MenuEntry.FirstPageShown) { _step = Step.Idle; return; }
            if (waited < (MenuEntry.FirstPageShown && GameAccess.InRoom ? 5f : LobbyPatience)) return;
            Core.Fail($"CHECK BAD the lobby isn't on the screen {waited:0} s after opening it (first page {(MenuEntry.FirstPageShown ? "" : "not ")}shown, {(GameAccess.InRoom ? "" : "not ")}in a room)");
            _step = Step.Waiting;
            Stir();
        }

        private static void GiveUp(string why)
        {
            _step = Step.Idle;
            Core.Fail("CHECK BAD the lobby couldn't be opened: " + why);
            EditorWindow.Tell(Core.Playing == null ? "The lobby didn't open. Try Singleplayer once more." : "The lobby didn't open by itself. Press Singleplayer: it plays your map.");
        }

        /// <summary>Singleplayer was pressed, by the player or by <see cref="Update"/>.</summary>
        /// <returns>False when the game has to leave the click alone.</returns>
        public static bool Pressed()
        {
            if (_own) return true;
            if (_step == Step.Opening) return false; // it's on its way; a second click would close the room again
            if (GameAccess.InRoom) { Open(); return false; } // see above: the game would only load the menu again
            if (Core.Playing == null) { Stop(); return true; }
            (_tries, _left) = (0, 0);
            Opening();
            return true;
        }
    }
}
