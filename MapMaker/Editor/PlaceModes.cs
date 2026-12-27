namespace MapMaker.Editor
{
    /// <summary>How a thing follows the mouse: freely, in steps and lined up with others (Shift), or slowly and exactly (Alt).</summary>
    public enum PlaceMode { Free, Snap, Precise }

    public static class PlaceModes
    {
        /// <summary>Alt goes before Shift: who holds both wants to be exact.</summary>
        public static PlaceMode ModeOf(in EditorInput i) => i.Alt ? PlaceMode.Precise : i.Shift ? PlaceMode.Snap : PlaceMode.Free;
    }
}
