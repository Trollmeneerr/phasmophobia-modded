using System;
using System.Collections.Generic;
using System.Diagnostics;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Pun;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SmootherFrames
{
    /// <summary>
    /// Tiny things that never move cast no shadow. A lamp with shadows draws everything around it again, for up to six sides.
    /// Done once per level, a little in each frame. On some maps the game switches the shadows of a whole room on and off, from a
    /// list of what is in it; what is changed here is taken off that list, or the game would switch it on again.
    /// </summary>
    internal static class SmallShadows
    {
        private const double PerFrame = 0.5; // milliseconds

        private enum Job { None, Lists, Models, Looks, OffTheLists, Done }

        private static readonly List<Renderer> Changed = new(), Parts = new();
        private static readonly HashSet<IntPtr> ChangedAt = new(), InLists = new(), InModels = new();
        private static readonly List<(LevelRoom Room, Renderer Look)> Taken = new();
        private static Il2CppSystem.Type[] _moving;
        private static Il2CppArrayBase<MeshRenderer> _looks;
        private static Il2CppArrayBase<LODGroup> _models;
        private static Il2CppArrayBase<LevelRoom> _rooms;
        private static Job _job;
        private static int _at, _inside, _all, _frames;
        private static long _spent, _worst;

        public static bool Started => _job != Job.None;
        public static bool Busy => _job != Job.None && _job != Job.Done;
        public static int Count => Changed.Count;

        public static void Begin()
        {
            long start = Stopwatch.GetTimestamp();
            _moving ??= new[]
            {
                Il2CppType.Of<Rigidbody>(), Il2CppType.Of<PhotonView>(), Il2CppType.Of<MonoBehaviourPun>(), Il2CppType.Of<Animator>(), Il2CppType.Of<Animation>(),
                Il2CppType.Of<Prop>(), Il2CppType.Of<Door>(), Il2CppType.Of<Window>(), Il2CppType.Of<Painting>(), Il2CppType.Of<Kickable>(), Il2CppType.Of<TeleportableObject>(),
                Il2CppType.Of<GarageDoorAnimator>(), Il2CppType.Of<ChildPhotonInteract>(), Il2CppType.Of<PhotonInteractEvents>()
            };
            // All of them stay in these arrays while this works, so an address keeps meaning the same thing.
            _rooms = Object.FindObjectsOfType<LevelRoom>();
            _models = Object.FindObjectsOfType<LODGroup>();
            _looks = Object.FindObjectsOfType<MeshRenderer>();
            (_job, _at, _inside, _all, _frames) = (Job.Lists, 0, 0, _looks.Length, 0);
            _spent = _worst = Stopwatch.GetTimestamp() - start;
        }

        /// <summary>Every frame, until it is done.</summary>
        public static void Step()
        {
            if (!Busy) return;
            long start = Stopwatch.GetTimestamp();
            var budget = new Budget(start, PerFrame, Stopwatch.Frequency);
            do Next(); while (Busy && budget.Left(Stopwatch.GetTimestamp()));
            long spent = Stopwatch.GetTimestamp() - start;
            _spent += spent;
            _worst = Math.Max(_worst, spent);
            _frames++;
            if (Busy) return;
            double ms = 1000.0 / Stopwatch.Frequency;
            ModLog.Msg($"Small things without a shadow: {Changed.Count} of {_all} (off the lists of rooms: {Taken.Count}). It took {_spent * ms:0.0} ms in {_frames + 1} frames, {_worst * ms:0.0} ms at most in one");
        }

        private static void Next()
        {
            switch (_job)
            {
                case Job.Lists:
                    if (NextInRoom(false) is { } listed) InLists.Add(listed.Pointer);
                    break;
                case Job.Models:
                    if (_at >= _models.Length) Go(Job.Looks);
                    else if (_models[_at++] is { } model && model != null) Judge(model);
                    break;
                case Job.Looks:
                    if (_at >= _looks.Length) Go(Job.OffTheLists);
                    else if (_looks[_at++] is { } look && look != null && !InModels.Contains(look.Pointer) && Casts(look) && Rules.IsSmall(SizeOf(look)) && !Moves(look)) Change(look);
                    break;
                case Job.OffTheLists:
                    if (InLists.Count == 0 || Changed.Count == 0) Go(Job.Done); else NextInRoom(true);
                    break;
            }
        }

        private static void Go(Job job)
        {
            (_job, _at, _inside) = (job, 0, 0);
            if (job != Job.Done) return;
            (_looks, _models, _rooms) = (null, null, null);
            ChangedAt.Clear();
            InLists.Clear();
            InModels.Clear();
            Parts.Clear();
        }

        /// <summary>One thing on the list of a room, from the last to the first.</summary>
        /// <param name="take">Takes it off the list when it was changed.</param>
        private static Renderer NextInRoom(bool take)
        {
            if (_at >= _rooms.Length)
            {
                Go(take ? Job.Done : Job.Models);
                return null;
            }
            LevelRoom room = _rooms[_at];
            var list = room != null ? room.staticRenderers : null;
            int n = list == null ? -1 : list.Count - 1 - _inside;
            if (n < 0)
            {
                _at++;
                _inside = 0;
                return null;
            }
            Renderer look = list[n];
            _inside++;
            if (look == null) return null;
            if (!take || !ChangedAt.Contains(look.Pointer)) return look;
            list.RemoveAt(n);
            _inside--; // the ones before it kept their number, and the list is one shorter
            Taken.Add((room, look));
            // The game may have switched it on again since.
            if (look.shadowCastingMode != ShadowCastingMode.Off) look.shadowCastingMode = ShadowCastingMode.Off;
            return look;
        }

        /// <summary>Several models of one thing, for near and far: all or none, by the biggest.</summary>
        private static void Judge(LODGroup model)
        {
            Parts.Clear();
            bool fits = true;
            float longest = 0f;
            var levels = model.GetLODs();
            for (int n = 0; n < levels.Length; n++)
            {
                if (levels[n].renderers is not { } looks) continue;
                for (int l = 0; l < looks.Length; l++)
                {
                    Renderer look = looks[l];
                    if (look == null) continue;
                    InModels.Add(look.Pointer);
                    if (!fits) continue;
                    fits = look.TryCast<MeshRenderer>() != null && look.shadowCastingMode is ShadowCastingMode.On or ShadowCastingMode.Off;
                    longest = Math.Max(longest, SizeOf(look));
                    if (fits && Casts(look)) Parts.Add(look);
                }
            }
            if (!fits || Parts.Count == 0 || !Rules.IsSmall(longest) || Moves(model)) return;
            foreach (Renderer look in Parts) if (Moves(look)) return;
            foreach (Renderer look in Parts) Change(look);
        }

        /// <summary>Also when the game has it off for now, because nobody sees its room.</summary>
        private static bool Casts(Renderer look) => look.shadowCastingMode switch
        {
            ShadowCastingMode.On => true,
            ShadowCastingMode.Off => InLists.Contains(look.Pointer),
            _ => false
        };

        private static float SizeOf(Renderer look)
        {
            Vector3 size = look.bounds.size;
            return Rules.Longest(size.x, size.y, size.z);
        }

        /// <summary>Whether it is part of something that can move, be used or be picked up.</summary>
        private static bool Moves(Component thing)
        {
            foreach (Il2CppSystem.Type type in _moving) if (thing.GetComponentInParent(type, true) != null) return true;
            return false;
        }

        private static void Change(Renderer look)
        {
            if (!ChangedAt.Add(look.Pointer)) return;
            Changed.Add(look);
            if (look.shadowCastingMode != ShadowCastingMode.Off) look.shadowCastingMode = ShadowCastingMode.Off;
        }

        /// <summary>All shadows as in the normal game, also halfway through the work.</summary>
        public static void PutBack()
        {
            foreach (Renderer look in Changed)
                if (look != null && look.shadowCastingMode == ShadowCastingMode.Off) look.shadowCastingMode = ShadowCastingMode.On;
            LevelRoom last = null;
            bool dark = false;
            foreach (var (room, look) in Taken)
            {
                if (room == null || look == null || room.staticRenderers is not { } list) continue;
                if (room != last) (last, dark) = (room, IsDark(list));
                if (dark) look.shadowCastingMode = ShadowCastingMode.Off;
                list.Add(look);
            }
            Drop();
        }

        /// <summary>Whether the game has the shadows of this room off now. All on its list are alike.</summary>
        private static bool IsDark(Il2CppSystem.Collections.Generic.List<Renderer> list)
        {
            for (int n = 0; n < list.Count; n++) if (list[n] is { } look && look != null) return look.shadowCastingMode == ShadowCastingMode.Off;
            return false;
        }

        /// <summary>The level is gone, and everything of it too.</summary>
        public static void Drop()
        {
            Go(Job.Done);
            Changed.Clear();
            Taken.Clear();
            _job = Job.None;
        }
    }
}
