using System;
using Il2CppPhoton.Pun;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.Build
{
    /// <summary>Copies objects of the game, each with its own network IDs, as CustomCassettes does for tapes.</summary>
    internal sealed class Cloner
    {
        private const int KeptForTapes = 60; // CustomCassettes counts down from the top
        private readonly GameObject _holder;
        private readonly Transform _parent, _originals;
        private readonly bool _onlyLooks;
        private int _nextId;

        public int IdsUsed { get; private set; }
        /// <summary>Fingerprints of the last house that was built, to compare with the other players: which thing got which network ID, and which things there are.</summary>
        public static (ulong ids, ulong things) Made { get; private set; }
        private const ulong Start = 14695981039346656037;
        private ulong _ids = Start, _things = Start;

        /// <summary>FNV-1a: the same on every PC, which .NET's own isn't.</summary>
        private static ulong Mix(ulong hash, string text)
        {
            foreach (char c in text) hash = unchecked((hash ^ c) * 1099511628211);
            return unchecked(hash * 31);
        }
        public Transform Parent => _parent;

        /// <param name="originals">The old houses. One of them stands slightly askew; its copies are put straight.</param>
        /// <param name="onlyLooks">For the editor: copies without scripts, sound and network parts.</param>
        public Cloner(Transform parent, Transform originals, bool onlyLooks = false)
        {
            _onlyLooks = onlyLooks;
            _parent = parent;
            _originals = originals;
            _holder = new GameObject("MapMaker_Holder");
            _holder.SetActive(false);
            _nextId = PhotonNetwork.MAX_VIEW_IDS - KeptForTapes;
        }

        /// <summary>
        /// Under the inactive holder Awake waits until the copy has its place and network IDs. "from" is the spot of the
        /// original that has to end up at "to"; "turn" is how many degrees the copy is turned around it.
        /// </summary>
        /// <param name="mirror">With its west and east swapped, before it is turned.</param>
        /// <param name="tint">A colour over it, one of <see cref="Data.Paints"/>.</param>
        /// <param name="still">It would work, but stays where it is and only looks real.</param>
        public GameObject Copy(GameObject original, Vector3 from, Vector3 to, float turn, Transform parent = null, float size = 1f, bool mirror = false, string tint = null, bool still = false)
        {
            GameObject copy = Object.Instantiate((Object)original, _holder.transform, true).Cast<GameObject>();
            copy.name = original.name;
            if (_onlyLooks) World.Sleep.OnlyLooks(copy);
            else
            {
                if (still) Pieces.Decorate(copy);
                foreach (PhotonView view in copy.GetComponentsInChildren<PhotonView>(true)) view.sceneViewId = IdFor(view);
                _things = Mix(_things, still ? copy.name + " still" : copy.name);
            }
            // Where it stood in the old house's baked light means nothing here.
            foreach (Renderer renderer in copy.GetComponentsInChildren<Renderer>(true)) renderer.lightmapIndex = -1;
            Game.LightFix.NotTheTrucks(copy);
            Quaternion turned = Quaternion.Euler(0f, turn, 0f), straight = Quaternion.Inverse(Straight(original.transform)), own = straight * original.transform.rotation;
            Vector3 off = straight * (original.transform.position - from);
            if (mirror) (own, off) = (Mirrored(own), Mirrored(off));
            copy.transform.SetPositionAndRotation(to + turned * off * size, turned * own);
            if (mirror) Mirror(copy);
            if (size != 1f) copy.transform.localScale *= size;
            Tints.Lay(copy, tint);
            copy.transform.SetParent(parent != null ? parent : _parent, true);
            if (!copy.activeSelf) copy.SetActive(true);
            return copy;
        }

        /// <summary>
        /// Puts a copy of a prepared piece (see <see cref="Pieces"/>) down. "upright" is how it is turned at angle 0, and
        /// "middle" the way from its own zero point to the middle of its underside, in metres.
        /// </summary>
        /// <param name="still">It would work, but may only look real here.</param>
        public GameObject Place(GameObject piece, string name, Quaternion upright, Vector3 middle, Vector3 to, float angle, float size, bool still = false, bool mirror = false, string tint = null)
        {
            GameObject copy = Object.Instantiate((Object)piece, _holder.transform, true).Cast<GameObject>();
            copy.name = name;
            if (still) Pieces.Decorate(copy);
            else if (_onlyLooks) World.Sleep.OnlyLooks(copy);
            else
                try { foreach (PhotonView view in copy.GetComponentsInChildren<PhotonView>(true)) view.sceneViewId = IdFor(view); }
                catch (InvalidOperationException ex)
                {
                    Core.Fail($"\"{name}\" only looks real: {ex.Message}");
                    Pieces.Decorate(copy);
                }
            if (!_onlyLooks) _things = Mix(_things, still ? name + " still" : name);
            Game.LightFix.NotTheTrucks(copy);
            Quaternion turned = Quaternion.Euler(0f, angle, 0f);
            if (mirror) (upright, middle) = (Mirrored(upright), Mirrored(middle));
            copy.transform.SetPositionAndRotation(to - turned * middle * size, turned * upright);
            if (mirror) Mirror(copy);
            if (size != 1f) copy.transform.localScale *= size;
            Tints.Lay(copy, tint);
            copy.transform.SetParent(_parent, true);
            if (!copy.activeSelf) copy.SetActive(true);
            return copy;
        }

        // ── Mirrored, as the game does with half of its own doors and cupboards: a size below zero ──

        private static Vector3 Mirrored(Vector3 v) => new(-v.x, v.y, v.z);
        /// <summary>What is left of the mirror is a swap along the object's own x: see <see cref="Mirror"/>.</summary>
        private static Quaternion Mirrored(Quaternion q) => new(q.x, -q.y, -q.z, q.w);

        /// <summary>Before it wakes up. Its hinges turn the other way then, so what they allow has to be swapped too.</summary>
        private void Mirror(GameObject copy)
        {
            Vector3 size = copy.transform.localScale;
            copy.transform.localScale = new Vector3(-size.x, size.y, size.z);
            if (_onlyLooks) return;
            foreach (ConfigurableJoint joint in copy.GetComponentsInChildren<ConfigurableJoint>(true))
            {
                if (Mathf.Abs(joint.axis.x) > 0.7f) continue; // a lid: up is still up
                SoftJointLimit low = joint.lowAngularXLimit, high = joint.highAngularXLimit;
                (float from, float to) = (-high.limit, -low.limit);
                (low.limit, high.limit) = (from, to);
                (joint.lowAngularXLimit, joint.highAngularXLimit) = (low, high);
            }
            // The physics can't mirror a model that only the graphics card has.
            foreach (MeshCollider hard in copy.GetComponentsInChildren<MeshCollider>(true))
            {
                if (hard.sharedMesh is not { } model || model == null || model.isReadable) continue;
                BoxCollider box = hard.gameObject.AddComponent<BoxCollider>();
                (box.center, box.size, box.isTrigger) = (model.bounds.center, model.bounds.size, hard.isTrigger);
                hard.enabled = false;
            }
        }

        /// <summary>Under the holder, so it doesn't wake up; it goes when the building is done.</summary>
        public GameObject Spare(GameObject original) => Object.Instantiate((Object)original, _holder.transform, true).Cast<GameObject>();

        private int IdFor(PhotonView view)
        {
            int id = FreeId();
            _ids = Mix(_ids, view.name + id);
            return id;
        }

        private int FreeId()
        {
            while (_nextId > 0 && PhotonView.Find(_nextId) != null) _nextId--;
            if (_nextId <= 0) throw new InvalidOperationException("there are no network IDs left");
            IdsUsed++;
            return _nextId--;
        }

        /// <summary>For an object of the level itself that should have had a network ID. Its Awake may have been already.</summary>
        public void GiveId(PhotonView view)
        {
            view.sceneViewId = IdFor(view);
            view.ViewID = view.sceneViewId;
        }

        /// <summary>
        /// How the house an original comes from is turned, when that is only a few degrees. Also forward and sideways: one leans 0.8 degrees,
        /// and its kitchen units stood askew beside each other. The catalogue is measured in the same way (old_ones in index.py).
        /// </summary>
        public Quaternion Straight(Transform original)
        {
            for (Transform t = original; t != null; t = t.parent)
                if (t.parent == _originals)
                    return Quaternion.Angle(t.rotation, Quaternion.identity) < 3f ? t.rotation : Quaternion.identity;
            return Quaternion.identity;
        }

        /// <summary>A new object whose parts are set up before their Awake runs.</summary>
        public GameObject New(string name, Vector3 at, int layer, Action<GameObject> setUp, float turn = 0f)
        {
            var made = new GameObject(name) { layer = layer };
            made.transform.SetParent(_holder.transform, false);
            made.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, turn, 0f));
            setUp(made);
            made.transform.SetParent(_parent, true);
            return made;
        }

        public void Done()
        {
            if (!_onlyLooks) Made = (_ids, _things);
            Object.Destroy(_holder);
        }
    }
}
