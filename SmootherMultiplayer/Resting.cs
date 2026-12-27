using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppPhoton.Pun;
using MelonLoader.NativeUtils;

namespace SmootherMultiplayer
{
    /// <summary>
    /// Every object that players share (props, doors, equipment: over 700 in a small house) has a script that puts it where the
    /// network says, in every frame and on every PC, also when it lies still all match. For one that rests, that work is skipped.
    /// Nothing is switched off: the game does that itself for what somebody holds, and would get mixed up.
    /// A normal patch would make each of those calls slower instead of faster, so this one works on the bare pointers.
    /// </summary>
    internal static unsafe class Resting
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void Move(IntPtr thing, IntPtr method);

        private static NativeHook<Move> _hook; // kept, or it would be cleaned up
        private static delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void> _game;
        private static int _distance, _angle; // where the game keeps these in the object

        public static bool On;
        /// <summary>For the log: how many were moved and how many were skipped.</summary>
        public static long Moved, Skipped;

        public static bool Works => _hook != null;

        public static void Start()
        {
            IntPtr type = Il2CppClassPointerStore<PhotonTransformView>.NativeClassPtr;
            IntPtr method = IL2CPP.il2cpp_class_get_method_from_name(type, "Update", 0);
            if (method == IntPtr.Zero) throw new MissingMethodException("PhotonTransformView.Update");
            _distance = Place(type, "m_Distance");
            _angle = Place(type, "m_Angle");
            var hook = new NativeHook<Move>(*(IntPtr*)method, (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)&Each);
            hook.Attach();
            _game = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)hook.TrampolineHandle;
            _hook = hook;
        }

        private static int Place(IntPtr type, string name)
        {
            IntPtr field = IL2CPP.il2cpp_class_get_field_from_name(type, name);
            if (field == IntPtr.Zero) throw new MissingFieldException("PhotonTransformView", name);
            return (int)IL2CPP.il2cpp_field_get_offset(field);
        }

        /// <summary>Hundreds of times per frame: no game objects, no memory and nothing that can fail in here.</summary>
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static void Each(IntPtr thing, IntPtr method)
        {
            if (On && Sums.Rests(*(float*)(thing + _distance), *(float*)(thing + _angle)))
            {
                Skipped++;
                return;
            }
            Moved++;
            _game(thing, method);
        }
    }
}
