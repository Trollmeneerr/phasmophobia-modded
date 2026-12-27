using System;
using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>
    /// Sinks and baths of other maps are only decoration. Test_Level has one working tap, which is all the ghost needs to
    /// leave dirty water; a copy of it goes where each of the others had its own.
    /// </summary>
    internal sealed class Taps
    {
        private const string Name = "SinkInteraction"; // as it is called in every map
        private readonly Cloner _cloner;
        private readonly Transform _original;
        private int _made;
        private string _problem;

        public Taps(Cloner cloner, Transform inside)
        {
            _cloner = cloner;
            Sink sink = inside.GetComponentInChildren<Sink>(true);
            _original = sink == null ? null : sink.transform.parent;
        }

        /// <summary>Such a piece keeps its own colliders: a simple box could close off the tap.</summary>
        public static bool IsOn(GameObject piece) => Places(piece).Count > 0;

        public void Join(GameObject piece)
        {
            foreach (Transform old in Places(piece))
            {
                if (_original == null) { _problem = "Test_Level's own wasn't found"; return; }
                try
                {
                    // Everything gets its place before the copy wakes up.
                    GameObject ready = _cloner.Spare(_original.gameObject);
                    ready.transform.SetPositionAndRotation(old.position, old.rotation);
                    ready.transform.localScale = old.lossyScale;
                    Follow(ready.transform, old);
                    _cloner.Copy(ready, old.position, old.position, 0f);
                    Object.DestroyImmediate(ready);
                    Object.DestroyImmediate(old.gameObject);
                    _made++;
                }
                catch (Exception ex) { _problem = ex.Message; }
            }
        }

        public void Report()
        {
            if (_made > 0 || _problem != null) Core.Log($"CHECK {(_problem == null ? "OK " : "BAD")} taps: {_made} of other maps work{(_problem == null ? "" : "; " + _problem)}");
        }

        private static List<Transform> Places(GameObject piece)
        {
            var found = new List<Transform>();
            foreach (Transform t in piece.GetComponentsInChildren<Transform>(true))
                if (t.name == Name && t.GetComponentInChildren<Sink>(true) == null) found.Add(t);
            return found;
        }

        /// <summary>The water falls from another height in each sink.</summary>
        private static void Follow(Transform part, Transform like)
        {
            for (int i = 0; i < part.childCount; i++)
            {
                Transform child = part.GetChild(i), old = like.Find(child.name);
                if (old == null) continue;
                child.localPosition = old.localPosition;
                child.localRotation = old.localRotation;
                child.localScale = old.localScale;
                Follow(child, old);
            }
        }
    }
}
