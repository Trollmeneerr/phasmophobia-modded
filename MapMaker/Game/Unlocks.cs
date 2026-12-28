using System.Linq;
using Il2Cpp;
using MapMaker.Net;
using UnityEngine;

namespace MapMaker.Game
{
    /// <summary>
    /// The game's own window with new badges and other things that were unlocked. It gets its news over the internet, so it can
    /// come at any moment after the menu has loaded, also when the lobby is open already, and it shows one page after another.
    /// A test closes each page itself, once the player has had time to see it.
    /// </summary>
    internal static class Unlocks
    {
        private const float LookAgain = 1f;
        private static UnlockPopupUI[] _windows = System.Array.Empty<UnlockPopupUI>();
        private static float _nextLook, _since;
        private static bool _shown;
        private static int _closed;

        /// <summary>The menu has loaded again, with other windows.</summary>
        public static void Forget()
        {
            _windows = System.Array.Empty<UnlockPopupUI>();
            (_nextLook, _since, _shown, _closed) = (0f, 0f, false, 0);
        }

        /// <summary>Every frame while a test is on its way.</summary>
        /// <returns>True while the test has to wait.</returns>
        public static bool Hold()
        {
            float now = Time.realtimeSinceStartup;
            if (now >= _nextLook)
            {
                _nextLook = now + LookAgain;
                if (!_windows.Any(w => w != null)) _windows = Resources.FindObjectsOfTypeAll<UnlockPopupUI>().Where(w => w.gameObject.scene.IsValid()).ToArray();
            }
            UnlockPopupUI open = null;
            foreach (UnlockPopupUI window in _windows)
                if (window != null && window.field_Public_Boolean_0 && window.isActiveAndEnabled) { open = window; break; }
            if (open == null) { _shown = false; return false; }
            if (!_shown)
            {
                (_shown, _since) = (true, now);
                Core.Log("The game shows what was unlocked; the test waits for it");
            }
            switch (EditorPlay.AtUnlock(now - _since, _closed))
            {
                case EditorPlay.Unlock.Ignore: return false;
                case EditorPlay.Unlock.Wait: return true;
            }
            (_closed, _since) = (_closed + 1, now); // the next page gets its own time
            Core.Log($"Closing the window with unlocked things, time {_closed}");
            open.acceptButton.onClick.Invoke();
            return true;
        }

        /// <summary>For the log.</summary>
        public static string Now => $"{(_shown ? "a window with unlocked things is open" : "no window with unlocked things")}, {_closed} closed";
    }
}
