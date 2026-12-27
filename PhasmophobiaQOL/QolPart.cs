namespace PhasmophobiaQOL
{
    /// <summary>
    /// One of the mods in Phasmophobia QOL. Each was a mod file of its own, and still has its own id, so the player's
    /// switches, settings and keys from before count here too. The methods have MelonLoader's names and do the same.
    /// </summary>
    public abstract class QolPart
    {
        /// <summary>The id of its switch, which is also the name its own file had.</summary>
        public abstract string Id { get; }

        public virtual void OnInitializeMelon() { }
        public virtual void OnLateInitializeMelon() { }
        public virtual void OnDeinitializeMelon() { }
        public virtual void OnSceneWasLoaded(int buildIndex, string sceneName) { }
        public virtual void OnSceneWasInitialized(int buildIndex, string sceneName) { }
        public virtual void OnSceneWasUnloaded(int buildIndex, string sceneName) { }
        public virtual void OnUpdate() { }
        public virtual void OnLateUpdate() { }
    }
}
