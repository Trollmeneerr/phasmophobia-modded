using System.Collections.Generic;
using Il2CppPhoton.Pun;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MapMaker.World
{
    /// <summary>
    /// Keeps a level of the game from starting. Its Awake has run already when a mod hears of it, but Start hasn't, and
    /// that is where the ghost, the player and the clock begin.
    /// </summary>
    internal static class Sleep
    {
        /// <summary>Gives the network IDs of a scene back, so that the next one can't push its things away: the game
        /// destroys the older of two things with the same ID.</summary>
        public static int FreeIds(Scene scene)
        {
            int freed = 0;
            foreach (PhotonView view in Resources.FindObjectsOfTypeAll<PhotonView>())
            {
                if (view.ViewID == 0 || view.gameObject.scene.handle != scene.handle) continue;
                view.ViewID = 0;
                freed++;
            }
            return freed;
        }

        /// <summary>Stops the scripts of things that stay visible.</summary>
        public static int Scripts(Transform root)
        {
            int off = 0;
            foreach (MonoBehaviour script in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (script == null || !script.enabled) continue;
                script.enabled = false;
                off++;
            }
            foreach (Animator animator in root.GetComponentsInChildren<Animator>(true)) animator.enabled = false;
            foreach (AudioSource sound in root.GetComponentsInChildren<AudioSource>(true)) sound.enabled = false;
            foreach (Rigidbody body in root.GetComponentsInChildren<Rigidbody>(true)) body.isKinematic = true;
            foreach (Camera camera in root.GetComponentsInChildren<Camera>(true)) camera.enabled = false;
            return off;
        }

        /// <summary>Leaves only what can be seen of a copy that hasn't woken up yet.</summary>
        public static void OnlyLooks(GameObject copy)
        {
            // Some parts need another one and can't go before it: later ones first, and a second round for the rest.
            for (int round = 0; round < 3; round++)
            {
                var parts = new List<Component>();
                foreach (Component part in copy.GetComponentsInChildren<Component>(true))
                    if (part != null && (part.TryCast<MonoBehaviour>() != null || part.TryCast<Joint>() != null || part.TryCast<AudioSource>() != null
                        || part.TryCast<Animator>() != null || part.TryCast<Camera>() != null || part.TryCast<ParticleSystem>() != null)) parts.Add(part);
                if (parts.Count == 0) break;
                for (int i = parts.Count - 1; i >= 0; i--) if (parts[i] != null) Object.DestroyImmediate(parts[i]);
            }
            foreach (Rigidbody body in copy.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(body);
        }
    }
}
