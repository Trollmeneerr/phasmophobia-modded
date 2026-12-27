using System;
using Il2Cpp;
using UnityEngine;
using UnityEngine.AI;
using HuntLogic = Il2Cpp.ObjectPublicGhNaPhGaLeSoObPlLiPlUnique;
using TorchKind = Il2Cpp.Torch.EnumNPublicSealedvanoblinan5vUnique;

namespace CustomGhosts
{
    /// <summary>
    /// A Weeping Angel's hunting speed depends on who looks at it. With a flashlight pointed at it, it all but freezes;
    /// while someone only looks at it, it walks at the normal speed; while nobody looks, it is terrifyingly fast.
    ///
    /// The host decides, for every player: which way they look, and whether their flashlight is on and where it points,
    /// are copied to the host by the game. A flashlight counts in the hand, on the shoulder (put away but still on) and
    /// on the head; one lying on the ground doesn't, and neither do UV lights and D.O.T.S.
    /// </summary>
    public static class WeepingAngel
    {
        /// <summary>The hooks only this ghost needs; Core.PatchAll applies them. Same fields as Core.Hooks.</summary>
        internal static readonly (Type hook, Func<bool> found, string lost)[] Hooks = { };

        // ---- Tuning ----

        // Speeds in m/s at 100% ghost speed.
        private const float LitSpeed = 0.15f, WatchedSpeed = 1.7f, UnseenSpeed = 3.5f;

        /// <summary>Seconds between two looks at who sees it, and how long it stays slow after the light or the last eye leaves it.</summary>
        private const float CheckEvery = 0.05f, Hold = 0.12f;

        // Being lit: within the bright inner part of the beam. To stay lit it may be this many degrees further out (but
        // never outside the beam), so it doesn't flicker at the edge. Another player's flashlight arrives a bit late and
        // follows their animated hand, so that gets some degrees extra.
        private const float LitStayExtra = 6f, RemoteTorchExtra = 6f;

        // Being watched: degrees from the middle of the player's view (so a cone of 60 degrees in all), and metres.
        // A bit wider to stay watched, so it doesn't flicker at the edge.
        private const float ViewAngle = 30f, ViewStayAngle = 33f, ViewRange = 20f;

        // The game doesn't let another player's head tilt further than 30 degrees up and 35 down, even if they look
        // further. From a little before that, only the direction sideways counts for a ghost that is higher or lower still.
        private const float HeadUpLimit = 28f, HeadDownLimit = -33f;

        /// <summary>Points of the ghost to look at, in metres above its feet: one that is seen is enough.</summary>
        private static readonly float[] Heights = { 1f, 1.5f, 0.4f };

        /// <summary>
        /// What blocks a view or a beam: the layers that block the game's own photo camera, and the ones made to block the
        /// ghost's sight. Not items, players and the ghost itself.
        /// </summary>
        private static readonly string[] BlockingLayers = { "Default", "Floor", "Wall", "Door", "DefaultNoNavigation", "Cabinets", "LOS Blocker" };

        // ---- State of this hunt ----

        private enum Seen { Lit, Watched, Unseen }

        private static Seen _seen;
        private static bool _known;               // whether _seen was worked out in this hunt
        private static bool _changed;             // it changed, and the ghost's velocity must follow
        private static float _lastCheck, _litUntil, _watchedUntil;
        private static float _nextLog;
        private static readonly float[] _seconds = new float[3];
        private static int _mask;
        private static bool _gradual;             // its velocity can't be set in this version of the game

        /// <summary>On every scene load.</summary>
        public static void Reset() => NewHunt();

        private static void NewHunt()
        {
            _known = false;
            _changed = false;
            _seen = Seen.Watched;
            _lastCheck = _litUntil = _watchedUntil = -1f;
            _nextLog = 0f;
            Array.Clear(_seconds, 0, _seconds.Length);
        }

        /// <summary>Every frame while this is the contract's ghost, on every player's game.</summary>
        public static void Update(GhostAI ghost, bool hunting)
        {
            if (!hunting)
            {
                if (_known) Core.Log($"Weeping Angel: this hunt it was lit for {_seconds[0]:0.0} s, watched for {_seconds[1]:0.0} s and unseen for {_seconds[2]:0.0} s");
                NewHunt();
                return;
            }
            if (!_known || _gradual || !Behaviours.IsHost(ghost)) return;
            try { FollowSpeed(ghost.field_Public_NavMeshAgent_0); }
            catch (Exception ex) { _gradual = true; Core.FailOnce("angel velocity", "Stopping or starting the Weeping Angel at once went wrong, so it changes speed gradually: " + ex); }
        }

        /// <summary>
        /// Its hunting speed in m/s this frame, before difficulty, smudging and the like. The game can ask more than once
        /// per frame; who sees it is only worked out every CheckEvery seconds.
        /// </summary>
        internal static float HuntSpeed(HuntLogic hunt, GhostAI ghost, NavMeshAgent agent)
        {
            try
            {
                float now = Time.time;
                // Not asked for a while: an older hunt, or the mod was switched off in between.
                if (_known && now - _lastCheck > 1f) NewHunt();
                if (!_known || now - _lastCheck >= CheckEvery) Look(hunt, ghost, now);
            }
            catch (Exception ex)
            {
                Core.FailOnce("angel", "Working out who looks at the Weeping Angel went wrong, so it may hunt at the wrong speed: " + ex);
                return WatchedSpeed;
            }
            return _seen == Seen.Lit ? LitSpeed : _seen == Seen.Watched ? WatchedSpeed : UnseenSpeed;
        }

        private static void Look(HuntLogic hunt, GhostAI ghost, float now)
        {
            if (_known) _seconds[(int)_seen] += now - _lastCheck;
            _lastCheck = now;
            if (_mask == 0) _mask = LayerMask.GetMask(BlockingLayers);

            Player by = null;
            bool lit = false, watched = false;
            foreach (Player player in Players.All())
            {
                try
                {
                    if (IsDead(player) || Players.KilledThisHunt(hunt, player)) continue;
                    Transform eyes = EyesOf(player, out bool remote);
                    if (eyes == null) continue;
                    if (IsLitBy(player, eyes, remote, ghost)) { lit = true; by = player; break; }
                    if (!watched && IsWatchedFrom(player, eyes, remote, ghost)) { watched = true; by = player; }
                }
                catch (Exception ex) { Core.FailOnce("angel player", "Checking whether a player looks at the Weeping Angel went wrong; they are skipped: " + ex); }
            }
            if (lit) _litUntil = now + Hold;
            if (watched) _watchedUntil = now + Hold;

            Seen seen = now < _litUntil ? Seen.Lit : now < _watchedUntil ? Seen.Watched : Seen.Unseen;
            if (_known && seen == _seen) return;
            _changed = _known; // the start of a hunt is no change
            _known = true;
            _seen = seen;
            if (now < _nextLog) return;
            _nextLog = now + 0.5f;
            Core.Log(seen == Seen.Unseen ? "Weeping Angel: nobody looks at it; it runs"
                : $"Weeping Angel: {(seen == Seen.Lit ? "in the flashlight of" : "watched by")} {(by != null ? by.name : "a player")}{(seen == Seen.Lit ? "; it freezes" : "")}");
        }

        /// <summary>
        /// The ghost speeds up and slows down by only 5 m/s per second, so on its speed alone it would slide on for over a
        /// metre when a light hits it. So when its speed changes, its velocity follows at once. After that it is left
        /// alone, except that it is never faster than allowed while lit.
        /// </summary>
        private static void FollowSpeed(NavMeshAgent agent)
        {
            bool changed = _changed;
            _changed = false;
            if (agent == null || !agent.isOnNavMesh || !(changed || _seen == Seen.Lit)) return;

            // The final speed, with the difficulty and smudging in it: AfterHuntSpeed has set it by now.
            float speed = agent.speed;
            Vector3 velocity = agent.velocity;
            if (velocity.magnitude > speed + 0.02f) agent.velocity = velocity.normalized * speed;
            else if (changed && _seen != Seen.Lit && !agent.isStopped && agent.hasPath && !agent.pathPending)
            {
                Vector3 wanted = agent.desiredVelocity; // where its path goes from here
                if (wanted.magnitude > 0.01f) agent.velocity = wanted.normalized * speed;
            }
        }

        // ---- Players ----

        /// <summary>Dead, or dying right now.</summary>
        private static bool IsDead(Player player) => player.field_Public_Boolean_0 || player.field_Public_Boolean_1;

        /// <summary>Where a player looks from and to: your own camera, or the head of another player.</summary>
        private static Transform EyesOf(Player player, out bool remote)
        {
            LocalPlayer me = player.field_Public_LocalPlayer_0;
            remote = me == null;
            if (me != null && me.field_Public_Camera_0 != null) return me.field_Public_Camera_0.transform;
            GameObject head = player.field_Public_GameObject_0;
            return head != null ? head.transform : null;
        }

        private static bool IsWatchedFrom(Player player, Transform eyes, bool remote, GhostAI ghost)
        {
            float within = _known && _seen != Seen.Unseen ? ViewStayAngle : ViewAngle;
            int tilt = remote ? TiltLimit(eyes) : 0;
            Vector3 from = eyes.position, forward = eyes.forward, feet = ghost.transform.position;
            foreach (float height in Heights)
            {
                Vector3 point = feet + Vector3.up * height;
                if (Vector3.Distance(from, point) <= ViewRange && AngleTo(forward, point - from, tilt) <= within && IsClear(from, point, player, ghost)) return true;
            }
            return false;
        }

        // ---- Flashlights ----

        private static bool IsLitBy(Player player, Transform eyes, bool remote, GhostAI ghost)
        {
            // The same one can be in two of these places; the second time costs next to nothing.
            return Shines(ShoulderTorch(player), player, eyes, remote, ghost)
                || Shines(TorchOf(player.field_Public_PhotonObjectInteract_0), player, eyes, remote, ghost)
                || Shines(TorchOf(player.field_Public_PhotonObjectInteract_1), player, eyes, remote, ghost)
                || Shines(player.field_Public_NetworkedHeadMountedSocket_0?.field_Public_Equipment_0?.TryCast<Torch>(), player, eyes, remote, ghost);
        }

        /// <summary>The flashlight a player has on them, in the hand or put away; a light that is on then shines from the shoulder.</summary>
        private static Torch ShoulderTorch(Player player) => player.TryCast<PCPlayer>()?.field_Public_NetworkedPCFlashlight_0?.field_Public_Torch_0;

        private static Torch TorchOf(PhotonObjectInteract held) => held == null ? null : held.field_Public_Prop_0?.TryCast<Torch>();

        private static bool Shines(Torch torch, Player player, Transform eyes, bool remote, GhostAI ghost)
        {
            if (torch == null) return false;
            TorchKind kind = torch.field_Public_EnumNPublicSealedvanoblinan5vUnique_0;
            if (kind != TorchKind.normal && kind != TorchKind.angellight) return false;
            Light light = torch.field_Public_Light_0;
            // Switching it off turns the light off; the flickering during a hunt only changes its brightness.
            if (light == null || !light.isActiveAndEnabled) return false;

            float beam = light.spotAngle / 2f;
            float bright = light.innerSpotAngle > 1f ? Mathf.Min(light.innerSpotAngle / 2f, beam) : beam * 0.7f;
            float within = bright + (_known && _seen == Seen.Lit ? LitStayExtra : 0f) + (remote ? RemoteTorchExtra : 0f);
            within = Mathf.Min(within, beam);

            // Another player's hand and shoulder follow their head, so they have the same limit up and down.
            int tilt = remote ? TiltLimit(eyes) : 0;
            Transform lamp = light.transform;
            Vector3 from = lamp.position, forward = lamp.forward, feet = ghost.transform.position;
            foreach (float height in Heights)
            {
                Vector3 point = feet + Vector3.up * height;
                if (Vector3.Distance(from, point) > light.range || AngleTo(forward, point - from, tilt) > within) continue;
                // Up close a lamp can stick through a wall or a door: then it doesn't count.
                if (IsClear(from, point, player, ghost) && IsClear(eyes.position, from, player, ghost)) return true;
            }
            return false;
        }

        // ---- Looking ----

        /// <summary>1 when another player's head is tilted up as far as the game shows it, -1 when down as far, otherwise 0.</summary>
        private static int TiltLimit(Transform head)
        {
            float up = Elevation(head.forward);
            return up >= HeadUpLimit ? 1 : up <= HeadDownLimit ? -1 : 0;
        }

        private static float Elevation(Vector3 direction) => Mathf.Asin(Mathf.Clamp(direction.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;

        /// <summary>
        /// The angle between where something points and the ghost. When the player may really be looking further up (or
        /// down) than the game shows, and the ghost is further that way, only the direction sideways counts.
        /// </summary>
        private static float AngleTo(Vector3 forward, Vector3 to, int tilt)
        {
            if (tilt != 0 && (Elevation(to) - Elevation(forward)) * tilt > 0f)
            {
                forward.y = 0f;
                to.y = 0f;
                if (to.magnitude < 0.3f) return 0f; // right above or below
            }
            return Vector3.Angle(forward, to);
        }

        /// <summary>Whether nothing is in between. What belongs to the ghost (some carry a solid weapon) or the player is looked through.</summary>
        private static bool IsClear(Vector3 from, Vector3 to, Player player, GhostAI ghost)
        {
            Vector3 way = to - from;
            float left = way.magnitude;
            if (left < 0.05f) return true;
            way /= left;
            for (int i = 0; i < 5; i++)
            {
                if (!Physics.Raycast(from, way, out RaycastHit hit, left, _mask, QueryTriggerInteraction.Ignore)) return true;
                Transform what = hit.collider != null ? hit.collider.transform : null;
                if (what == null || !(what.IsChildOf(ghost.transform) || what.IsChildOf(player.transform))) return false;
                float step = hit.distance + 0.02f;
                from += way * step;
                left -= step;
                if (left <= 0f) return true;
            }
            return false;
        }
    }
}
