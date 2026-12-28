using System;
using MapMaker.Editor;
using MapMaker.Net;
using UnityEngine;

namespace MapMaker.Game
{
    /// <summary>
    /// The way from the editor's Test button to the singleplayer lobby, and on into the match.
    /// <para>Half a second after the main menu has loaded, the game turns to its first page, wherever the player is by then
    /// (MainManager.Start, the signal "FirstLoad"). A lobby that was opened before that is gone from the screen, but its room
    /// stays open, and from then on Singleplayer only loads the menu again, with the same room. So this waits until that page
    /// is there, looks whether the lobby really came, and otherwise leaves the room and tries again.</para>
    /// The rule for the player: as long as the menu says that a custom map is next, Singleplayer plays that map.
    /// </summary>
    internal static class Lobby
    {
        private enum Step { Idle, Waiting, Opening, Starting }
        private const int MostTries = 3, CalmFrames = 40;
        private const float Calm = 2f, MenuPatience = 40f, NetworkPatience = 15f, LobbyPatience = 15f, Lasting = 2f, LoadPatience = 40f;

        private static Step _step;
        private static int _tries, _left, _asked;
        private static float _since;
        private static Moment _calm, _lasting;
        private static bool _own, _test, _loads;

        /// <summary>For the player; null when there is nothing going on.</summary>
        public static string Doing => _step switch { Step.Waiting => "waiting for the main menu...", Step.Opening => _test ? "opening the lobby, then it starts..." : "opening the lobby...", Step.Starting => "starting...", _ => null };
        /// <summary>A test needs a contract, also when the game takes the choice away again.</summary>
        public static bool NeedsContract => (_test || _step == Step.Starting) && !_loads && GameAccess.Chosen?.Count == 0;
        /// <summary>No scene has come or gone for a while: the menu has finished with itself.</summary>
        public static bool IsCalm => _calm.Passed;

        /// <summary>Opens the lobby as soon as that is possible.</summary>
        /// <param name="test">The editor's button: also starts the match, once.</param>
        public static void Open(bool test = false)
        {
            _test |= test;
            (_step, _tries, _left, _loads) = (Step.Waiting, 0, 0, false);
            _since = Time.realtimeSinceStartup;
        }

        public static void Stop() => (_step, _test, _loads) = (Step.Idle, false, false);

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
            if ((_test || _step == Step.Starting) && !_loads && Unlocks.Hold())
            {
                (_since, _lasting) = (Time.realtimeSinceStartup, default); // this time doesn't count
                return;
            }
            float waited = Time.realtimeSinceStartup - _since;
            if (_step == Step.Opening) { Look(waited); return; }
            if (_step == Step.Starting)
            {
                // Another scene comes when it works, and that stops this.
                if (_loads) { if (waited > LoadPatience) StartFailed("its loading page came, but no map"); return; }
                EditorPlay.Again again = EditorPlay.NotLoading(waited, _asked);
                if (again == EditorPlay.Again.GiveUp) StartFailed($"asked {_asked} times");
                else if (again == EditorPlay.Again.Start && Ready()) Start();
                else if (waited > LoadPatience) StartFailed("the lobby or the contract is gone");
                return;
            }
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
                bool picked = Core.Playing == null || (_test ? _lasting.Passed && Ready() : Core.Picked);
                if (!_lasting.Passed || !picked && waited < LobbyPatience) return;
                _step = Step.Idle;
                if (picked) Core.Log($"CHECK OK  lobby open{(Core.Playing == null ? "" : " with the custom map picked")}, try {_tries}");
                else
                {
                    Core.Fail("CHECK BAD lobby open, but no contract could be picked");
                    EditorWindow.Tell("Choose any contract yourself: every map is your own map now.");
                }
                Begin(picked);
                return;
            }
            // The player was quick and is choosing the difficulty or a contract already.
            if (_lasting.IsSet && !MenuEntry.FirstPageShown)
            {
                if (_test) (_since, _lasting) = (Time.realtimeSinceStartup, default); // it starts once the lobby is back
                else Stop();
                return;
            }
            if (waited < (MenuEntry.FirstPageShown && GameAccess.InRoom ? 5f : LobbyPatience)) return;
            Core.Fail($"CHECK BAD the lobby isn't on the screen {waited:0} s after opening it (first page {(MenuEntry.FirstPageShown ? "" : "not ")}shown, {(GameAccess.InRoom ? "" : "not ")}in a room)");
            _step = Step.Waiting;
            Stir();
        }

        /// <summary>The lobby is on the screen, and a contract is chosen in it now: the game can take the choice away again while its menu comes up.</summary>
        private static bool Ready() => GameAccess.LobbyShown && GameAccess.InRoom && Core.Picked && GameAccess.Chosen?.Count > 0;

        private static void Start()
        {
            (_step, _since, _asked) = (Step.Starting, Time.realtimeSinceStartup, _asked + 1);
            Core.Log($"Starting the test, time {_asked}");
            GameAccess.Server.StartGame();
        }

        private static void StartFailed(string why)
        {
            Stop();
            TestRules.Back();
            Core.Fail($"CHECK BAD the test didn't start by itself: {why}; {State}");
            EditorWindow.Tell("The match didn't start by itself. Press Start.");
        }

        /// <summary>The game opens its loading page: nothing may ask it to start once more.</summary>
        public static void Loads()
        {
            if (_test) Core.Fail($"CHECK BAD the player started the test before the mod did: {_step} for {Time.realtimeSinceStartup - _since:0} s, try {_tries}; {State}");
            (_loads, _test, _since) = (true, false, Time.realtimeSinceStartup);
        }

        /// <summary>For the log, when something didn't go by itself.</summary>
        private static string State => $"first page {(MenuEntry.FirstPageShown ? "" : "not ")}shown, lobby {(GameAccess.LobbyShown ? "" : "not ")}shown, {(GameAccess.InRoom ? "" : "not ")}in a room, "
            + $"network {(GameAccess.MenuIsQuiet ? "quiet" : "busy")}, {GameAccess.Chosen?.Count ?? 0} contracts chosen, {Unlocks.Now}";

        /// <summary>The lobby stays when it doesn't start; the player's own equipment is in it since the room opened.</summary>
        private static void Begin(bool picked)
        {
            EditorPlay.Go go = EditorPlay.AtLobby(_test && Core.Playing != null, picked, GameAccess.IsSolo, TestRules.KeepItems);
            _test = false; // whatever happens now: the next match is the player's own choice
            if (go == EditorPlay.Go.LoseItems) EditorWindow.Tell("Press Start yourself: in this test you can lose items when you die.");
            if (go != EditorPlay.Go.Start) return;
            Core.Log("CHECK OK  test: starts by itself, items are kept on death");
            (_asked, _loads) = (0, false);
            Start();
        }

        private static void GiveUp(string why)
        {
            Stop();
            Core.Fail("CHECK BAD the lobby couldn't be opened: " + why);
            EditorWindow.Tell(Core.Playing == null ? "The lobby didn't open. Try Singleplayer once more." : "The lobby didn't open by itself. Press Singleplayer: it plays your map.");
        }

        /// <summary>Singleplayer was pressed, by the player or by <see cref="Update"/>.</summary>
        /// <returns>False when the game has to leave the click alone.</returns>
        public static bool Pressed()
        {
            if (_own) return true;
            if (_step is Step.Opening or Step.Starting) return false; // it's on its way; a second click would close the room again
            if (GameAccess.InRoom) { Open(); return false; } // see above: the game would only load the menu again
            if (Core.Playing == null) { Stop(); return true; }
            (_tries, _left) = (0, 0);
            Opening();
            return true;
        }
    }
}
