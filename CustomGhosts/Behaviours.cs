using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2Cpp;
using UnityEngine;
using UnityEngine.AI;
using GhostState = Il2Cpp.GhostAI.EnumNPublicSealedvaidwahufalidothfuapUnique;
using HuntLogic = Il2Cpp.ObjectPublicGhNaPhGaLeSoObPlLiPlUnique;
using DeathCause = Il2Cpp.EnumPublicSealedvaHaSn3vUnique;

namespace CustomGhosts
{
    /// <summary>
    /// What makes the added ghosts different during a hunt. The game runs a ghost's hunt in one object (HuntLogic here)
    /// that, every frame, works out the ghost's speed, checks which players it can see and hear, and tries to kill the
    /// ones in reach. Vanilla ghosts with special hunts (Revenant, Jinn, Deogen, ...) are special cases inside those same
    /// steps, so the added ghosts hook the same steps.
    ///
    /// The ghost's movement, sight, hearing and kills run on the host, who owns the ghost; the other players see the
    /// result through the game's own networking. Jibakurei's explosion is checked by every player for themselves.
    /// </summary>
    public static class Behaviours
    {
        // Speeds in m/s at 100% ghost speed. The game multiplies them by the difficulty's ghost speed and the like.
        public const float HundunSpeed = 5f, JibakureiSpeed = 1.7f, DybbukSpeed = 1.3f, DybbukSmudgedSpeed = 3f;
        public const float HundunKillReach = 1.5f, HideSecondsToExplode = 5f;

        // Fields of HuntLogic, from the game's code: the speed bonus for seeing a player (1 to 1.65), the base speed,
        // an added speed, and the two kill distances (killed at once inside the first, after a moment inside the second).
        internal const int SightBonusOffset = 0xB4, BaseSpeedOffset = 0xAC, AddedSpeedOffset = 0xB8;
        internal const int KillReachOffset = 0xBC, SlowKillReachOffset = 0xC0;

        public static GhostAI Ghost => LevelController.field_Public_Static_LevelController_0?.field_Public_GhostAI_0;

        /// <summary>Which added ghost this is, or null: for the game's own ghosts, and while the mod is switched off.</summary>
        public static CustomGhost CustomOf(GhostAI ghost)
        {
            if (!Core.Enabled) return null;
            try
            {
                var traits = ghost?.field_Public_GhostInfo_0?.field_Public_ValueTypePublicSealedObLiOb1InLi1BoStObUnique_0;
                return traits == null ? null : GhostTypes.Get(traits.field_Public_EnumNPublicSealedvaSpWrPhPoBaJiMaReShUnique_0);
            }
            catch { return null; }
        }

        public static bool IsHunting(GhostAI ghost)
        {
            if (ghost == null) return false;
            if (ghost.field_Public_EnumNPublicSealedvaidwahufalidothfuapUnique_0 == GhostState.hunting) return true;
            // On the other players' games the ghost's state isn't always copied; its hunt noise is.
            Transform noise = ghost.transform.Find("Loop Noise Cube.1") ?? ghost.transform.Find("Loop Noise Cube");
            return noise != null && noise.gameObject.activeInHierarchy;
        }

        internal static float ReadFloat(IntPtr obj, int offset) => BitConverter.Int32BitsToSingle(Marshal.ReadInt32(obj + offset));
        internal static void WriteFloat(IntPtr obj, int offset, float value) => Marshal.WriteInt32(obj + offset, BitConverter.SingleToInt32Bits(value));

        // ---- Per hunt state ----

        public static bool DybbukEnraged;
        private static bool _wasHunting;
        private static float _nextSpeedLog;
        private static float _lastSpeedHook;
        private static bool _speedMissingLogged;
        private static readonly Dictionary<IntPtr, (float reach, float slowReach, float setReach, float setSlowReach)> _killReach = new();

        public static void Reset()
        {
            DybbukEnraged = false;
            _wasHunting = false;
            _killReach.Clear();
            Jibakurei.Reset();
            HundunRoute.Reset();
            DybbukGrudge.Reset();
            Kikimora.Reset();
            WeepingAngel.Reset();
            Echo.Reset();
        }

        /// <summary>Every frame, from Core.</summary>
        public static void Update()
        {
            GhostAI ghost = Ghost;
            CustomGhost custom = CustomOf(ghost);
            if (custom == null) { _wasHunting = false; return; }

            bool hunting = IsHunting(ghost);
            if (hunting && !_wasHunting)
            {
                Core.Log($"{custom.Name}: hunt started (host: {IsHost(ghost)})");
                if (custom == GhostTypes.Jibakurei) Jibakurei.OnHuntStart(ghost);
                HundunRoute.Reset();
                DybbukGrudge.Reset();
                _lastSpeedHook = Time.time;
                _speedMissingLogged = false;
            }
            else if (!hunting && _wasHunting)
            {
                Core.Log($"{custom.Name}: hunt ended");
                DybbukEnraged = false;
                DybbukGrudge.Reset();
                Jibakurei.OnHuntEnd();
            }
            _wasHunting = hunting;

            if (custom == GhostTypes.Dybbuk && DybbukEnraged) ShakeOffSmudge(ghost);
            if (custom == GhostTypes.Jibakurei) Jibakurei.Update(ghost, hunting);
            if (custom == GhostTypes.Kikimora) Kikimora.Update(ghost, hunting);
            if (custom == GhostTypes.WeepingAngel) WeepingAngel.Update(ghost, hunting);
            if (custom == GhostTypes.Echo) Echo.Update(ghost, hunting);

            if (hunting && !_speedMissingLogged && IsHost(ghost) && Time.time - _lastSpeedHook > 3f)
            {
                _speedMissingLogged = true;
                Core.Fail($"{custom.Name}: its own hunt speed isn't being applied; it hunts at the game's speed ({ghost.field_Public_NavMeshAgent_0?.speed:0.00} m/s). A game update may have changed the hunt.");
            }
        }

        public static bool IsHost(GhostAI ghost)
        {
            try { return ghost.photonView == null || ghost.photonView.IsMine; }
            catch { return true; }
        }

        /// <summary>A smudge during a hunt stops the ghost, slows it to half and blinds it for a while. Dybbuk shrugs that off.</summary>
        private static void ShakeOffSmudge(GhostAI ghost)
        {
            if (ghost.field_Public_WhiteSage_0 != null) ghost.field_Public_WhiteSage_0 = null;
            if (ghost.field_Public_Single_2 < 1f) ghost.field_Public_Single_2 = 1f;
        }

        /// <summary>After the game has set the hunt speed for this frame, sets the added ghost's own.</summary>
        internal static void AfterHuntSpeed(HuntLogic hunt)
        {
            GhostAI ghost = hunt.field_Private_GhostAI_0;
            CustomGhost custom = CustomOf(ghost);
            if (custom == null) return;
            NavMeshAgent agent = hunt.field_Private_NavMeshAgent_0 ?? ghost.field_Public_NavMeshAgent_0;
            if (agent == null) return;
            _lastSpeedHook = Time.time;

            IntPtr p = hunt.Pointer;
            bool smudged = ghost.field_Public_WhiteSage_0 != null;
            float sight = ReadFloat(p, SightBonusOffset);
            float gameBase = (smudged ? 1f : sight) * ReadFloat(p, BaseSpeedOffset) + ReadFloat(p, AddedSpeedOffset);
            float gameSpeed = agent.speed;
            // Everything else the game multiplies in: difficulty ghost speed, Twitch speed changes, smudge slowdown.
            float multiplier = gameBase > 0.01f ? gameSpeed / gameBase : 1f;

            float speed;
            if (custom == GhostTypes.Hundun)
            {
                speed = HundunSpeed * multiplier;
                ScaleKillReach(hunt, HundunKillReach);
            }
            else if (custom == GhostTypes.Dybbuk)
            {
                if (DybbukEnraged)
                {
                    if (ghost.field_Public_Single_2 > 0.01f && ghost.field_Public_Single_2 < 1f) multiplier /= ghost.field_Public_Single_2;
                    ShakeOffSmudge(ghost);
                    speed = DybbukSmudgedSpeed * multiplier;
                }
                else speed = DybbukSpeed * (smudged ? 1f : sight) * multiplier;
            }
            else if (custom == GhostTypes.Jibakurei) speed = JibakureiSpeed * (smudged ? 1f : sight) * multiplier;
            else if (custom == GhostTypes.Kikimora) speed = Kikimora.HuntSpeed() * (smudged ? 1f : sight) * multiplier;
            else if (custom == GhostTypes.WeepingAngel) speed = WeepingAngel.HuntSpeed(hunt, ghost, agent) * multiplier;
            else if (custom.Speed > 0f) speed = custom.Speed * (smudged ? 1f : sight) * multiplier;
            else return; // a plain ghost without its own speed hunts at the game's normal speed

            agent.speed = speed;
            if (IsHost(ghost))
            {
                if (custom == GhostTypes.Hundun) HundunRoute.Steer(hunt, ghost, agent);
                else if (custom == GhostTypes.Dybbuk && DybbukEnraged) DybbukGrudge.Chase(hunt, ghost, agent);
            }
            try
            {
                Animator animator = ghost.field_Public_GhostModel_0?.field_Public_Animator_0;
                if (animator != null) animator.speed = speed;
            }
            catch { }

            if (Time.time >= _nextSpeedLog)
            {
                _nextSpeedLog = Time.time + 5f;
                Core.Log($"{custom.Name}: speed {speed:0.00} m/s (game wanted {gameSpeed:0.00}, sight bonus {sight:0.00}, multiplier {multiplier:0.00}{(DybbukEnraged ? ", enraged" : "")})");
            }
        }

        private static void ScaleKillReach(HuntLogic hunt, float factor)
        {
            IntPtr p = hunt.Pointer;
            float reach = ReadFloat(p, KillReachOffset), slow = ReadFloat(p, SlowKillReachOffset);
            if (!HuntCode.KillReachKnown || !(reach > 0.05f && reach < 20f && slow > 0.05f && slow < 20f))
            {
                Core.FailOnce("kill reach", "Hundun: the game's kill distance wasn't found, so Hundun kills at the normal distance.");
                return;
            }
            if (!_killReach.TryGetValue(p, out var known) || Math.Abs(reach - known.setReach) > 0.001f || Math.Abs(slow - known.setSlowReach) > 0.001f)
            {
                // First time, or the game set its own values again: these are the ones to scale.
                known = (reach, slow, reach * factor, slow * factor);
                _killReach[p] = known;
                WriteFloat(p, KillReachOffset, known.setReach);
                WriteFloat(p, SlowKillReachOffset, known.setSlowReach);
                Core.Log($"Hundun: kill reach {reach:0.00} -> {known.setReach:0.00} m, slow kill reach {slow:0.00} -> {known.setSlowReach:0.00} m");
            }
        }
    }

    // ---- Speed (and Hundun's kill reach): after the game's own per-frame hunt step, in all its copies. ----

    [HarmonyPatch]
    internal static class HuntSpeedPatch
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods() => HuntCode.Speed;

        private static void Postfix(HuntLogic __instance)
        {
            try { Behaviours.AfterHuntSpeed(__instance); } catch (Exception ex) { Core.FailOnce("speed", "Setting an added ghost's hunt speed went wrong: " + ex); }
        }
    }

    // ---- Sight: the game's "can the ghost see this player" check (the one where Deogen always can). Hundun never can. ----

    [HarmonyPatch]
    internal static class SightPatch
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods() => HuntCode.Sight;

        private static int _blocked;

        private static bool Prefix(HuntLogic __instance, Player __0, ref bool __result)
        {
            try
            {
                CustomGhost custom = Behaviours.CustomOf(__instance.field_Private_GhostAI_0);
                if (custom == GhostTypes.Dybbuk && DybbukGrudge.Ignores(__instance, __0)) { __result = false; return false; }
                if (custom != GhostTypes.Hundun) return true;
                __result = false;
                if (_blocked++ % 300 == 0) Core.Log($"Hundun: can't see players ({_blocked} looks so far)");
                return false;
            }
            catch (Exception ex) { Core.FailOnce("sight", "Checking what an added ghost can see went wrong: " + ex); return true; }
        }
    }

    // ---- Hearing. A hunting ghost notices players three ways: the hunt asks "is this player talking loudly" (voice,
    // also over a radio) and "does this player hold electronics that are on" (the ones where Yokai only hears up close
    // and Deogen always knows), and its hearing sensor picks up footsteps and other noise. Hundun notices none of them. ----

    internal static class Hearing
    {
        private static readonly HashSet<string> _seen = new();
        private static int _blocked;

        internal static bool HundunIsTheGhost() => Behaviours.CustomOf(Behaviours.Ghost) == GhostTypes.Hundun;

        /// <summary>Logs the first time each blocked step is used, so the log shows which ones the game really calls.</summary>
        internal static void Note(string what)
        {
            _blocked++;
            if (_seen.Add(what)) Core.Log($"Hundun: can't hear players ({what})");
            else if (_blocked % 500 == 0) Core.Log($"Hundun: can't hear players ({_blocked} times so far)");
        }

        internal static void Forget(GhostHearing hearing)
        {
            try { hearing?.field_Private_List_1_ValueTypeNPublicSealedPlSiUnique_0?.Clear(); } catch { }
        }
    }

    [HarmonyPatch]
    internal static class VoiceAndElectronicsPatch
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods() => HuntCode.Voice.Concat(HuntCode.Electronics);

        private static bool Prefix(HuntLogic __instance, Player __0, System.Reflection.MethodBase __originalMethod, ref bool __result)
        {
            try
            {
                CustomGhost custom = Behaviours.CustomOf(__instance.field_Private_GhostAI_0);
                if (custom == GhostTypes.Dybbuk && DybbukGrudge.Ignores(__instance, __0)) { __result = false; return false; }
                if (custom != GhostTypes.Hundun) return true;
                __result = false;
                Hearing.Note(HuntCode.Voice.Contains(__originalMethod) ? "voices and radios" : "electronics");
                return false;
            }
            catch (Exception ex) { Core.FailOnce("hearing", "Checking what an added ghost can hear went wrong: " + ex); return true; }
        }
    }

    /// <summary>The hearing sensor: its pulse, every step that adds a heard noise, and every way to read what it heard.</summary>
    [HarmonyPatch]
    internal static class HearingSensorPatch
    {
        private static IEnumerable<System.Reflection.MethodBase> TargetMethods() =>
            typeof(GhostHearing).GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly)
                .Where(m => m.Name == nameof(GhostHearing.PulseSensor) || m.Name.Contains("_PlayerNoise_") || m.ReturnType.Name.StartsWith("IReadOnlyList"))
                .Cast<System.Reflection.MethodBase>();

        private static bool Prefix(GhostHearing __instance, System.Reflection.MethodBase __originalMethod)
        {
            try
            {
                if (!Hearing.HundunIsTheGhost()) return true;
                Hearing.Forget(__instance);
                bool reads = __originalMethod is System.Reflection.MethodInfo info && info.ReturnType != typeof(void);
                Hearing.Note(reads ? "noise list read" : __originalMethod.Name == nameof(GhostHearing.PulseSensor) ? "listening" : "footsteps and noise");
                return reads; // reading goes ahead and finds the list empty; listening and adding noise are skipped
            }
            catch (Exception ex) { Core.FailOnce("hearing sensor", "Keeping Hundun deaf went wrong: " + ex); return true; }
        }
    }

    // ---- Smudge during a hunt: the game calls this to stop and blind the ghost for a while. ----

    [HarmonyPatch(typeof(GhostAI), nameof(GhostAI.StopHuntingForTime))]
    internal static class SmudgeInHuntPatch
    {
        private static void Prefix(GhostAI __instance, WhiteSage __0)
        {
            try
            {
                if (Behaviours.CustomOf(__instance) != GhostTypes.Dybbuk) return;
                if (!Behaviours.DybbukEnraged) Core.Log("Dybbuk: smudged during the hunt; it ignores the smoke and runs at full speed");
                Behaviours.DybbukEnraged = true;
                DybbukGrudge.SmudgedBy(__0);
            }
            catch (Exception ex) { Core.FailOnce("smudge", "Dybbuk's reaction to a smudge went wrong: " + ex); }
        }
    }

    [HarmonyPatch(typeof(GhostAI), nameof(GhostAI.StopGhostFromHunting))]
    internal static class SmudgeTimerPatch
    {
        private static void Prefix(GhostAI __instance)
        {
            try
            {
                CustomGhost custom = Behaviours.CustomOf(__instance);
                if (custom != null) Core.Log($"{custom.Name}: smudged; no hunts for 90 seconds");
            }
            catch { }
        }
    }

    /// <summary>
    /// Jibakurei claims one hiding spot: one of the places the game can block with clutter on harder difficulties
    /// (BlockedZone), in its favourite room if that room has one, otherwise the one closest to that room. Every hunt
    /// starts there, and anyone who hides in it for 5 seconds, at any time, explodes.
    ///
    /// The kill is the Hanged Man tarot card's: on the host, the player's death sequence with the HangedMan cause (the
    /// game sends that to everyone). So the host checks every player; each player also sees their own explosion.
    /// </summary>
    public static class Jibakurei
    {
        private static PlayerHideoutBase _spot;   // one of the game's closets or hiding spots
        private static Vector3 _centre;
        private static bool _chosen;
        private static LevelRoom _firstRoom;          // its favourite room when the contract started; it never changes
        private static float _lookingSince = -1f, _nextLook;
        private static bool _wasBlocked, _blockedNow;
        private static float _nextBlockCheck;
        private static readonly Dictionary<IntPtr, float> _hiddenSince = new();
        private static readonly Dictionary<IntPtr, Vector3> _hiddenAt = new();   // where each player was when their 5 s started
        private static Vector3 _localHiddenAt;

        /// <summary>How far a player may shift and still count as standing still (looking around doesn't move the body).</summary>
        private const float StillTolerance = 0.3f;

        /// <summary>
        /// Moved since the 5 seconds started? Then they start again from here, so only someone who stays still in the
        /// spot for the full 5 seconds dies; walking through it or brushing past it doesn't count.
        /// </summary>
        private static bool Moved(Vector3 from, Vector3 now)
        {
            Vector3 d = now - from;
            return new Vector2(d.x, d.z).magnitude > StillTolerance || Mathf.Abs(d.y) > 0.5f;
        }
        private static readonly HashSet<IntPtr> _exploded = new();
        private static float _nextLog, _localHiddenSince = -1f;
        private static bool _localExploded;

        public static void Reset()
        {
            _spot = null;
            _chosen = false;
            _firstRoom = null;
            _lookingSince = -1f;
            _nextLook = 0f;
            _wasBlocked = false;
            _blockedNow = false;
            _nextBlockCheck = 0f;
            _hiddenSince.Clear(); _hiddenAt.Clear();
            _exploded.Clear();
            _localHiddenSince = -1f;
            _localExploded = false;
        }

        public static void OnHuntEnd() { }

        /// <summary>The middle of the area the game counts as inside the hiding place.</summary>
        private static Vector3 CentreOf(Component place)
        {
            Collider trigger = place.GetComponentsInChildren<Collider>(true).FirstOrDefault(c => c != null && c.isTrigger);
            return trigger != null ? trigger.bounds.center : place.transform.position;
        }

        private static List<Collider> RoomColliders(LevelRoom room)
        {
            var list = new List<Collider>();
            try
            {
                var colliders = room?.roomColliders;
                if (colliders != null) for (int i = 0; i < colliders.Count; i++) if (colliders[i] != null) list.Add(colliders[i]);
            }
            catch { }
            return list;
        }

        /// <summary>How far a point is from a room: 0 inside it.</summary>
        private static float DistanceToRoom(Vector3 point, List<Collider> roomColliders, LevelRoom room)
        {
            if (roomColliders.Count == 0) return room != null ? Vector3.Distance(point, room.transform.position) : float.MaxValue;
            float best = float.MaxValue;
            foreach (Collider c in roomColliders)
            {
                Bounds b = c.bounds;
                b.Expand(0.2f);
                best = Mathf.Min(best, b.Contains(point) ? 0f : Mathf.Sqrt(b.SqrDistance(point)));
            }
            return best;
        }

        /// <summary>The room it was given at the start of the contract. A Jibakurei is bound to it: see FavouriteRoomPatch.</summary>
        public static LevelRoom FirstRoom => _firstRoom;

        /// <summary>
        /// Every player picks the same spot: the one in or closest to the ghost's first favourite room; ties go by position.
        /// Maps without hiding spots: after looking for 30 seconds it gives up, and its hunts start where the game starts them.
        /// </summary>
        private static void ChooseSpot(GhostAI ghost)
        {
            if (_chosen || Time.time < _nextLook) return;
            _nextLook = Time.time + 1f;
            if (_firstRoom == null)
            {
                try { _firstRoom = ghost.field_Public_GhostInfo_0?.field_Public_LevelRoom_0; } catch { }
                if (_firstRoom == null) return; // not known yet; try again in a second
                Core.Log($"Jibakurei: bound to its first favourite room '{_firstRoom.name}'");
            }
            LevelRoom room = _firstRoom;

            // The game's own hiding places: closets, lockers and the like (not the clutter areas, which can be doorways).
            var places = UnityEngine.Object.FindObjectsOfType<PlayerHideoutBase>()
                .Where(z => z != null && z.gameObject.activeInHierarchy).ToList();
            if (places.Count == 0)
            {
                if (_lookingSince < 0f) _lookingSince = Time.time;
                if (Time.time - _lookingSince < 30f) return;
                _chosen = true;
                Core.Log("Jibakurei: no hiding spots on this map; hiding never kills, and its hunts start where the game starts them, in its room");
                return;
            }
            _chosen = true;

            // In or closest to its room; an open place before one the game has blocked with clutter.
            List<Collider> roomColliders = RoomColliders(room);
            var clutter = UnityEngine.Object.FindObjectsOfType<BlockedZone>().ToList();
            var ranked = places.Select(z => (place: z, centre: CentreOf(z)))
                .Select(z => (z.place, z.centre, distance: DistanceToRoom(z.centre, roomColliders, room), blocked: BlockedAt(z.centre, clutter)))
                .OrderBy(z => z.blocked)
                .ThenBy(z => Mathf.Round(z.distance * 10f))
                .ThenBy(z => Mathf.Round(z.centre.x * 10f)).ThenBy(z => Mathf.Round(z.centre.y * 10f)).ThenBy(z => Mathf.Round(z.centre.z * 10f))
                .ToList();
            var pick = ranked[0];
            _spot = pick.place;
            _centre = pick.centre;
            int inRoom = ranked.Count(z => z.distance <= 0.01f);
            Core.Log($"Jibakurei: favourite room '{room.name}'; its hiding spot is '{_spot.name}' ({_spot.GetIl2CppType().Name}) at {_centre} "
                + (pick.distance <= 0.01f ? $"in that room ({inRoom} there)" : $"{pick.distance:0.0} m from that room (none inside it)")
                + $", {places.Count} hiding places on this map, {ranked.Count(z => z.blocked)} of them blocked{(pick.blocked ? " (this one too)" : "")}");
        }

        public static void OnHuntStart(GhostAI ghost)
        {
            ChooseSpot(ghost);
            _hiddenSince.Clear(); _hiddenAt.Clear();
            if (_spot == null || !Behaviours.IsHost(ghost)) return;

            NavMeshAgent agent = ghost.field_Public_NavMeshAgent_0;
            if (agent == null) return;
            Vector3 from = ghost.transform.position;
            if (NavMesh.SamplePosition(_centre, out NavMeshHit hit, 2.5f, NavMesh.AllAreas) && agent.Warp(hit.position))
                Core.Log($"Jibakurei: hunt starts from its hiding spot ({from} -> {hit.position})");
            else
                Core.Warn($"Jibakurei: couldn't find floor near its hiding spot at {_centre}");
        }

        /// <summary>Where a player's body is: the object the game's own kill checks use.</summary>
        private static Vector3 BodyOf(Player player)
        {
            try { GameObject body = player.field_Public_GameObject_0; if (body != null) return body.transform.position; } catch { }
            return player.transform.position;
        }

        /// <summary>
        /// Whether the game has put clutter in front of the spot (the Custom difficulty's "amount of hiding places", or the
        /// map's own blockers). A blocked spot can't be hidden in, so it doesn't kill; once it's cleared it does again.
        /// </summary>
        private static bool IsBlocked() => BlockedAt(_centre, UnityEngine.Object.FindObjectsOfType<BlockedZone>());

        /// <summary>Whether one of the game's blocked clutter areas covers this point.</summary>
        private static bool BlockedAt(Vector3 point, IEnumerable<BlockedZone> zones)
        {
            try
            {
                foreach (BlockedZone zone in zones)
                {
                    if (zone == null || !zone.gameObject.activeInHierarchy) continue;
                    bool blocked = zone.field_Public_Boolean_0;
                    var blockers = zone.field_Public_Il2CppReferenceArray_1_Block_0;
                    if (!blocked && blockers != null)
                        foreach (var block in blockers)
                            if (block?.clutterObject != null && block.clutterObject.activeInHierarchy) { blocked = true; break; }
                    if (!blocked) continue;
                    foreach (Collider c in zone.GetComponentsInChildren<Collider>(true))
                    {
                        if (c == null) continue;
                        Bounds b = c.bounds;
                        b.Expand(0.5f);
                        if (b.Contains(point)) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        /// <summary>Hiding in the spot: the game itself counts the player as inside that hiding place.</summary>
        private static bool IsHiding(Player player, out string how)
        {
            how = null;
            try
            {
                var inside = _spot.field_Public_List_1_Player_0;
                if (inside != null)
                    for (int i = 0; i < inside.Count; i++)
                        if (inside[i] != null && inside[i].Pointer == player.Pointer) { how = "in '" + _spot.name + "'"; return true; }
                HidingSpot spot = player.field_Public_HidingSpot_0;
                if (spot != null && spot.Pointer == _spot.Pointer) { how = "in '" + _spot.name + "'"; return true; }
                ClosetZone closet = player.field_Public_ClosetZone_0;
                if (closet != null && closet.Pointer == _spot.Pointer) { how = "in '" + _spot.name + "'"; return true; }
            }
            catch { }
            return false;
        }

        private static IEnumerable<Player> Players()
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

        public static void Update(GhostAI ghost, bool hunting)
        {
            ChooseSpot(ghost);
            // Hiding there is deadly at any time, not only during hunts.
            if (_spot == null) { _hiddenSince.Clear(); _hiddenAt.Clear(); _localHiddenSince = -1f; return; }

            // A blocked spot is no hiding place: nobody is counted as hiding in it.
            if (Time.time >= _nextBlockCheck) { _nextBlockCheck = Time.time + 1f; _blockedNow = IsBlocked(); }
            bool blocked = _blockedNow;
            if (blocked != _wasBlocked)
            {
                _wasBlocked = blocked;
                Core.Log(blocked ? "Jibakurei: its hiding spot is blocked; it can't kill there" : "Jibakurei: its hiding spot is open; hiding there kills");
            }
            if (blocked) { _hiddenSince.Clear(); _hiddenAt.Clear(); _localHiddenSince = -1f; return; }

            bool log = Time.time >= _nextLog;
            if (log) _nextLog = Time.time + 1f;
            Player me = Network.prop_Network_0?.field_Public_LocalPlayer_0?.field_Public_Player_0;

            // Everyone: their own explosion flash, at the same moment the host kills them.
            if (me != null && !_localExploded)
            {
                if (IsHiding(me, out _))
                {
                    Vector3 at = BodyOf(me);
                    if (_localHiddenSince < 0f || Moved(_localHiddenAt, at)) { _localHiddenSince = Time.time; _localHiddenAt = at; }
                    if (Time.time - _localHiddenSince >= Behaviours.HideSecondsToExplode)
                    {
                        _localExploded = true;
                        Explosion.Play(BodyOf(me) + Vector3.up);
                    }
                }
                else _localHiddenSince = -1f;
            }

            if (!Behaviours.IsHost(ghost)) return;

            // The host: the tarot card's kill for anyone hiding there long enough.
            foreach (Player player in Players())
            {
                IntPtr id = player.Pointer;
                if (_exploded.Contains(id)) continue;
                if (!IsHiding(player, out string how))
                {
                    if (log && me != null && player.Pointer == me.Pointer && Vector3.Distance(BodyOf(player), _centre) < 2.5f)
                        Core.Log($"Jibakurei: you are {Vector3.Distance(BodyOf(player), _centre):0.0} m from its spot, not in it (at {BodyOf(player)})");
                    _hiddenSince.Remove(id);
                    _hiddenAt.Remove(id);
                    continue;
                }
                Vector3 at = BodyOf(player);
                if (!_hiddenSince.TryGetValue(id, out float since))
                {
                    since = Time.time;
                    _hiddenSince[id] = since;
                    _hiddenAt[id] = at;
                    Core.Log($"Jibakurei: {player.name} is hiding {how}");
                }
                else if (_hiddenAt.TryGetValue(id, out Vector3 from) && Moved(from, at))
                {
                    if (Time.time - since > 0.5f) Core.Log($"Jibakurei: {player.name} moved in its spot; their 5 seconds start again");
                    since = Time.time;
                    _hiddenSince[id] = since;
                    _hiddenAt[id] = at;
                }
                float hidden = Time.time - since;
                if (log) Core.Log($"Jibakurei: {player.name} hidden and still for {hidden:0.0} s");
                if (hidden < Behaviours.HideSecondsToExplode) continue;

                _exploded.Add(id);
                Core.Log($"Jibakurei: {player.name} stood still in its spot for 5 seconds and explodes (Hanged Man death)");
                if (me == null || player.Pointer != me.Pointer) Explosion.Play(BodyOf(player) + Vector3.up);
                try { player.BeginDeathSequence(DeathCause.HangedMan); }
                catch (Exception ex) { Core.Fail("Jibakurei: couldn't kill: " + ex); }
            }
        }
    }

    /// <summary>
    /// A Jibakurei is bound to the room it died in: the game never moves its favourite room (and with it where the ghost
    /// spawns and wanders from), whatever the difficulty's "changing favourite room" says.
    /// </summary>
    [HarmonyPatch(typeof(GhostController), nameof(GhostController.ChangeFavouriteRoomTo))]
    internal static class FavouriteRoomPatch
    {
        private static bool Prefix(LevelRoom __0)
        {
            try
            {
                if (Behaviours.CustomOf(Behaviours.Ghost) != GhostTypes.Jibakurei) return true;
                LevelRoom first = Jibakurei.FirstRoom;
                if (first == null || __0 == null || __0.Pointer == first.Pointer) return true;
                Core.Log($"Jibakurei: stays in '{first.name}' (the game wanted to move it to '{__0.name}')");
                return false;
            }
            catch (Exception ex) { Core.FailOnce("favourite room", "Keeping Jibakurei in its room went wrong: " + ex); return true; }
        }
    }

    /// <summary>A bright orange flash where a player explodes.</summary>
    internal static class Explosion
    {
        public static void Play(Vector3 at)
        {
            try
            {
                var go = new GameObject("Jibakurei explosion");
                go.transform.position = at;
                var light = go.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = new Color(1f, 0.45f, 0.1f);
                light.range = 9f;
                light.intensity = 12f;
                MelonLoader.MelonCoroutines.Start(Fade(go, light));
            }
            catch (Exception ex) { Core.Fail("explosion: " + ex.Message); }
        }

        private static System.Collections.IEnumerator Fade(GameObject go, Light light)
        {
            float start = Time.time;
            while (Time.time - start < 0.8f && light != null)
            {
                light.intensity = Mathf.Lerp(12f, 0f, (Time.time - start) / 0.8f);
                yield return null;
            }
            if (go != null) UnityEngine.Object.Destroy(go);
        }
    }
}
