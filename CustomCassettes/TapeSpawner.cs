using System;
using System.Collections.Generic;
using System.IO;
using Il2Cpp;
using Il2CppPhoton.Pun;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace CustomCassettes
{
    /// <summary>
    /// Clones one of the map's own tapes, so every custom tape keeps the original's mesh, physics,
    /// sounds, grabbing, VR support and ghost interaction. Only the song and network ID differ.
    /// </summary>
    public static class TapeSpawner
    {
        /// <summary>The working cassette players of this level, the lowest network ID first, so that everybody has the same first one.</summary>
        public static List<CassettePlayer> FindPlayers()
        {
            var players = new List<CassettePlayer>();
            foreach (CassettePlayer player in Object.FindObjectsOfType<CassettePlayer>()) // only active ones
                if (player != null && player.cassetteSocket != null) players.Add(player);
            players.Sort((a, b) => IdOf(a).CompareTo(IdOf(b)));
            return players;
        }

        public static int IdOf(CassettePlayer player)
        {
            PhotonView view = player.GetComponent<PhotonView>();
            return view != null ? view.ViewID : 0;
        }

        /// <summary>Adds a tape for every song, in free spots next to an original tape, or around the player when there is none.</summary>
        public static List<TapeInfo> Spawn(CassettePlayer player, List<string> songs, Dictionary<string, AudioClip> clips, out int templateId)
        {
            var added = new List<TapeInfo>();
            templateId = 0;
            if (!FindOriginal(player, 0, out Equipment template)) return added;
            bool lies = template.gameObject.activeInHierarchy;
            templateId = lies ? template.GetComponent<PhotonView>().ViewID : 0;

            TapePlacer placer = lies ? new TapePlacer(template.GetComponent<Collider>().bounds, template.transform.position) : TapePlacer.Around(player, template);
            for (int i = 0; i < songs.Count; i++)
            {
                if (!clips.TryGetValue(songs[i], out AudioClip clip) || clip == null) continue;

                // Counting down from the top keeps clear of the map's IDs.
                var tape = new TapeInfo { Title = Path.GetFileNameWithoutExtension(songs[i]), Length = clip.length, ViewId = PhotonNetwork.MAX_VIEW_IDS - 1 - i };
                if (Add(player, tape, clip, i, template, placer.Next)) added.Add(tape);
            }
            return added;
        }

        /// <summary>Adds the tapes the host has, with the same network IDs and in the same places.</summary>
        public static int SpawnShared(CassettePlayer player, List<TapeInfo> tapes, int templateId, Func<TapeInfo, AudioClip> findClip)
        {
            if (!FindOriginal(player, templateId, out Equipment template)) return 0;
            int added = 0;
            foreach (TapeInfo tape in tapes)
                if (Add(player, tape, findClip(tape), PhotonNetwork.MAX_VIEW_IDS - 1 - tape.ViewId, template, () => tape.Position)) added++;
            return added;
        }

        private static bool FindOriginal(CassettePlayer player, int templateId, out Equipment template)
        {
            PhotonView view = templateId > 0 ? PhotonView.Find(templateId) : null;
            template = view != null ? view.GetComponent<Equipment>() : null;
            if (template == null || GetTape(template) == null) template = FindTemplate(player) ?? FindStored();
            if (template == null) ModLog.Error("No original cassette tape found to copy.");
            return template != null;
        }

        private static bool Add(CassettePlayer player, TapeInfo info, AudioClip clip, int index, Equipment template, Func<Vector3> place)
        {
            if (PhotonView.Find(info.ViewId) != null)
            {
                ModLog.Error($"Network ID {info.ViewId} is already in use, skipped '{info.Title}'.");
                return false;
            }

            // Cloning under an inactive parent delays Awake() until the clone has its own network ID.
            // With the original's ID, Photon would treat it as a duplicate and destroy the original tape.
            var holder = new GameObject("CustomCassettes_Holder");
            holder.SetActive(false);
            SceneManager.MoveGameObjectToScene(holder, player.gameObject.scene);
            try
            {
                Equipment tape = CreateTape(template, holder.transform, clip, info.ViewId, index);
                info.Position = place();
                tape.transform.position = info.Position;
                // Activates it, runs Awake(). Under a stored tape's parent, which is switched off, it would stay asleep.
                tape.transform.SetParent(template.gameObject.activeInHierarchy ? template.transform.parent : null, true);
                Physics.SyncTransforms();
                player.cassetteSocket.acceptedEquipment?.Add(tape);

                int actualId = tape.GetComponent<PhotonView>().ViewID;
                if (actualId != info.ViewId)
                    ModLog.Error($"'{info.Title}' registered with network ID {actualId}, expected {info.ViewId}.");
                ModLog.Msg($"Added tape '{info.Title}' ({clip.length:F0}s) at {info.Position.ToString()}, network ID {actualId}.");
                return true;
            }
            finally
            {
                Object.Destroy(holder);
            }
        }

        /// <summary>
        /// The map's tape closest to the player. Since 0.21.1.0 the socket takes anything with a cassette on it, so its
        /// list of accepted tapes may be empty; the tapes are searched in the level instead.
        /// </summary>
        private static Equipment FindTemplate(CassettePlayer player)
        {
            Equipment best = null;
            float bestDistance = float.MaxValue;
            foreach (Equipment tape in Object.FindObjectsOfType<Equipment>()) // only active ones
            {
                if (tape == null || GetTape(tape) == null || tape.GetComponent<PhotonView>() == null || tape.GetComponent<Collider>() == null) continue;

                float distance = Vector3.Distance(tape.transform.position, player.transform.position);
                if (distance >= bestDistance) continue;
                best = tape;
                bestDistance = distance;
            }
            return best;
        }

        /// <summary>
        /// On a map of the Map Maker without tapes: the one that mod keeps at hand, switched off, for a map with a cassette
        /// player (its Works.TapeFor).
        /// </summary>
        private static Equipment FindStored()
        {
            Equipment first = null;
            foreach (Equipment tape in Resources.FindObjectsOfTypeAll<Equipment>())
            {
                if (tape == null || tape.gameObject.activeInHierarchy || GetTape(tape) == null || tape.GetComponent<PhotonView>() == null || tape.GetComponent<BoxCollider>() == null) continue;
                if (first == null || string.CompareOrdinal(tape.name, first.name) < 0) first = tape; // the same for everybody
            }
            return first;
        }

        private static CassetteTape GetTape(Equipment equipment)
        {
            LoreAsset lore = equipment.field_Public_LoreAsset_0;
            return lore != null ? lore.TryCast<CassetteTape>() : null;
        }

        private static Equipment CreateTape(Equipment template, Transform holder, AudioClip clip, int viewId, int index)
        {
            GameObject clone = Object.Instantiate((Object)template.gameObject, holder, true).Cast<GameObject>();
            clone.name = $"CustomCassette_{clip.name}";
            clone.transform.rotation = template.gameObject.activeInHierarchy ? template.transform.rotation : Quaternion.identity;
            clone.GetComponent<PhotonView>().sceneViewId = viewId;

            // The lore ID is deliberately kept, so no unknown ID can end up in the save file.
            CassetteTape song = Object.Instantiate((Object)GetTape(template)).Cast<CassetteTape>();
            song.name = clip.name;
            song.audioTrack = clip;
            song.audioPlaybackTime = 0f;

            Equipment equipment = clone.GetComponent<Equipment>();
            equipment.field_Public_LoreAsset_0 = song;
            Tint(clone.transform, index);
            return equipment;
        }

        /// <summary>Gives each tape its own colour (red first), since they share one label.</summary>
        private static void Tint(Transform tape, int index)
        {
            Transform mesh = tape.Find("Mesh Manager");
            if (mesh == null) return;

            Color color = Color.HSVToRGB(index * 0.382f % 1f, 0.6f, 1f);
            foreach (Renderer renderer in mesh.GetComponentsInChildren<Renderer>(true))
            {
                Material material = renderer.material;
                if (material != null && material.HasProperty("_BaseColor"))
                    material.SetColor("_BaseColor", color);
            }
        }
    }

    /// <summary>Finds free, supported spots around the original tape or the player; stacks on top of it if there are none.</summary>
    public sealed class TapePlacer
    {
        private const int Rings = 4;
        private const float Gap = 0.02f, Above = 0.005f;
        private const float Uneven = 0.1f; // how much higher or lower than the player's underside the table may be

        private readonly Bounds _bounds;
        private readonly Vector3 _origin;
        private readonly Queue<Vector3> _offsets = new();
        private readonly bool _search;
        private readonly float _pile;
        private int _stacked;

        /// <summary>Around a cassette player, on whatever it stands on.</summary>
        public static TapePlacer Around(CassettePlayer player, Equipment tape)
        {
            BoxCollider box = tape.GetComponent<BoxCollider>();
            Vector3 scale = tape.transform.lossyScale, middle = Vector3.Scale(box.center, scale), size = Vector3.Scale(box.size, scale);
            Collider body = player.GetComponent<Collider>();
            Bounds at = body != null ? body.bounds : new Bounds(player.transform.position, Vector3.zero);
            var origin = new Vector3(at.center.x, at.min.y + size.y / 2f - middle.y, at.center.z);
            return new TapePlacer(new Bounds(origin + middle, size), origin, true, at.size.y);
        }

        /// <param name="search">Look for the height of the table at each spot; otherwise it is that of the original tape.</param>
        /// <param name="pile">How high the pile starts when nothing is free.</param>
        public TapePlacer(Bounds bounds, Vector3 origin, bool search = false, float pile = 0f)
        {
            _search = search;
            _pile = pile;
            _bounds = bounds;
            _origin = origin;

            for (int ring = 1; ring <= Rings; ring++)
                for (int x = -ring; x <= ring; x++)
                    for (int z = -ring; z <= ring; z++)
                        if (Math.Max(Math.Abs(x), Math.Abs(z)) == ring)
                            _offsets.Enqueue(new Vector3(x * (bounds.size.x + Gap), Above, z * (bounds.size.z + Gap)));
        }

        public Vector3 Next()
        {
            while (_offsets.Count > 0)
            {
                Vector3 offset = _offsets.Dequeue();
                if (_search && !OnTable(ref offset)) continue;
                if (IsFree(offset) && IsSupported(offset))
                    return _origin + offset;
            }

            _stacked++;
            return _origin + Vector3.up * (_pile + _stacked * (_bounds.size.y + 0.003f));
        }

        private bool OnTable(ref Vector3 offset)
        {
            float under = _bounds.min.y;
            var from = new Vector3(_bounds.center.x + offset.x, under + Uneven, _bounds.center.z + offset.z);
            if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, 2f * Uneven, Physics.AllLayers, QueryTriggerInteraction.Ignore)) return false;
            offset.y = hit.point.y - under + Above;
            return true;
        }

        private bool IsFree(Vector3 offset) =>
            !Physics.CheckBox(_bounds.center + offset, _bounds.extents, Quaternion.identity,
                Physics.AllLayers, QueryTriggerInteraction.Ignore);

        private bool IsSupported(Vector3 offset)
        {
            Vector3 center = _bounds.center + offset;
            for (int x = -1; x <= 1; x += 2)
            {
                for (int z = -1; z <= 1; z += 2)
                {
                    var corner = new Vector3(center.x + x * _bounds.extents.x * 0.9f, center.y, center.z + z * _bounds.extents.z * 0.9f);
                    if (!Physics.Raycast(corner, Vector3.down, _bounds.extents.y + 0.02f, Physics.AllLayers, QueryTriggerInteraction.Ignore))
                        return false;
                }
            }
            return true;
        }
    }
}
