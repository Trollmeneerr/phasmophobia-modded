namespace MapMaker.Net
{
    /// <summary>
    /// The Test button of the editor plays a map in singleplayer, by picking a contract in the lobby. A map that was chosen on
    /// the board is already on its way to its match, also in a room on a server: nothing in the menu may stop it any more.
    /// </summary>
    public static class EditorPlay
    {
        public enum Step { Nothing, Cancel, PickContract }
        public enum Go { Start, Ask, LoseItems }
        public enum Unlock { Wait, Close, Ignore }
        public enum Again { Wait, Start, GiveUp }

        private const float SeenAfter = 2f, StartTime = 6f;
        private const int MostPages = 15, MostStarts = 3;

        /// <param name="playing">A custom map is chosen.</param>
        /// <param name="agreed">It was chosen on the board, by everybody in the room.</param>
        /// <param name="solo">No room, or one that is only on this PC.</param>
        public static Step Next(bool playing, bool agreed, bool solo) => !playing || agreed ? Step.Nothing : solo ? Step.PickContract : Step.Cancel;

        /// <summary>The game's window with new badges is open over the menu: it goes after two seconds, and then the test goes on.</summary>
        /// <param name="shown">For how many seconds this page has been there.</param>
        /// <param name="closed">How often it was closed since the menu loaded; it can't hold up the test for ever.</param>
        public static Unlock AtUnlock(float shown, int closed) => closed >= MostPages ? Unlock.Ignore : shown < SeenAfter ? Unlock.Wait : Unlock.Close;

        /// <summary>The game was asked to start, and hasn't begun to load yet.</summary>
        /// <param name="asked">How often it was asked.</param>
        public static Again NotLoading(float waited, int asked) => waited < StartTime ? Again.Wait : asked < MostStarts ? Again.Start : Again.GiveUp;

        /// <summary>The lobby is there: does the match start by itself? Only once after the button, never with others.</summary>
        /// <param name="pressed">The button was pressed, and nothing has started since.</param>
        /// <param name="keeps">Makes sure that dying costs no items; only asked when the rest is right.</param>
        public static Go AtLobby(bool pressed, bool picked, bool solo, System.Func<bool> keeps) => !pressed || !picked || !solo ? Go.Ask : keeps() ? Go.Start : Go.LoseItems;
    }
}
