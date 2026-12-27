using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Common;
using UnityEngine;
using DoorKind = Il2Cpp.EnumPublicSealedvaNoMaSePe5vUnique;
using GhostState = Il2Cpp.GhostAI.EnumNPublicSealedvaidwahufalidothfuapUnique;
using IdleLogic = Il2Cpp.ObjectPublicSiGhInLeInSiGaSoInFrUnique;

namespace CustomGhosts
{
    /// <summary>
    /// Kikimora keeps the house tidy. It roams about twice as often as other ghosts and never throws anything, but every
    /// light left on, door left open and belonging moved since the contract started is mess, and mess makes it hunt
    /// earlier and do more. Its hunts are also faster for every different door, light and belonging that players touched
    /// since the last hunt, even when it was put back.
    ///
    /// Between its actions a ghost is idle for 2 to 6 seconds, then decides what to do next (IdleLogic, on the host). The
    /// game first fills in, from scratch every time, what the ghost's type changes about that decision: extra activity,
    /// extra points for the hunt roll (how some of the game's own ghosts hunt early) and how rarely it wanders. Kikimora
    /// sets those same three numbers. So a hunt is still the game's own: not in the setup phase, after a smudge, or near
    /// a crucifix.
    /// </summary>
    public static class Kikimora
    {
        // Mess, in points of average sanity: at 25 it can hunt from 75% sanity instead of 50%.
        private const float LightPoints = 3f, DoorPoints = 2f, PropPoints = 3f, MostMess = 25f;
        /// <summary>Extra activity per point of mess (the game's activity goes from 0 to 100).</summary>
        private const float ActivityPerPoint = 1.2f;
        /// <summary>Higher is rarer. A normal ghost (1) wanders in 1 of 3 quiet moments, at 0.5 in 2 of 3.</summary>
        private const float WanderRarity = 0.5f;
        /// <summary>A belonging within this many metres of its old place is in its place (so falling over is no mess).</summary>
        private const float PropTolerance = 1f;
        private const float ScanInterval = 1f;
        /// <summary>From when everyone has loaded: the game then sets its starting doors and lights, and props fall into place.</summary>
        private const float SettleSeconds = 8f;
        /// <summary>What changes this soon after the ghost touched it was done by the ghost.</summary>
        private const float GhostTouchSeconds = 6f;
        // Hunt speed in m/s: what it starts at, what every touched thing adds, and the most it can be (reached at 20 things).
        private const float BaseSpeed = 1.7f, SpeedPerTouch = 0.05f, TopSpeed = 2.7f;

        /// <summary>The hooks only this ghost needs; Core.PatchAll applies them. Same fields as Core.Hooks.</summary>
        internal static readonly (Type hook, Func<bool> found, string lost)[] Hooks =
        {
            (typeof(KikimoraMoodPatch), () => IdleCode.Traits.Count > 0, "Kikimora roaming more and getting aggressive about mess"),
            (typeof(KikimoraActionPatch), null, "Kikimora wandering on instead of throwing, and telling its own mess from the players'"),
            (typeof(KikimoraThrowPatch), () => KikimoraThrowPatch.Throws.Length > 0, "Kikimora never throwing anything"),
        };

        /// <summary>A light, door or belonging in the house, and how it was when the contract started.</summary>
        private sealed class Item
        {
            public LightSwitch Light;
            public Door Door;
            public Prop Prop;
            public IntPtr Interact;     // the game's "can be interacted with" part: what the ghost says it touches
            public bool StartedMessy;   // a light already on or a door already open
            public Vector3 Home;        // where a belonging was
            public bool Messy, ByGhost;
            public bool Touched;        // by a player, since the last hunt
        }

        private static List<Item> _items;
        private static readonly Dictionary<IntPtr, float> _touched = new();
        private static float _loadedAt = -1f, _nextScan, _lastEvent = -100f;
        private static (int lights, int doors, int props) _counted;

        /// <summary>How many things players touched since the last hunt, and that number when the current hunt started (-1: no hunt).</summary>
        private static int _touches, _huntTouches = -1;

        /// <summary>From 0 (tidy) to MostMess.</summary>
        private static float _mess;

        /// <summary>On every scene load.</summary>
        public static void Reset()
        {
            _items = null;
            _touched.Clear();
            _loadedAt = -1f;
            _nextScan = 0f;
            _lastEvent = -100f;
            _counted = default;
            _mess = 0f;
            _touches = 0;
            _huntTouches = -1;
        }

        /// <summary>Its hunting speed in m/s, before the bonus for seeing a player, difficulty, smudging and the like.</summary>
        internal static float HuntSpeed() => SpeedAfter(_huntTouches >= 0 ? _huntTouches : _touches);

        private static float SpeedAfter(int touches) => Mathf.Min(TopSpeed, BaseSpeed + touches * SpeedPerTouch);

        /// <summary>
        /// Fixes the speed when a hunt starts, and forgets what was touched when it ends. The game sets Boolean_6 only once a
        /// hunt really goes on (a smudge doesn't change it); a hunt it refuses, or that a crucifix stops, is out of the
        /// hunting state again within the same step. Ghost events look like a hunt to Behaviours.IsHunting, but not here.
        /// </summary>
        private static void FollowHunt(GhostAI ghost)
        {
            bool hunts = ghost.field_Public_EnumNPublicSealedvaidwahufalidothfuapUnique_0 == GhostState.hunting && ghost.field_Public_Boolean_6;
            if (hunts == _huntTouches >= 0) return;
            if (hunts)
            {
                _huntTouches = _touches;
                Core.Log($"Kikimora: hunts at {HuntSpeed():0.00} m/s, because players touched {_huntTouches} things since the last hunt");
                return;
            }
            Core.Log($"Kikimora: hunt over, forgets the {_huntTouches} things players touched");
            _huntTouches = -1;
            _touches = 0;
            if (_items != null) foreach (Item item in _items) item.Touched = false;
        }

        /// <summary>A player (any of them) used a light switch, or took hold of a door or belonging. During a hunt it doesn't count.</summary>
        private static void OnTouched(List<Item> house, Item item, string name)
        {
            // Not for a house from before, or after someone else became the host.
            if (house != _items || item.Touched || _huntTouches >= 0 || !IsTheGhost() || !Behaviours.IsHost(Behaviours.Ghost)) return;
            item.Touched = true;
            _touches++;
            Core.Log($"Kikimora: a player touched '{name}' ({_touches} things since the last hunt); next hunt at {SpeedAfter(_touches):0.00} m/s");
        }

        /// <summary>
        /// Has the game tell when a player touches this. It tells the host about every player, and only about players: the
        /// ghost and lights that react to movement use switches without it, and the ghost never takes hold of anything.
        /// </summary>
        private static void Follow(List<Item> house, Item item, PhotonObjectInteract interact, string name)
        {
            if (interact == null) return;
            try
            {
                Action touched = () =>
                {
                    try { OnTouched(house, item, name); } catch (Exception ex) { Core.FailOnce("kikimora touch", "Counting what players touch went wrong: " + ex); }
                };
                if (item.Light != null) interact.AddUseNetworkedEvent(touched);
                else interact.AddGrabbedAnyPlayerEvent(touched);
            }
            catch (Exception ex) { Core.FailOnce("kikimora follow", "Kikimora won't notice players touching some things, so they don't make its hunts faster: " + ex); }
        }

        internal static bool IsTheGhost() => Behaviours.CustomOf(Behaviours.Ghost) == GhostTypes.Kikimora;

        /// <summary>Every frame while this is the contract's ghost, on every player's game.</summary>
        public static void Update(GhostAI ghost, bool hunting)
        {
            if (!Behaviours.IsHost(ghost)) return;
            FollowHunt(ghost);
            if (Time.time < _nextScan) return;
            _nextScan = Time.time + ScanInterval;

            if (_items == null)
            {
                GameController game = GameController.field_Public_Static_GameController_0;
                if (game == null || !game.field_Public_Boolean_1) return; // not everyone has loaded the map yet
                if (_loadedAt < 0f) _loadedAt = Time.time;
                if (Time.time - _loadedAt >= SettleSeconds) _items = LookAround();
                return;
            }
            if (ghost.field_Public_EnumNPublicSealedvaidwahufalidothfuapUnique_0 == GhostState.randomEvent) _lastEvent = Time.time;
            CountMess(hunting || Time.time - _lastEvent < GhostTouchSeconds);
        }

        /// <summary>Remembers how the house is at the start, once per contract.</summary>
        private static List<Item> LookAround()
        {
            var items = new List<Item>();
            LightSwitch[] switches = UnityEngine.Object.FindObjectsOfType<LightSwitch>();
            foreach (LightSwitch light in switches)
            {
                // Not the fuse box, lights that react to movement, or a second switch for the same light.
                if (light == null || light.isFuseboxSwitch || light.isMotionActivated || light.field_Public_LightSwitch_0 != null) continue;
                items.Add(new Item { Light = light, Interact = PointerOf(light.photonInteract), StartedMessy = Ask(SwitchedOn, light) });
            }
            foreach (Door door in UnityEngine.Object.FindObjectsOfType<Door>())
            {
                // Not the way out: players can't get in without opening it.
                if (door == null || door.field_Public_EnumPublicSealedvaNoMaSePe5vUnique_0 == DoorKind.Main) continue;
                items.Add(new Item { Door = door, Interact = PointerOf(door.field_Public_PhotonObjectInteract_0), StartedMessy = IsOpen(door) });
            }
            foreach (Prop prop in UnityEngine.Object.FindObjectsOfType<Prop>())
            {
                // What players bring along, and the cursed possession, is Equipment.
                if (prop == null || prop.TryCast<Equipment>() != null) continue;
                items.Add(new Item { Prop = prop, Interact = PointerOf(prop.field_Public_PhotonObjectInteract_0), Home = prop.transform.position });
            }
            foreach (Item item in items)
            {
                if (item.Light != null) Follow(items, item, item.Light.photonInteract, item.Light.name);
                else if (item.Door != null) Follow(items, item, item.Door.field_Public_PhotonObjectInteract_0, item.Door.name);
                else Follow(items, item, item.Prop.field_Public_PhotonObjectInteract_0, item.Prop.name);
            }
            // A second switch is the same light.
            foreach (LightSwitch light in switches)
            {
                LightSwitch main = light == null ? null : light.field_Public_LightSwitch_0;
                Item item = main == null ? null : items.Find(i => i.Light != null && i.Light.Pointer == main.Pointer);
                if (item != null) Follow(items, item, light.photonInteract, main.name);
            }
            Core.Log($"Kikimora: looked around the house: {items.Count(i => i.Light != null)} lights ({items.Count(i => i.Light != null && i.StartedMessy)} already on), "
                + $"{items.Count(i => i.Door != null)} doors ({items.Count(i => i.Door != null && i.StartedMessy)} already open), {items.Count(i => i.Prop != null)} belongings");
            return items;
        }

        // The game's own "is this light on" (false while the power is off) and "is its switch on". C# only lets the numbered
        // property be used directly, so they are looked up by their readable names, which survive an update.
        private static readonly Func<LightSwitch, bool> Lit = Question("get_isOn"), SwitchedOn = Question("get_IsSwitchOn");

        private static Func<LightSwitch, bool> Question(string name)
        {
            MethodInfo method = typeof(LightSwitch).GetMethod(name, Type.EmptyTypes);
            return method == null ? null : (Func<LightSwitch, bool>)method.CreateDelegate(typeof(Func<LightSwitch, bool>));
        }

        private static bool Ask(Func<LightSwitch, bool> question, LightSwitch light)
        {
            if (question != null) return question(light);
            Core.FailOnce("kikimora lights", "Kikimora can't tell which lights are on in this version of the game, so lights don't count as mess.");
            return false;
        }

        private static IntPtr PointerOf(PhotonObjectInteract interact) => interact == null ? IntPtr.Zero : interact.Pointer;

        /// <summary>The game's own "this door is closed"; it is the same on every player's game.</summary>
        private static bool IsOpen(Door door) => !door.field_Public_Boolean_1;

        private static bool IsMessy(Item item)
        {
            if (item.Light != null) return !item.StartedMessy && Ask(Lit, item.Light);
            if (item.Door != null) return !item.StartedMessy && IsOpen(item.Door);
            // Not something that is gone (like a key that was picked up), or still in someone's hands.
            if (item.Prop == null || !item.Prop.gameObject.activeInHierarchy) return false;
            PhotonObjectInteract interact = item.Prop.field_Public_PhotonObjectInteract_0;
            if (interact != null && interact.field_Public_Boolean_13) return false;
            return Vector3.Distance(item.Prop.transform.position, item.Home) > PropTolerance;
        }

        /// <param name="ghostIsBusy">During a hunt or a ghost event, doors and lights change because of the ghost.</param>
        private static void CountMess(bool ghostIsBusy)
        {
            int lights = 0, doors = 0, props = 0, own = 0;
            foreach (Item item in _items)
            {
                bool messy;
                try
                {
                    bool touched = item.Interact != IntPtr.Zero && _touched.TryGetValue(item.Interact, out float when) && Time.time - when < GhostTouchSeconds;
                    // The ghost moved it (some props it can teleport): this is its place now.
                    if (touched && item.Prop != null) item.Home = item.Prop.transform.position;
                    messy = IsMessy(item);
                    // Who made the mess is decided when it appears, and stays so until it's tidied.
                    if (!messy) item.ByGhost = false;
                    else if (!item.Messy) item.ByGhost = (item.Light != null || item.Door != null) && (touched || ghostIsBusy);
                    item.Messy = messy;
                }
                catch (Exception ex) { Core.FailOnce("kikimora item", "Kikimora couldn't check something in the house: " + ex); continue; }

                if (!messy) continue;
                if (item.ByGhost) own++;
                else if (item.Light != null) lights++;
                else if (item.Door != null) doors++;
                else props++;
            }

            _mess = Mathf.Min(MostMess, lights * LightPoints + doors * DoorPoints + props * PropPoints);
            if (_counted == (lights, doors, props)) return;
            _counted = (lights, doors, props);
            Core.Log($"Kikimora: mess {_mess:0} of {MostMess:0} (lights on {lights}, doors open {doors}, belongings moved {props}; left out because the ghost did it: {own}); "
                + $"hunts up to {HuntBonus} sanity points earlier, activity +{ActivityBonus}");
        }

        private static int HuntBonus => Mathf.Clamp(Mathf.RoundToInt(_mess), 0, (int)MostMess);
        private static int ActivityBonus => Mathf.Clamp(Mathf.RoundToInt(_mess * ActivityPerPoint), 0, 50);

        /// <summary>
        /// After the game has filled in what the ghost's type changes about its next decision. The game has nothing for
        /// Kikimora (0, 0 and 1), so its own numbers are put there, not added: they can't pile up.
        /// </summary>
        internal static void ChangeMood(IdleLogic idle)
        {
            GhostAI ghost = idle.field_Private_GhostAI_0;
            if (Behaviours.CustomOf(ghost) != GhostTypes.Kikimora || !Behaviours.IsHost(ghost)) return;
            if (idle.field_Private_Int32_1 != 0 || idle.field_Private_Int32_2 != 0 || idle.field_Private_Single_1 != 1f)
            {
                Core.FailOnce("kikimora mood", $"Kikimora: the game's idle step isn't as expected ({idle.field_Private_Int32_1}, {idle.field_Private_Int32_2}, {idle.field_Private_Single_1}), so it roams and hunts like a normal ghost.");
                return;
            }
            idle.field_Private_Int32_1 = ActivityBonus;
            idle.field_Private_Int32_2 = HuntBonus;
            idle.field_Private_Single_1 = WanderRarity;
        }

        /// <summary>The ghost starts doing something, perhaps with a light, door or prop. False when it mustn't.</summary>
        internal static bool Allows(GhostAI ghost, GhostState action, PhotonObjectInteract target)
        {
            if (Behaviours.CustomOf(ghost) != GhostTypes.Kikimora || !Behaviours.IsHost(ghost)) return true;
            if (action == GhostState.throwing)
            {
                // It has to do something else: an idle ghost whose action fails decides again every frame, hunts included.
                Core.Log($"Kikimora: leaves '{(target == null ? "something" : target.name)}' where it is instead of throwing it, and wanders on");
                ghost.ChangeState(GhostState.wander, null, false);
                return false;
            }
            if (action == GhostState.randomEvent) _lastEvent = Time.time;
            if (target != null) _touched[target.Pointer] = Time.time;
            return true;
        }
    }

    /// <summary>
    /// Finds the step of an idle ghost's decision that fills in what its type changes. Like HuntCode: by its code, or by
    /// its name in the version of the game that was checked.
    /// </summary>
    internal static class IdleCode
    {
        private const string CheckedVersion = "0.21.1.0", TraitsName = "Method_Private_Void_19";
        private const int LongestLook = 0x200; // what it's recognised by is in its first 0x100 bytes

        private static List<MethodBase> _traits;

        /// <summary>Looked up once, before this ghost's hooks: a hooked step's code is somewhere else.</summary>
        public static List<MethodBase> Traits => _traits ??= Find();

        private static List<MethodBase> Find()
        {
            MethodInfo[] methods = typeof(IdleLogic).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(m => m.Name.StartsWith("Method_Private_Void_") && m.ReturnType == typeof(void) && m.GetParameters().Length == 0).ToArray();
            var found = new List<MethodBase>();
            string how = "by its code";
            try { found.AddRange(Recognise(methods)); }
            catch (Exception ex) { Core.Warn($"Couldn't read the game's idle ghost code ({ex.Message}); going by its name in game version {CheckedVersion} instead."); }
            if (found.Count == 0 && UnityEngine.Application.version == CheckedVersion)
            {
                how = "by its name";
                found.AddRange(methods.Where(m => m.Name == TraitsName));
            }
            Core.Log($"Idle step for Kikimora: {(found.Count == 0 ? "not found" : string.Join(", ", found.Select(m => m.Name)) + ", found " + how)}.");
            return found;
        }

        private static List<MethodBase> Recognise(MethodInfo[] methods)
        {
            ProcessModule game = Process.GetCurrentProcess().Modules.Cast<ProcessModule>()
                .First(m => string.Equals(m.ModuleName, "GameAssembly.dll", StringComparison.OrdinalIgnoreCase));
            long from = game.BaseAddress.ToInt64(), to = from + game.ModuleMemorySize;
            var addresses = methods.Select(m => (method: m, at: Address(m))).Where(x => x.at >= from && x.at < to).ToList();
            var code = HuntScan.Cut(addresses.Select(x => x.at), (at, length) =>
            {
                var bytes = new byte[(int)Math.Min(Math.Min(length, LongestLook), to - at)];
                Marshal.Copy(new IntPtr(at), bytes, 0, bytes.Length);
                return bytes;
            });
            return addresses.Where(x => SetsWanderRarity(code[x.at].Code)).Select(x => (MethodBase)x.method).ToList();
        }

        /// <summary>It starts with setting how rarely the ghost wanders (at 0x2C) back to 1. In 0.21.1.0 no other step does.</summary>
        private static bool SetsWanderRarity(byte[] code)
        {
            for (int i = 0; i + 7 <= code.Length; i++)
                if (code[i] == 0xC7 && code[i + 1] >= 0x40 && code[i + 1] <= 0x47 && code[i + 2] == 0x2C && BitConverter.ToSingle(code, i + 3) == 1f) return true;
            return false;
        }

        /// <summary>Where a function of the game starts in memory; 0 when unknown.</summary>
        private static long Address(MethodInfo method)
        {
            object info = Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(method)?.GetValue(null);
            return info is IntPtr pointer && pointer != IntPtr.Zero ? Marshal.ReadIntPtr(pointer).ToInt64() : 0;
        }
    }

    // ---- Roaming, activity and hunting earlier: after the game's own "what does this ghost type change". ----

    [HarmonyPatch]
    internal static class KikimoraMoodPatch
    {
        private static IEnumerable<MethodBase> TargetMethods() => IdleCode.Traits;

        private static void Postfix(IdleLogic __instance)
        {
            try { Kikimora.ChangeMood(__instance); } catch (Exception ex) { Core.FailOnce("kikimora mood", "Kikimora's reaction to mess went wrong: " + ex); }
        }
    }

    // ---- Every new action of the ghost: throwing becomes wandering, and what it touches isn't the players' mess. ----

    [HarmonyPatch(typeof(GhostAI), nameof(GhostAI.ChangeState))]
    internal static class KikimoraActionPatch
    {
        private static bool Prefix(GhostAI __instance, GhostState __0, PhotonObjectInteract __1)
        {
            try { return Kikimora.Allows(__instance, __0, __1); }
            catch (Exception ex) { Core.FailOnce("kikimora action", "Following what Kikimora does went wrong: " + ex); return true; }
        }
    }

    /// <summary>
    /// The throw itself. All ghost throws go through it: also the ones during a hunt and the ones players ask for by
    /// voice. Players' own throws don't.
    /// </summary>
    [HarmonyPatch]
    internal static class KikimoraThrowPatch
    {
        internal static readonly MethodBase[] Throws = typeof(Prop).GetMethods().Where(m => m.Name == nameof(Prop.TryThrow)).Cast<MethodBase>().ToArray();

        private static IEnumerable<MethodBase> TargetMethods() => Throws;

        private static int _blocked;

        private static bool Prefix(Prop __instance)
        {
            try
            {
                if (!Kikimora.IsTheGhost()) return true;
                if (_blocked++ % 20 == 0) Core.Log($"Kikimora: too tidy to throw '{__instance.name}' ({_blocked} throws stopped so far)");
                return false;
            }
            catch (Exception ex) { Core.FailOnce("kikimora throw", "Keeping Kikimora from throwing went wrong: " + ex); return true; }
        }
    }
}
