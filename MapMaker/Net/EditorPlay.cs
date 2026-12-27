namespace MapMaker.Net
{
    /// <summary>
    /// The Play button of the editor plays a map in singleplayer, by picking a contract in the lobby. A map that was chosen on
    /// the board is already on its way to its match, also in a room on a server: nothing in the menu may stop it any more.
    /// </summary>
    public static class EditorPlay
    {
        public enum Step { Nothing, Cancel, PickContract }

        /// <param name="playing">A custom map is chosen.</param>
        /// <param name="agreed">It was chosen on the board, by everybody in the room.</param>
        /// <param name="solo">No room, or one that is only on this PC.</param>
        public static Step Next(bool playing, bool agreed, bool solo) => !playing || agreed ? Step.Nothing : solo ? Step.PickContract : Step.Cancel;
    }
}
