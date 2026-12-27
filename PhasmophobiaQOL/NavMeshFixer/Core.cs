using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2Cpp;
using MelonLoader;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;


namespace NavMeshFixer
{
    /// <summary>
    /// The event versions of maps (like Willow Street House at Easter) have navmeshes the game doesn't keep up to date:
    /// some are from before the map was changed, one is missing, so the ghost walks through walls or gets stuck. This
    /// gives the event versions the navmesh of the map's normal ("None") version, except the few the game updated itself (<see cref="KnownMaps"/>): that scene is loaded next to the event, but only its navmesh is used (see <see cref="Quarantine"/>),
    /// and the event's own navmesh is switched off. Nothing else of the event changes.
    /// </summary>
    public class Core : PhasmophobiaQOL.QolPart
    {
        public const string ModId = "NavMeshFixer";
        public override string Id => ModId;
        private const string NormalSeason = "None";
        private const float MissingVariantCheckSeconds = 20f;
        private const float AgentSearchRadius = 4f;

        public enum Phase { Idle, NotNeeded, Loading, Active, Failed }

        public static Core Instance { get; private set; }
        public static bool IsEnabled { get; private set; } = true;

        /// <summary>The event scene that was loaded last, like "Willow_Street_House Holiday"; empty outside a map.</summary>
        public string EventScene { get; private set; } = "";
        public Phase State { get; private set; } = Phase.Idle;
        public string StateText { get; private set; } = "Not on a map";
        public int AddedNavMeshes => _added.Count;
        public int GhostsMoved { get; private set; }

        private readonly List<NavMeshDataInstance> _added = new();
        private readonly List<Behaviour> _switchedOff = new();
        private readonly Queue<string> _log = new();
        private HashSet<string> _buildScenes;
        private string _fallback = "";
        private string _mapScene = "";
        private float _checkMissingAt = -1f;
        private float _relinkAt = -1f;
        private AsyncOperation _loading;
        private readonly List<NavMeshAgent> _hadNavMesh = new();

        public IEnumerable<string> RecentLog => _log.Reverse();

        public override void OnInitializeMelon()
        {
            Instance = this;
            FixerSettings.Load();
            IsEnabled = ModToggles.ModToggleHelper.IsEnabled(ModId, true);
            ModToggles.ModToggleHelper.Register(ModId, "NavMesh Fixer", true, SetModEnabled);
            ModLog.Msg($"NavMesh Fixer loaded ({(IsEnabled ? "on" : "off")}).");
        }

        /// <summary>The settings, and what the mod is doing, on Mod Manager's Settings tab.</summary>
        public override void OnLateInitializeMelon()
        {
            if (!KnownMaps.IsMeasuredVersion)
                ModLog.Msg($"The event maps were checked in game version {KnownMaps.MeasuredVersion}; this is {Application.version}. Maps the game changed since then get the normal map's navmesh to be safe.");
            StatusRows.Register();
        }

        public void SetMode(string mode)
        {
            FixerSettings.Edit(s => s.Mode = mode);
            Reconsider();
        }

        public void SetModEnabled(bool enabled)
        {
            IsEnabled = enabled;
            Log($"Mod turned {(enabled ? "on" : "off")}");
            Reconsider();
        }

        // ── Scenes ──────────────────────────────────────────────────────────────

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            if (Quarantined(sceneName))
            {
                UseFallback(SceneManager.GetSceneByName(sceneName));
                return;
            }

            if (sceneName.StartsWith("Main", StringComparison.OrdinalIgnoreCase) || sceneName.Equals("Training", StringComparison.OrdinalIgnoreCase))
            {
                Stop("Not on a map");
                _mapScene = "";
                EventScene = "";
                return;
            }

            // The map itself: its event version follows. Some maps have none for some events; then check later whether there is a navmesh at all.
            if (InBuild(sceneName + " " + NormalSeason))
            {
                _mapScene = sceneName;
                EventScene = "";
                State = Phase.Idle;
                StateText = "Waiting for the rest of the map to load";
                _checkMissingAt = Time.unscaledTime + MissingVariantCheckSeconds;
                return;
            }

            int space = sceneName.LastIndexOf(' ');
            if (space <= 0 || !InBuild(sceneName[..space] + " " + NormalSeason)) return;
            _checkMissingAt = -1f;
            EventScene = sceneName;
            Reconsider();
        }

        public override void OnSceneWasUnloaded(int buildIndex, string sceneName)
        {
            bool current = sceneName.Equals(_fallback, StringComparison.OrdinalIgnoreCase);
            if (Quarantine.Contains(sceneName) && !(current && State == Phase.Loading))
            {
                Quarantine.Remove(sceneName);
                if (current) _fallback = "";
            }
            if (sceneName.Equals(EventScene, StringComparison.OrdinalIgnoreCase))
            {
                Stop("Not on a map");
                EventScene = "";
            }
        }

        public override void OnUpdate()
        {
            float now = Time.unscaledTime;
            if (_checkMissingAt > 0f && now >= _checkMissingAt)
            {
                _checkMissingAt = -1f;
                CheckMissingVariant();
            }
            if (_relinkAt > 0f && now >= _relinkAt)
            {
                _relinkAt = -1f;
                GhostsMoved += RelinkAgents();
                CheckNewNavMesh();
            }
        }

        /// <summary>Decides again for the current map, after it loaded or after a setting changed, and applies or undoes the fix.</summary>
        public void Reconsider()
        {
            if (EventScene == "") return;
            string season = EventScene[(EventScene.LastIndexOf(' ') + 1)..];
            if (season.Equals(NormalSeason, StringComparison.OrdinalIgnoreCase))
            {
                Stop("Normal map, nothing to fix");
                State = Phase.NotNeeded;
                return;
            }

            bool noNavMesh = !HasOwnNavMesh(EventScene);
            bool fix = IsEnabled && FixerSettings.Current.ShouldFix(EventScene, noNavMesh);
            if (!fix)
            {
                Stop(!IsEnabled ? "The mod is off, the event's own navmesh is used"
                    : KnownMaps.Find(EventScene)?.UpToDate == true ? "Not needed, the game updated this map itself"
                    : "Not needed with the chosen setting");
                State = Phase.NotNeeded;
                return;
            }
            if (State is Phase.Loading or Phase.Active) return;

            int space = EventScene.LastIndexOf(' ');
            string map = space > 0 ? EventScene[..space] : EventScene; // the map itself, when the event has no version of it
            Start(map + " " + NormalSeason, noNavMesh ? "it has no navmesh" : "event version of the map");
        }

        /// <summary>For an event without its own version of the map: when the map ends up without any navmesh, use the normal one.</summary>
        private void CheckMissingVariant()
        {
            if (_mapScene == "" || EventScene != "" || State != Phase.Idle || !IsEnabled) return;
            if (MapHasNavMesh(_mapScene))
            {
                StateText = "The map has a navmesh";
                return;
            }
            EventScene = _mapScene;
            Start(_mapScene + " " + NormalSeason, "the map loaded without a navmesh");
        }

        // ── Fix ─────────────────────────────────────────────────────────────────

        private void Start(string fallback, string reason)
        {
            if (!InBuild(fallback))
            {
                State = Phase.Failed;
                StateText = $"The game has no \"{fallback}\"";
                return;
            }
            if (!Quarantine.Works())
            {
                State = Phase.Failed;
                StateText = "Can't load the normal map safely on this game version, the event's own navmesh stays";
                ModLog.Error(StateText + ". The mod needs an update.");
                return;
            }

            // Turned off and on again while it was still loading: that load is used, a second one would add the map twice.
            bool stillLoading = fallback.Equals(_fallback, StringComparison.OrdinalIgnoreCase) && _loading != null && !_loading.isDone;
            _fallback = fallback;
            Quarantine.Add(fallback);
            State = Phase.Loading;
            StateText = "Loading the normal map's navmesh";
            if (stillLoading) return;
            Log($"{Describe(EventScene)}: using the normal map's navmesh ({reason})");
            try
            {
                _loading = SceneManager.LoadSceneAsync(fallback, LoadSceneMode.Additive);
                if (_loading == null) throw new InvalidOperationException($"the game did not load \"{fallback}\"");
            }
            catch (Exception ex)
            {
                Quarantine.Remove(fallback);
                _fallback = "";
                State = Phase.Failed;
                StateText = $"Could not load the normal map: {ex.Message}";
                ModLog.Error(StateText);
            }
        }

        /// <summary>The normal map just loaded (its scripts were held back): take its navmesh, switch the rest off, and replace the event's navmesh.</summary>
        private void UseFallback(Scene fallback)
        {
            var roots = fallback.GetRootGameObjects();
            if (State != Phase.Loading || EventScene == "" || !fallback.name.Equals(_fallback, StringComparison.OrdinalIgnoreCase))
            {
                // Left the map, or the fix was turned off, while it was loading.
                foreach (GameObject root in roots) root.SetActive(false);
                SceneManager.UnloadSceneAsync(fallback);
                return;
            }

            foreach (GameObject root in roots)
                foreach (NavMeshSurface surface in root.GetComponentsInChildren<NavMeshSurface>(true))
                {
                    if (surface.navMeshData == null || !surface.enabled || !surface.gameObject.activeInHierarchy) continue;
                    Transform t = surface.transform;
                    NavMeshDataInstance instance = NavMesh.AddNavMeshData(surface.navMeshData, t.position, t.rotation);
                    if (instance.valid) _added.Add(instance);
                }
            foreach (GameObject root in roots) root.SetActive(false);

            if (_added.Count == 0)
            {
                State = Phase.Failed;
                StateText = "The normal map has no navmesh, the event's own one stays";
                ModLog.Error($"\"{fallback.name}\" has no navmesh; the event's own one stays.");
                SceneManager.UnloadSceneAsync(fallback);
                return;
            }

            _hadNavMesh.Clear();
            foreach (NavMeshAgent agent in UnityEngine.Object.FindObjectsOfType<NavMeshAgent>())
                if (agent.enabled && agent.isOnNavMesh) _hadNavMesh.Add(agent);

            int off = SwitchOffOwnNavMesh(EventScene);
            GhostsMoved = RelinkAgents();
            _relinkAt = Time.unscaledTime + 1f; // the navmesh changes take effect over the next frame
            State = Phase.Active;
            StateText = "Using the normal map's navmesh";
            Log($"Added {_added.Count} navmesh(es) of the normal map, switched off {off} of the event");
        }

        /// <summary>
        /// After a game update the normal map's navmesh may not fit the event any more. A ghost that could walk before and
        /// can't now shows that: then the event's own navmesh comes back.
        /// </summary>
        private void CheckNewNavMesh()
        {
            if (State != Phase.Active) return;
            bool lost = _hadNavMesh.Any(a => a != null && a.isActiveAndEnabled && !a.isOnNavMesh);
            _hadNavMesh.Clear();
            if (!lost) return;
            Stop("");
            State = Phase.Failed;
            StateText = "The normal map's navmesh doesn't fit here, the event's own one is used";
            ModLog.Error($"{Describe(EventScene)}: {StateText}.");
        }

        /// <summary>Takes the event's own navmeshes away: the game's NavMeshAdder and Unity's NavMeshSurface remove theirs when switched off.</summary>
        private int SwitchOffOwnNavMesh(string sceneName)
        {
            Scene scene = SceneManager.GetSceneByName(sceneName);
            if (!scene.IsValid() || !scene.isLoaded) return 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (NavMeshAdder adder in root.GetComponentsInChildren<NavMeshAdder>(true))
                    SwitchOff(adder);
                foreach (NavMeshSurface surface in root.GetComponentsInChildren<NavMeshSurface>(true))
                    SwitchOff(surface);
            }
            return _switchedOff.Count;
        }

        private void SwitchOff(Behaviour behaviour)
        {
            if (behaviour == null || !behaviour.enabled) return;
            behaviour.enabled = false;
            _switchedOff.Add(behaviour);
        }

        /// <summary>Undoes the fix: the normal map's navmesh goes, the event's own one comes back.</summary>
        private void Stop(string why)
        {
            _relinkAt = -1f;
            foreach (NavMeshDataInstance instance in _added)
                if (instance.valid) NavMesh.RemoveNavMeshData(instance);
            bool hadFix = _added.Count > 0;
            _added.Clear();

            foreach (Behaviour behaviour in _switchedOff)
                if (behaviour != null) behaviour.enabled = true;
            _switchedOff.Clear();
            _hadNavMesh.Clear();

            if (_fallback != "")
            {
                Scene fallback = SceneManager.GetSceneByName(_fallback);
                if (fallback.IsValid() && fallback.isLoaded) SceneManager.UnloadSceneAsync(fallback);
                else if (State != Phase.Loading)
                {
                    Quarantine.Remove(_fallback);
                    _fallback = "";
                }
            }

            if (hadFix)
            {
                GhostsMoved = RelinkAgents();
                _relinkAt = Time.unscaledTime + 1f;
                Log("Back to the event's own navmesh");
            }
            State = Phase.Idle;
            StateText = why;
        }

        /// <summary>Puts every NavMeshAgent that lost its navmesh on the nearest spot of the new one.</summary>
        private int RelinkAgents()
        {
            int moved = 0;
            foreach (NavMeshAgent agent in UnityEngine.Object.FindObjectsOfType<NavMeshAgent>())
            {
                try
                {
                    if (agent == null || !agent.enabled || agent.isOnNavMesh) continue;
                    if (NavMesh.SamplePosition(agent.transform.position, out NavMeshHit hit, AgentSearchRadius, agent.areaMask) && agent.Warp(hit.position))
                        moved++;
                }
                catch (Exception ex)
                {
                    ModLog.Error($"Could not move {agent?.name} onto the navmesh: {ex.Message}");
                }
            }
            if (moved > 0) Log($"Moved {moved} ghost(s)/agent(s) onto the navmesh");
            return moved;
        }

        // ── Helpers ─────────────────────────────────────────────────────────────

        /// <summary>Whether the event scene, or the map under it, brings navmesh data of its own.</summary>
        private static bool HasOwnNavMesh(string eventScene)
        {
            string map = eventScene.Contains(' ') ? eventScene[..eventScene.LastIndexOf(' ')] : eventScene;
            foreach (string name in new[] { eventScene, map })
            {
                Scene scene = SceneManager.GetSceneByName(name);
                if (!scene.IsValid() || !scene.isLoaded) continue;
                foreach (GameObject root in scene.GetRootGameObjects())
                    if (root.GetComponentsInChildren<NavMeshSurface>(true).Any(s => s.navMeshData != null && s.gameObject.activeInHierarchy))
                        return true;
            }
            return false;
        }

        /// <summary>Whether there is walkable navmesh anywhere near the map's objects.</summary>
        private static bool MapHasNavMesh(string map)
        {
            Scene scene = SceneManager.GetSceneByName(map);
            if (!scene.IsValid() || !scene.isLoaded) return true;
            foreach (GameObject root in scene.GetRootGameObjects())
                if (NavMesh.SamplePosition(root.transform.position, out NavMeshHit _, 50f, NavMesh.AllAreas))
                    return true;
            return false;
        }

        private static bool Quarantined(string sceneName) => Quarantine.Contains(sceneName);

        private bool InBuild(string sceneName)
        {
            if (_buildScenes == null)
            {
                _buildScenes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < SceneManager.sceneCountInBuildSettings; i++)
                    _buildScenes.Add(Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(i)));
            }
            return _buildScenes.Contains(sceneName);
        }

        public static string Describe(string scene)
        {
            if (string.IsNullOrEmpty(scene)) return "";
            int space = scene.LastIndexOf(' ');
            return space <= 0 ? KnownMaps.Readable(scene) : $"{KnownMaps.Readable(scene[..space])} ({scene[(space + 1)..]})";
        }

        private void Log(string line)
        {
            ModLog.Msg(line);
            _log.Enqueue($"{DateTime.Now:HH:mm} {line}");
            while (_log.Count > 8) _log.Dequeue();
        }

        public override void OnDeinitializeMelon() => Stop("Stopped");
    }
}
