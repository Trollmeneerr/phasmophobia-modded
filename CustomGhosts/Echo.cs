using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using UnityEngine;
using DoorKind = Il2Cpp.EnumPublicSealedvaNoMaSePe5vUnique;
using DoorMove = Il2Cpp.Door.EnumNPublicSealedvasl4vslslUnique;
using GhostState = Il2Cpp.GhostAI.EnumNPublicSealedvaidwahufalidothfuapUnique;
using RoomKind = Il2Cpp.LevelRoom.EnumNPublicSealedvainouex5vexUnique;
using Random = UnityEngine.Random;

namespace CustomGhosts
{
    /// <summary>
    /// Echo can touch any door, flip any light switch and throw any prop in the house, wherever it is itself, and flips
    /// light switches the most. 5 seconds later it does the same again: the same door moves, the same light switch is
    /// flipped, the same prop is thrown the same way. Only the last one waits, a repeat is never repeated, and a hunt
    /// cancels it.
    ///
    /// The game decides when a ghost interacts (GhostActivity.TryInteract, only on the host) and then picks something its
    /// sensor finds around it. For Echo that pick is replaced: see TakeOver. Each time, Echo does 3 interactions instead
    /// of 1. The extra ones are owed and done one by one, each after the repeat of the one before: see DoExtra.
    ///
    /// To touch a door, flip a switch or throw a prop, the game puts the ghost in the state "door", "light" or
    /// "throwing" (GhostAI.ChangeState, only on the host), and does the interaction inside that call. So whatever is
    /// called on a door, switch or prop during it is the ghost's doing, never a player's. The repeat calls the same
    /// function of the game again, which tells the other players, plays the sound and leaves the EMF and fingerprints.
    /// </summary>
    public static class Echo
    {
        public const float RepeatAfter = 5f;

        /// <summary>How many interactions it does each time the game has it do one, not counting the repeats.</summary>
        public const int InteractionsPerTurn = 3;

        /// <summary>It never owes more extra interactions than this, so they can't pile up.</summary>
        private const int MostOwed = 6;

        /// <summary>The pause between a repeat and the next extra interaction.</summary>
        private const float ExtraAfter = 1f;

        /// <summary>The part of its interactions that are light switches. The rest is half doors, half throws.</summary>
        public const float LightShare = 0.5f;

        /// <summary>A throw that took long to let go of the prop: the repeat gives it this long to land first.</summary>
        private const float SecondsToLand = 2f;

        /// <summary>From when everyone has loaded: the game may still be putting things in their place.</summary>
        private const float SettleSeconds = 8f;

        /// <summary>A light switch or door sits in a wall, so just outside the box of its room.</summary>
        private const float RoomMargin = 0.5f;

        /// <summary>How long a throw may take to let go of the prop (it can lift it first). After that it isn't followed any more.</summary>
        private const float LongestThrow = 8f;

        /// <summary>The hooks only this ghost needs; Core.PatchAll applies them. Same fields as Core.Hooks.</summary>
        internal static readonly (Type hook, Func<bool> found, string lost)[] Hooks =
        {
            (typeof(EchoAnywherePatch), null, "Echo interacting anywhere in the house, mostly with light switches"),
            (typeof(EchoStatePatch), null, "Echo repeating its interactions"),
            (typeof(EchoDoorPushPatch), null, "Echo repeating its door pushes"),
            (typeof(EchoDoorMovePatch), null, "Echo repeating its slow door moves and slams"),
            (typeof(EchoLightPatch), null, "Echo repeating its light switch flips"),
            (typeof(EchoThrowPatch), null, "Echo repeating its throws"),
            (typeof(EchoThrowRollPatch), () => EchoThrowRollPatch.Steps.Any(), "Echo repeating a throw with the same kind of throw"),
            (typeof(EchoLetGoPatch), null, "Echo repeating a throw in the same direction"),
        };

        /// <summary>An interaction waiting to be repeated.</summary>
        private sealed class Waiting
        {
            public string What;
            public float At;
            /// <summary>Why it can't be repeated now, or null when it can.</summary>
            public Func<string> Blocked;
            public Action Again;
        }

        /// <summary>What the game rolled for a throw. -1 means "roll it" to the game too.</summary>
        private sealed class Throw
        {
            public Prop Prop;
            public int Roll = -1;
            public float Lift = -1f;
            /// <summary>The random numbers the game was about to use for the direction.</summary>
            public Random.State? Direction;
        }

        private static Waiting _waiting;
        private static GhostState? _doing;          // the interaction the ghost is doing at this very moment
        private static Throw _thrown;               // a throw that is still going on, the first time or repeated
        private static bool _repeatingThrow;
        private static int _owed;                   // extra interactions still to do
        private static float _nextExtra;
        private static float _thrownUntil;
        private static Random.State? _randomBefore; // the game's own random numbers, to go on with after a repeated throw

        /// <summary>Everything in the house Echo could use, collected once per contract.</summary>
        private sealed class House
        {
            public readonly List<LightSwitch> Lights = new();
            public readonly List<Door> Doors = new();
            public readonly List<Prop> Props = new();
            public readonly List<Bounds> Rooms = new();
        }

        private static House _house;
        private static float _loadedAt = -1f;

        /// <summary>On every scene load.</summary>
        public static void Reset()
        {
            _house = null;
            _loadedAt = -1f;
            _waiting = null;
            _doing = null;
            _thrown = null;
            _owed = 0;
            _nextExtra = 0f;
            RestoreRandom();
        }

        /// <summary>Every frame while this is the contract's ghost, on every player's game.</summary>
        public static void Update(GhostAI ghost, bool hunting)
        {
            RestoreRandom();
            _doing = null; // an interaction never lasts past its own call; only still set if that call failed
            if (!Behaviours.IsHost(ghost)) { Reset(); return; }
            if (_house == null) LookAroundOnceLoaded();
            if (Hunts(ghost)) { DropForHunt(); return; }
            // Once a player has the prop, what happens to it isn't the ghost's throw any more.
            if (_thrown != null && (Time.time > _thrownUntil || _thrown.Prop == null || Held(_thrown.Prop.field_Public_PhotonObjectInteract_0))) _thrown = null;

            if (_waiting != null || _thrown != null) _nextExtra = Time.time + ExtraAfter;
            else if (_owed > 0 && Time.time >= _nextExtra && !hunting && MayInteract(ghost)) DoExtra(ghost);

            if (_waiting == null || Time.time < _waiting.At) return;
            if (_thrown != null && !_repeatingThrow) return; // the first throw still has to let go of the prop
            // "hunting" without the ghost's own state saying so is a ghost event: wait until it's over.
            if (hunting || StateOf(ghost) is GhostState.randomEvent or GhostState.appear) return;
            Waiting now = _waiting;
            _waiting = null; // first, so something going wrong can't repeat it every frame
            string blocked = now.Blocked();
            if (blocked != null) { Core.Log($"Echo: can't repeat {now.What}: {blocked}"); return; }
            Core.Log($"Echo: repeats {now.What}");
            now.Again();
        }

        private static GhostState StateOf(GhostAI ghost) => ghost.field_Public_EnumNPublicSealedvaidwahufalidothfuapUnique_0;

        /// <summary>Not Behaviours.IsHunting: that is also true in some ghost events. The host knows the ghost's real state.</summary>
        private static bool Hunts(GhostAI ghost) => StateOf(ghost) == GhostState.hunting;

        private static void DropForHunt()
        {
            if (_waiting != null) Core.Log($"Echo: hunting, so it won't repeat {_waiting.What}");
            _waiting = null;
            _thrown = null;
            _owed = 0;
        }

        // ---- Interacting anywhere ----

        /// <summary>
        /// The game wants the ghost to interact. Picks something in the whole house and has the ghost do it, the way the
        /// game does: by going into the state door, light or throwing with the thing to use. Those states act at once and
        /// don't look at the distance. Returns false when the game should do it its own way.
        /// </summary>
        internal static bool TakeOver(GhostAI ghost)
        {
            if (_house == null || ghost == null || Behaviours.CustomOf(ghost) != GhostTypes.Echo || !Behaviours.IsHost(ghost)) return false;
            if (!MayInteract(ghost)) return false;

            // Still busy with the last one: do these after it, so its repeat isn't lost. The ghost goes into a new idle
            // state, as after any interaction, and the game decides again in a few seconds.
            if (_waiting != null || _thrown != null || _owed > 0)
            {
                Owe(InteractionsPerTurn);
                Core.Log($"Echo: still busy, so it does this later ({_owed} owed)");
                ghost.ChangeState(GhostState.idle, null, false);
                return true;
            }

            (GhostState kind, PhotonObjectInteract thing) = Choose(ghost, "picks");
            if (thing == null) return false;
            Owe(InteractionsPerTurn - 1);
            // true: always flip the light (the game leaves half of the lights that are off alone), and throw too
            // when a light is on in the ghost's room.
            ghost.ChangeState(kind, thing, true);
            return true;
        }

        private static void Owe(int extras) => _owed = Math.Min(_owed + extras, MostOwed);

        private static bool MayInteract(GhostAI ghost)
        {
            // The game only lets ghosts interact once the players have gone in; until then it sends the ghost to its room.
            SetupPhaseController setup = SetupPhaseController.field_Public_Static_SetupPhaseController_0;
            if (setup == null || !setup.field_Public_Boolean_1) return false;
            // Not in the middle of a hunt, event or ability.
            return StateOf(ghost) is GhostState.idle or GhostState.wander or GhostState.favouriteRoom;
        }

        /// <summary>A random kind of interaction and a random thing for it, or null when there is nothing to use.</summary>
        private static (GhostState, PhotonObjectInteract) Choose(GhostAI ghost, string verb)
        {
            float roll = Random.value;
            GhostState first = roll < LightShare ? GhostState.light : roll < (1f + LightShare) / 2f ? GhostState.door : GhostState.throwing;
            // When there is none of that kind, one of the others.
            foreach (GhostState kind in new[] { first, GhostState.light, GhostState.door, GhostState.throwing })
            {
                (PhotonObjectInteract thing, string name) = Pick(kind);
                if (thing == null) continue;
                Core.Log($"Echo: {verb} {kind} {name}, {Vector3.Distance(ghost.transform.position, thing.transform.position):0.0} m away");
                return (kind, thing);
            }
            return default;
        }

        /// <summary>
        /// One of the extra interactions. Not through ChangeState: that would start the ghost's idle time over, and it
        /// would hunt and roam less. So this calls the door, switch or prop itself, as those states do.
        /// </summary>
        private static void DoExtra(GhostAI ghost)
        {
            _owed--; // first, so something going wrong can't repeat it every frame
            _nextExtra = Time.time + ExtraAfter;
            (GhostState kind, PhotonObjectInteract thing) = Choose(ghost, $"extra ({_owed} more owed):");
            if (thing == null) return;
            _doing = kind; // so it's remembered and repeated like any other
            try
            {
                if (kind == GhostState.light) thing.GetComponent<LightSwitch>().UseLightSwitch(true, true, false);
                else if (kind == GhostState.door) TouchDoor(thing.field_Public_Door_0);
                else thing.GetComponent<Prop>().TryThrow(true, false);
            }
            finally { _doing = null; }
        }

        /// <summary>What the game's door state does, with the same chances: 70% a small push, 15% slammed shut, 15% moved slowly
        /// all the way. With a player at the door, or for a curtain, the last two are pushes too.</summary>
        private static void TouchDoor(Door door)
        {
            int roll = Random.Range(0, 100);
            bool open = !door.IsFullyOpen() && (Random.Range(0, 2) == 0 || door.field_Public_Boolean_1);
            bool push = door.TryCast<ClothDoor>() != null || door.CheckPlayersNearDoor();
            if (roll < 70)
            {
                float force = door.TryCast<HingeDoor>() != null ? Random.Range(0.01f, 0.05f)
                    : door.TryCast<SlideDoor>() != null ? Random.Range(1f, 2f)
                    : door.TryCast<ClothDoor>() != null ? Random.Range(0.5f, 0.7f) : -1f;
                door.GhostOpenDoorEvent(false, open, force);
                if (open) door.field_Public_Boolean_1 = false; // no longer shut
            }
            else if (roll < 85)
            {
                if (push) door.GhostOpenDoorEvent(true, open, 10f);
                else door.GhostOpenDoorAnimated(DoorMove.slamClose, false, true, true);
            }
            else if (push) door.GhostOpenDoorEvent(true, open, Random.Range(0.1f, 0.2f));
            else door.GhostOpenDoorAnimated(open ? DoorMove.slowOpen : DoorMove.slowClose, false, true, true);
        }

        private static (PhotonObjectInteract, string) Pick(GhostState kind)
        {
            switch (kind)
            {
                case GhostState.light:
                    LightSwitch light = AnyOf(_house.Lights, l => l.isActiveAndEnabled && SwitchPart(l) != null);
                    return light == null ? default : (SwitchPart(light), light.name);
                case GhostState.door:
                    Door door = AnyOf(_house.Doors, d => DoorBlocked(d) == null);
                    return door == null ? default : (door.field_Public_PhotonObjectInteract_0, door.name);
                default:
                    Prop prop = AnyOf(_house.Props, CanThrow);
                    return prop == null ? default : (prop.field_Public_PhotonObjectInteract_0, prop.name);
            }
        }

        /// <summary>A random one that can be used now, or null.</summary>
        private static T AnyOf<T>(List<T> things, Func<T, bool> usable) where T : Component
        {
            if (things.Count == 0) return null;
            int start = Random.Range(0, things.Count);
            // From a random place on to the first that's usable, in a list that was shuffled when it was made.
            for (int i = 0; i < things.Count; i++)
            {
                T thing = things[(start + i) % things.Count];
                if (thing != null && usable(thing)) return thing;
            }
            return null;
        }

        /// <summary>The part of a light switch the game hands to the light state, which finds the switch on the same object.</summary>
        private static PhotonObjectInteract SwitchPart(LightSwitch light) => light.GetComponent<PhotonObjectInteract>();

        /// <summary>The game's own check for a prop to throw: free to move, not in a hand and not hanging on something.
        /// And still in the house: players can carry props away.</summary>
        private static bool CanThrow(Prop prop)
        {
            if (!prop.isActiveAndEnabled || (_thrown != null && _thrown.Prop != null && _thrown.Prop.Pointer == prop.Pointer)) return false;
            // The game doesn't let the ghost throw while it is outside the map itself.
            LevelRoom ghostRoom = LevelController.field_Public_Static_LevelController_0?.field_Public_LevelRoom_1;
            if (ghostRoom != null && ghostRoom.field_Public_EnumNPublicSealedvainouex5vexUnique_0 == RoomKind.outsideMap) return false;
            PhotonObjectInteract interact = prop.field_Public_PhotonObjectInteract_0;
            return interact != null && interact.field_Public_Boolean_0 && !interact.field_Public_Boolean_1 && !Held(interact)
                && prop.GetComponent<Joint>() == null && InHouse(_house, prop.transform.position);
        }

        private static bool InHouse(House house, Vector3 place) =>
            house.Rooms.Count == 0 || house.Rooms.Any(room => room.Contains(place)); // no known rooms: everything counts

        private static void LookAroundOnceLoaded()
        {
            GameController game = GameController.field_Public_Static_GameController_0;
            if (game == null || !game.field_Public_Boolean_1) return; // not everyone has loaded the map yet
            if (_loadedAt < 0f) _loadedAt = Time.time;
            if (Time.time - _loadedAt < SettleSeconds) return;

            var house = new House();
            _house = house; // first, so something going wrong can't repeat it every frame
            LevelController level = LevelController.field_Public_Static_LevelController_0;
            AddRooms(house, level.field_Public_Il2CppReferenceArray_1_LevelRoom_0);
            AddRooms(house, level.field_Public_Il2CppReferenceArray_1_LevelRoom_1);

            foreach (LightSwitch light in UnityEngine.Object.FindObjectsOfType<LightSwitch>())
            {
                // Not the fuse box, lights that react to movement, or a second switch for the same light.
                if (light == null || light.isFuseboxSwitch || light.isMotionActivated || light.field_Public_LightSwitch_0 != null) continue;
                if (InHouse(house, light.transform.position)) house.Lights.Add(light);
            }
            foreach (Door door in UnityEngine.Object.FindObjectsOfType<Door>())
            {
                // Not the way out, or doors that never open. The door state finds the door through its handle.
                if (door == null || door.field_Public_EnumPublicSealedvaNoMaSePe5vUnique_0 is DoorKind.Main or DoorKind.PermanentLock) continue;
                PhotonObjectInteract handle = door.field_Public_PhotonObjectInteract_0;
                if (handle == null || handle.field_Public_Door_0 == null) continue;
                if (InHouse(house, door.transform.position) || InHouse(house, handle.transform.position)) house.Doors.Add(door);
            }
            foreach (Prop prop in UnityEngine.Object.FindObjectsOfType<Prop>())
            {
                // What players bring along, and the cursed possession, is Equipment. Where a prop is, is checked when throwing.
                if (prop != null && prop.TryCast<Equipment>() == null) house.Props.Add(prop);
            }
            Shuffle(house.Lights);
            Shuffle(house.Doors);
            Shuffle(house.Props);
            Core.Log($"Echo: looked around the house: {house.Rooms.Count} room boxes, {house.Lights.Count} light switches, {house.Doors.Count} doors, "
                + $"{house.Props.Count} props ({house.Props.Count(CanThrow)} can be thrown now)");
        }

        private static void AddRooms(House house, Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<LevelRoom> rooms)
        {
            if (rooms == null) return;
            foreach (LevelRoom room in rooms)
            {
                if (room == null || room.roomColliders == null || room.field_Public_EnumNPublicSealedvainouex5vexUnique_0 == RoomKind.outsideMap) continue;
                foreach (var part in room.roomColliders)
                {
                    if (part == null) continue;
                    Bounds box = part.bounds;
                    if (box.size.sqrMagnitude < 0.01f) continue; // switched off
                    box.Expand(2f * RoomMargin);
                    house.Rooms.Add(box);
                }
            }
        }

        private static void Shuffle<T>(List<T> things)
        {
            for (int i = things.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (things[i], things[j]) = (things[j], things[i]);
            }
        }

        // ---- Noticing what the ghost does ----

        /// <summary>The ghost enters a state. Returns what it was doing before, for DoneWith.</summary>
        internal static GhostState? Doing(GhostAI ghost, GhostState state)
        {
            GhostState? before = _doing;
            // While flipping a switch or throwing, the game already sends the ghost back to idle; that's still the same interaction.
            if (state is GhostState.door or GhostState.light or GhostState.throwing)
                _doing = Behaviours.CustomOf(ghost) == GhostTypes.Echo && Behaviours.IsHost(ghost) && !Hunts(ghost) ? state : null;
            return before;
        }

        internal static void DoneWith(GhostAI ghost, GhostState state, GhostState? before)
        {
            _doing = before;
            // Asking for a hunt isn't enough: the game turns it into idle when hunts aren't allowed.
            if (state == GhostState.hunting && Hunts(ghost)) DropForHunt();
        }

        private static void Remember(string what, Func<string> blocked, Action again)
        {
            Core.Log($"Echo: {what}, repeats in {RepeatAfter:0} s{(_waiting == null ? "" : $" (instead of {_waiting.What})")}");
            if (!_repeatingThrow) _thrown = null; // an earlier throw won't be repeated any more, so nothing to learn from it
            _waiting = new Waiting { What = what, At = Time.time + RepeatAfter, Blocked = blocked, Again = again };
        }

        /// <summary>A door pushed open or shut. The game may also push the door next to it; the repeat only pushes this one.</summary>
        internal static void DoorPushed(Door door, bool open, float force)
        {
            if (_doing != GhostState.door) return;
            Remember($"door push of {door.name} ({(open ? "open" : "shut")})", () => DoorBlocked(door),
                () => door.GhostOpenDoorEvent(false, CanGo(door, open) ? open : !open, force));
        }

        /// <summary>A door moved slowly open or shut, or slammed.</summary>
        internal static void DoorMoved(Door door, DoorMove move, bool b1, bool b2, bool b3)
        {
            if (_doing != GhostState.door) return;
            Remember($"door move of {door.name} ({move})", () => DoorBlocked(door), () =>
            {
                bool open = move == DoorMove.slowOpen;
                DoorMove now = CanGo(door, open) ? move : open ? DoorMove.slowClose : DoorMove.slowOpen;
                door.GhostOpenDoorAnimated(now, b1, b2, b3);
            });
        }

        /// <summary>
        /// A door that is already fully open or shut can't go further, and nobody would see the repeat. Then it goes the
        /// other way, as the game's own ghosts do with a fully open door.
        /// </summary>
        private static bool CanGo(Door door, bool open) => open ? !door.IsFullyOpen() : !door.field_Public_Boolean_1;

        private static string DoorBlocked(Door door)
        {
            if (door == null || !door.isActiveAndEnabled) return "the door is gone";
            PhotonObjectInteract handle = door.field_Public_PhotonObjectInteract_0;
            if (handle == null || !handle.enabled) return "the door can't be used";
            if (door.field_Public_Boolean_0) return "the door is locked";
            if (Held(handle)) return "someone holds the door, or it is still moving";
            return null;
        }

        /// <summary>Also with the breaker off: the game's ghosts flip switches then too.</summary>
        internal static void LightFlipped(LightSwitch light, bool b1, bool b2, bool b3)
        {
            if (_doing != GhostState.light) return;
            Remember($"flip of {light.name}", () => light == null || !light.isActiveAndEnabled ? "the switch is gone" : null,
                () => light.UseLightSwitch(b1, b2, b3));
        }

        // ---- Throws. The game rolls the kind of throw (lift, throw or both), how high it lifts and a random direction.
        // The first throw is followed to learn these, and the repeat gets the same ones. The direction comes from the
        // random numbers drawn right after the game lets go of the prop (FreezeRigidbody(false)), so the repeat sets the
        // random numbers back to what they were then. One kind (5 in 100) aims at a player instead, and aims again. ----

        internal static void PropThrown(Prop prop)
        {
            if (_doing != GhostState.throwing) return;
            PhotonObjectInteract interact = prop.field_Public_PhotonObjectInteract_0;
            if (interact == null || Held(interact)) return; // the game doesn't throw it either
            var thrown = new Throw { Prop = prop };
            Remember($"throw of {prop.name}", () =>
            {
                if (prop == null || !prop.isActiveAndEnabled) return "the prop is gone";
                PhotonObjectInteract now = prop.field_Public_PhotonObjectInteract_0;
                return now == null ? "the prop can't be used" : Held(now) ? "someone holds the prop" : null;
            }, () =>
            {
                Follow(thrown, true);
                prop.TryThrow(thrown.Roll, thrown.Lift);
            });
            Follow(thrown, false);
        }

        private static void Follow(Throw thrown, bool repeating)
        {
            _thrown = thrown;
            _repeatingThrow = repeating;
            _thrownUntil = Time.time + LongestThrow;
        }

        /// <summary>The game has rolled what kind of throw it is.</summary>
        internal static void ThrowRolled(Prop prop, float roll, float lift)
        {
            if (_thrown == null || _thrown.Prop == null || _thrown.Prop.Pointer != prop.Pointer) return;
            Core.Log($"Echo: {(_repeatingThrow ? "repeated" : "first")} throw of {prop.name}, roll {roll:0}, lift {lift:0.00}");
            if (_repeatingThrow) return;
            _thrown.Roll = Mathf.RoundToInt(roll);
            _thrown.Lift = lift;
        }

        /// <summary>The game has let go of a prop. If it's the ghost's throw, the next random numbers decide its direction.</summary>
        internal static void LetGo(PhotonObjectInteract interact)
        {
            if (_thrown == null || _thrown.Prop == null) return;
            PhotonObjectInteract own = _thrown.Prop.field_Public_PhotonObjectInteract_0;
            if (own == null || own.Pointer != interact.Pointer) return;
            if (!_repeatingThrow)
            {
                _thrown.Direction = Random.state;
                // What waits now is this throw's repeat; after anything newer this throw wouldn't be followed any more.
                if (_waiting != null) _waiting.At = Mathf.Max(_waiting.At, Time.time + SecondsToLand);
            }
            else if (_thrown.Direction.HasValue)
            {
                _randomBefore ??= Random.state;
                Random.state = _thrown.Direction.Value;
            }
            _thrown = null; // the throw lets go only once
        }

        /// <summary>Otherwise everything random in the game would go the same way again after a repeated throw.</summary>
        private static void RestoreRandom()
        {
            if (!_randomBefore.HasValue) return;
            Random.state = _randomBefore.Value;
            _randomBefore = null;
        }

        /// <summary>The game's own "in use" flag: a player has it in hand, or the ghost is moving this door.</summary>
        private static bool Held(PhotonObjectInteract thing) => thing != null && thing.field_Public_Boolean_13;
    }

    /// <summary>The game wants the ghost to interact with something near it. Echo picks something anywhere in the house.</summary>
    [HarmonyPatch(typeof(GhostActivity), nameof(GhostActivity.TryInteract))]
    internal static class EchoAnywherePatch
    {
        private static bool Prefix(GhostActivity __instance)
        {
            try { return !Echo.TakeOver(__instance.ghostAI); }
            catch (Exception ex) { Core.FailOnce("echo anywhere", "Echo interacting anywhere in the house went wrong: " + ex); return true; }
        }
    }

    /// <summary>The ghost starts doing something else. The interaction itself happens inside this call.</summary>
    [HarmonyPatch(typeof(GhostAI), nameof(GhostAI.ChangeState))]
    internal static class EchoStatePatch
    {
        private static void Prefix(GhostAI __instance, GhostState __0, out GhostState? __state)
        {
            __state = null;
            try { __state = Echo.Doing(__instance, __0); } catch (Exception ex) { Core.FailOnce("echo state", "Noticing what Echo does went wrong: " + ex); }
        }

        private static void Postfix(GhostAI __instance, GhostState __0, GhostState? __state)
        {
            try { Echo.DoneWith(__instance, __0, __state); } catch (Exception ex) { Core.FailOnce("echo state end", "Noticing what Echo does went wrong: " + ex); }
        }
    }

    [HarmonyPatch(typeof(Door), nameof(Door.GhostOpenDoorEvent))]
    internal static class EchoDoorPushPatch
    {
        private static void Prefix(Door __instance, bool __1, float __2)
        {
            try { Echo.DoorPushed(__instance, __1, __2); } catch (Exception ex) { Core.FailOnce("echo door push", "Remembering Echo's door touch went wrong: " + ex); }
        }
    }

    [HarmonyPatch(typeof(Door), nameof(Door.GhostOpenDoorAnimated), typeof(DoorMove), typeof(bool), typeof(bool), typeof(bool))]
    internal static class EchoDoorMovePatch
    {
        private static void Prefix(Door __instance, DoorMove __0, bool __1, bool __2, bool __3)
        {
            try { Echo.DoorMoved(__instance, __0, __1, __2, __3); } catch (Exception ex) { Core.FailOnce("echo door move", "Remembering Echo's door touch went wrong: " + ex); }
        }
    }

    /// <summary>The host's own call; the game then sends "Use" to everyone, which isn't hooked, so a flip counts once.</summary>
    [HarmonyPatch(typeof(LightSwitch), nameof(LightSwitch.UseLightSwitch))]
    internal static class EchoLightPatch
    {
        private static void Prefix(LightSwitch __instance, bool __0, bool __1, bool __2)
        {
            try { Echo.LightFlipped(__instance, __0, __1, __2); } catch (Exception ex) { Core.FailOnce("echo light", "Remembering Echo's light switch went wrong: " + ex); }
        }
    }

    [HarmonyPatch(typeof(Prop), nameof(Prop.TryThrow), typeof(bool), typeof(bool))]
    internal static class EchoThrowPatch
    {
        private static void Prefix(Prop __instance)
        {
            try { Echo.PropThrown(__instance); } catch (Exception ex) { Core.FailOnce("echo throw", "Remembering Echo's throw went wrong: " + ex); }
        }
    }

    /// <summary>The step of a throw that gets the rolled numbers: the kind of throw (0-99) and how high to lift. It has no
    /// readable name, but is the only one of Prop with these parameters.</summary>
    [HarmonyPatch]
    internal static class EchoThrowRollPatch
    {
        internal static IEnumerable<MethodBase> Steps => typeof(Prop)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Where(m => m.ReturnType == typeof(void) && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(float), typeof(float), typeof(bool), typeof(bool) }));

        private static IEnumerable<MethodBase> TargetMethods() => Steps;

        private static void Prefix(Prop __instance, float __0, float __1)
        {
            try { Echo.ThrowRolled(__instance, __0, __1); } catch (Exception ex) { Core.FailOnce("echo roll", "Reading Echo's throw went wrong: " + ex); }
        }
    }

    /// <summary>The game lets a prop move freely (false) or freezes it (true).</summary>
    [HarmonyPatch(typeof(PhotonObjectInteract), nameof(PhotonObjectInteract.FreezeRigidbody))]
    internal static class EchoLetGoPatch
    {
        private static void Postfix(PhotonObjectInteract __instance, bool __0)
        {
            if (__0) return;
            try { Echo.LetGo(__instance); } catch (Exception ex) { Core.FailOnce("echo let go", "Repeating the direction of Echo's throw went wrong: " + ex); }
        }
    }
}
