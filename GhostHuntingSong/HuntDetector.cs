using System;
using Il2Cpp;
using MelonLoader;
using UnityEngine;
using UnityEngine.AI;

namespace GhostHuntingSong.Game
{
    /// <summary>
    /// Efficiently detects ghost hunt state and caches ghost and player game objects
    /// to avoid expensive scene-wide string searches (GameObject.Find) every frame.
    /// </summary>
    public class HuntDetector
    {
        private static readonly string[] PreferredGhostNames = { "Ghost_Main", "Ghost", "GhostPlayer", "GhostObject", "Ghost(Clone)" };

        private GameObject _ghost;
        private GhostAI _ghostAI;
        private GameObject _loopNoiseCube;

        private bool _isHunting = false;
        private bool _reportedLevel, _reportedNoise;
        private float _nextSearchTime = 0f;
        private const float SearchInterval = 0.5f;

        private static bool IsObjectAlive(GameObject go)
        {
            if (go == null) return false;
            try
            {
                return go.transform != null;
            }
            catch
            {
                return false;
            }
        }

        public bool IsHunting => _isHunting;
        /// <summary>True on a map, false in the lobby and while loading.</summary>
        public bool OnMap => IsObjectAlive(_ghost);
        /// <summary>The ghost, or null. <see cref="Update"/> looks for it twice a second, not every frame.</summary>
        public GameObject Ghost => IsObjectAlive(_ghost) ? _ghost : null;

        /// <summary>The sound the ghost itself makes while hunting. The game moves it to the sound channel of the ghost's floor.</summary>
        public AudioSource GhostSound => _loopNoiseCube != null ? _loopNoiseCube.GetComponent<AudioSource>() : null;

        public event Action OnHuntStarted;
        public event Action OnHuntEnded;

        /// <summary>
        /// Updates hunt state. Throttles scene searches when objects are missing.
        /// </summary>
        public void Update()
        {
            float now = Time.time;

            // Periodically refresh the references if missing (e.g. level start)
            if (!IsObjectAlive(_ghost) || !IsObjectAlive(_loopNoiseCube))
            {
                if (now >= _nextSearchTime)
                {
                    _nextSearchTime = now + SearchInterval;
                    AcquireGameObjects();
                }
            }

            bool currentlyHunting = CheckIsHunting();

            if (currentlyHunting && !_isHunting)
            {
                if (!IsObjectAlive(_ghost))
                {
                    AcquireGameObjects();
                }

                _isHunting = true;
                ModLog.Msg("Ghost hunt started!");
                OnHuntStarted?.Invoke();
            }
            else if (!currentlyHunting && _isHunting)
            {
                _isHunting = false;
                ModLog.Msg("Ghost hunt ended. Resetting environment...");
                OnHuntEnded?.Invoke();
            }
        }

        private bool CheckIsHunting()
        {
            if (_loopNoiseCube != null)
            {
                try
                {
                    return _loopNoiseCube.activeInHierarchy;
                }
                catch
                {
                    _loopNoiseCube = null;
                }
            }

            // Without the noise object, the ghost's own "is hunting" flag, which the game sets for every player.
            try
            {
                return _ghostAI != null && _ghostAI.field_Public_Boolean_6;
            }
            catch
            {
                _ghostAI = null;
                return false;
            }
        }

        private void AcquireGameObjects()
        {
            bool byName = false;
            try
            {
                LevelController level = LevelController.field_Public_Static_LevelController_0;
                if (level == null) return; // in the lobby or loading: there is no ghost to look for
                _ghostAI = level.field_Public_GhostAI_0;
                if (_ghostAI == null) return; // not there yet
            }
            catch (Exception ex)
            {
                byName = true;
                if (!_reportedLevel) ModLog.Error($"Could not ask the game for its ghost, so it is looked up by name: {ex.Message}");
                _reportedLevel = true;
            }

            if (!IsObjectAlive(_ghost))
            {
                _ghost = byName ? FindGhostEntity() : _ghostAI.gameObject;
                if (_ghost != null)
                {
                    ModLog.Msg($"Located ghost entity for 3D audio tracking: '{_ghost.name}' at {_ghost.transform.position}.");
                }
            }

            if (_loopNoiseCube == null)
            {
                if (_ghost != null)
                {
                    try
                    {
                        Transform t = _ghost.transform.Find("Loop Noise Cube.1") ?? _ghost.transform.Find("Loop Noise Cube");
                        if (t != null)
                            _loopNoiseCube = t.gameObject;
                    }
                    catch { }
                }

                if (_loopNoiseCube == null && byName)
                {
                    _loopNoiseCube = GameObject.Find("Loop Noise Cube.1") ?? GameObject.Find("Loop Noise Cube");
                }

                if (_loopNoiseCube == null && !byName && !_reportedNoise)
                {
                    _reportedNoise = true;
                    ModLog.Msg("The ghost's hunt noise isn't found; its hunting flag is used to notice hunts.");
                }
            }
        }

        private GameObject FindGhostEntity()
        {
            for (int i = 0; i < PreferredGhostNames.Length; i++)
            {
                var candidate = GameObject.Find(PreferredGhostNames[i]);
                if (candidate != null)
                    return candidate;
            }

            try
            {
                var allAgents = UnityEngine.Object.FindObjectsOfType<NavMeshAgent>();
                if (allAgents != null)
                {
                    for (int i = 0; i < allAgents.Length; i++)
                    {
                        var agent = allAgents[i];
                        if (agent == null) continue;
                        var go = agent.gameObject;
                        if (go == null) continue;

                        string name = go.name ?? string.Empty;
                        if (name.IndexOf("Ghost", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            name.IndexOf("Player", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            return go;
                        }
                    }
                }
            }
            catch { }

            return null;
        }

        /// <summary>
        /// Resets cached objects on scene / level changes.
        /// </summary>
        public void Reset()
        {
            bool wasHunting = _isHunting;
            _isHunting = false;
            _ghost = null;
            _ghostAI = null;
            _loopNoiseCube = null;
            _nextSearchTime = Time.time + 1.5f;

            if (wasHunting)
            {
                OnHuntEnded?.Invoke();
            }
        }
    }
}
