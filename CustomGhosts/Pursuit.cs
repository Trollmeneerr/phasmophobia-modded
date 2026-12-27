using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2Cpp;
using UnityEngine;
using UnityEngine.AI;
using HuntLogic = Il2Cpp.ObjectPublicGhNaPhGaLeSoObPlLiPlUnique;

namespace CustomGhosts
{
    /// <summary>The players in the game, where their bodies are, and whether the hunt has already killed them.</summary>
    internal static class Players
    {
        // HuntLogic keeps the players it has killed in a list here (the game's sight and kill checks skip them).
        internal const int KilledListOffset = 0x80;

        public static IEnumerable<Player> All()
        {
            var spots = Network.prop_Network_0?.field_Public_List_1_PlayerSpot_0;
            if (spots == null) yield break;
            for (int i = 0; i < spots.Count; i++)
            {
                Player player = null;
                try { player = spots[i]?.player; } catch { }
                if (player != null) yield return player;
            }
        }

        /// <summary>Where a player's body is: the object the game's own kill checks use (at chest height).</summary>
        public static Vector3 BodyOf(Player player)
        {
            try { GameObject body = player.field_Public_GameObject_0; if (body != null) return body.transform.position; } catch { }
            return player.transform.position;
        }

        public static bool KilledThisHunt(HuntLogic hunt, Player player)
        {
            if (!HuntCode.KilledListKnown) return false;
            try
            {
                IntPtr list = Marshal.ReadIntPtr(hunt.Pointer + KilledListOffset);
                return list != IntPtr.Zero && new Il2CppSystem.Collections.Generic.List<Player>(list).Contains(player);
            }
            catch { return false; }
        }

        public static bool Same(Player a, Player b) => a != null && b != null && a.Pointer == b.Pointer;

        public static Player FromPhoton(Il2CppPhoton.Realtime.Player photon)
        {
            if (photon == null) return null;
            var spots = Network.prop_Network_0?.field_Public_List_1_PlayerSpot_0;
            if (spots == null) return null;
            for (int i = 0; i < spots.Count; i++)
            {
                try { if (spots[i]?.photonPlayer != null && spots[i].photonPlayer.ActorNumber == photon.ActorNumber) return spots[i].player; } catch { }
            }
            return null;
        }
    }

    /// <summary>
    /// Hundun can't see or hear, so on its own it wanders anywhere. From further than 6 m it is drawn towards the nearest
    /// player, but never straight at them: each leg goes through a waypoint off to the side of the direct line, aimed at a
    /// rough spot near the player, so it takes long, roundabout paths. Within 6 m it gets no help at all: the game's own
    /// blind, deaf wandering decides, so it only finds you by bumping into you.
    /// </summary>
    internal static class HundunRoute
    {
        private static Vector3? _waypoint;
        private static float _replanAt, _nextNearCheck;
        private static int _legs;
        private static bool _near;

        /// <summary>Closer than this, it gets no help at all: the game's own (blind, deaf) wandering decides.</summary>
        private const float LeaveAloneWithin = 6f;

        public static void Reset()
        {
            _waypoint = null;
            _legs = 0;
            _near = false;
            _nextNearCheck = 0f;
        }

        public static void Steer(HuntLogic hunt, GhostAI ghost, NavMeshAgent agent)
        {
            if (!agent.isOnNavMesh) return;
            Vector3 at = ghost.transform.position;

            // Near a player it is left to the game: no nudging towards anyone up close.
            if (Time.time >= _nextNearCheck)
            {
                _nextNearCheck = Time.time + 0.5f;
                bool near = Nearest(hunt, at, out _) < LeaveAloneWithin;
                if (near && !_near) Core.Log("Hundun: close to a player; no more steering until it's further away");
                if (near) _waypoint = null; // it finishes the leg it is on, then the game picks where it goes
                if (!near && _near) _replanAt = 0f;
                _near = near;
            }
            if (_near) return;

            bool arrived = _waypoint.HasValue && !agent.pathPending && Vector3.Distance(at, _waypoint.Value) < 1.2f;
            if (!_waypoint.HasValue || arrived || Time.time >= _replanAt) Plan(hunt, at);
            if (_waypoint.HasValue && Vector3.Distance(agent.destination, _waypoint.Value) > 0.5f) agent.SetDestination(_waypoint.Value);
        }

        private static void Plan(HuntLogic hunt, Vector3 at)
        {
            float best = Nearest(hunt, at, out Player nearest);
            _replanAt = Time.time + 10f;
            if (nearest == null || best < LeaveAloneWithin) { _waypoint = null; return; }

            // It only has a feeling for where the player is: a spot up to 3 m off. It goes there the long way round:
            // part of the way, then 3-7 m to one side.
            Vector3 feeling = Players.BodyOf(nearest) + Flat(UnityEngine.Random.insideUnitCircle * 3f);
            Vector3 toward = feeling - at;
            Vector3 side = Vector3.Cross(toward.normalized, Vector3.up) * (UnityEngine.Random.Range(3f, 7f) * (UnityEngine.Random.value < 0.5f ? -1f : 1f));
            Vector3 aim = at + toward * UnityEngine.Random.Range(0.35f, 0.65f) + side;
            const string kind = "detour";

            if (!Reachable(at, aim, out Vector3 point) && !Reachable(at, feeling, out point))
            {
                _waypoint = null;
                return;
            }
            _waypoint = point;
            if (_legs++ % 5 == 0) Core.Log($"Hundun: heading {kind} {nearest.name}, {best:0} m away (waypoint {point})");
        }

        /// <summary>The distance to the nearest player still alive this hunt.</summary>
        private static float Nearest(HuntLogic hunt, Vector3 at, out Player nearest)
        {
            nearest = null;
            float best = float.MaxValue;
            foreach (Player p in Players.All())
            {
                if (Players.KilledThisHunt(hunt, p)) continue;
                float d = Vector3.Distance(at, Players.BodyOf(p));
                if (d < best) { best = d; nearest = p; }
            }
            return best;
        }

        private static Vector3 Flat(Vector2 v) => new(v.x, 0f, v.y);

        private static bool Reachable(Vector3 from, Vector3 aim, out Vector3 point)
        {
            point = aim;
            if (!NavMesh.SamplePosition(aim, out NavMeshHit hit, 3f, NavMesh.AllAreas)) return false;
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(from, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) return false;
            point = hit.position;
            return true;
        }
    }

    /// <summary>
    /// Dybbuk spares whoever smudges it: for the rest of that hunt it can't see, hear or kill them, and instead
    /// runs straight at the nearest player who didn't smudge it (the opposite of a Banshee, which only wants one person).
    /// Everyone who smudges it during the hunt is spared. If nobody else is left alive (or playing solo), it hunts the
    /// smudgers like normal again.
    /// </summary>
    internal static class DybbukGrudge
    {
        private static readonly List<Player> _smudgers = new();
        private static float _nextChase;
        private static Vector3? _chaseTo;
        private static Player _chasing;
        private static bool _noOneLeftLogged;

        public static bool Active => _smudgers.Count > 0;

        public static void Reset()
        {
            _smudgers.Clear();
            _chaseTo = null;
            _chasing = null;
            _noOneLeftLogged = false;
        }

        public static void SmudgedBy(WhiteSage sage)
        {
            Player who = null;
            try { who = Players.FromPhoton(sage?.GetComponent<Il2CppPhoton.Pun.PhotonView>()?.Owner); } catch { }
            if (who == null && sage != null)
            {
                // Nobody owns it (dropped): whoever is closest to the smoke.
                float best = float.MaxValue;
                foreach (Player p in Players.All())
                {
                    float d = Vector3.Distance(Players.BodyOf(p), sage.transform.position);
                    if (d < best) { best = d; who = p; }
                }
            }
            if (who == null || _smudgers.Exists(p => Players.Same(p, who))) return;
            _smudgers.Add(who);
            Core.Log($"Dybbuk: {who.name} smudged it; it leaves them alone and goes after everyone else for the rest of this hunt");
        }

        private static bool IsSmudger(Player player) => _smudgers.Exists(p => Players.Same(p, player));

        /// <summary>The nearest living player who didn't smudge it, or null if there is none.</summary>
        private static Player NearestVictim(HuntLogic hunt, Vector3 from)
        {
            Player nearest = null;
            float best = float.MaxValue;
            foreach (Player p in Players.All())
            {
                if (IsSmudger(p) || Players.KilledThisHunt(hunt, p)) continue;
                float d = Vector3.Distance(from, Players.BodyOf(p));
                if (d < best) { best = d; nearest = p; }
            }
            return nearest;
        }

        /// <summary>True for a smudger, while someone else is still alive to go after.</summary>
        public static bool Ignores(HuntLogic hunt, Player player)
        {
            if (!Active || player == null || !IsSmudger(player)) return false;
            if (NearestVictim(hunt, Players.BodyOf(player)) != null) return true;
            if (!_noOneLeftLogged)
            {
                _noOneLeftLogged = true;
                Core.Log("Dybbuk: nobody who didn't smudge it is left; it hunts the smudgers again");
            }
            return false;
        }

        public static void Chase(HuntLogic hunt, GhostAI ghost, NavMeshAgent agent)
        {
            if (!Active || !agent.isOnNavMesh) return;
            if (Time.time >= _nextChase)
            {
                _nextChase = Time.time + 0.25f;
                Player victim = NearestVictim(hunt, ghost.transform.position);
                if (victim == null) { _chaseTo = null; _chasing = null; return; }
                if (!Players.Same(victim, _chasing))
                {
                    _chasing = victim;
                    Core.Log($"Dybbuk: going after {victim.name}");
                }
                if (NavMesh.SamplePosition(Players.BodyOf(victim), out NavMeshHit hit, 2f, NavMesh.AllAreas)) _chaseTo = hit.position;
            }
            // Every frame, so the hunt's own wandering doesn't pull it away.
            if (_chaseTo.HasValue && Vector3.Distance(agent.destination, _chaseTo.Value) > 0.75f) agent.SetDestination(_chaseTo.Value);
        }
    }

    /// <summary>The game's kill attempt on a player during a hunt (the real one and its copies).</summary>
    [HarmonyPatch]
    internal static class KillAttemptPatch
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods() => HuntCode.Kill;

        private static bool Prefix(HuntLogic __instance, Player __0, ref bool __result)
        {
            try
            {
                if (Behaviours.CustomOf(__instance.field_Private_GhostAI_0) != GhostTypes.Dybbuk) return true;
                if (!DybbukGrudge.Ignores(__instance, __0)) return true;
                __result = false;
                return false;
            }
            catch (Exception ex) { Core.FailOnce("kill", "Checking whether Dybbuk spares a player went wrong: " + ex); return true; }
        }
    }
}
