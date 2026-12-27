using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MapMaker.World
{
    /// <summary>
    /// Keeps the lobby's own things in their place while levels wake up next to it. A level has its own player, sounds and
    /// so on, and as they wake up they write themselves down as "the" player and "the" sounds of the game. When the level
    /// is unloaded, the game is left with things that are gone: its Start button then stops halfway, and the journal
    /// doesn't open. So what the game's scripts point to is remembered before, and put back.
    /// </summary>
    internal static unsafe class LobbyThings
    {
        private const string Code = "Assembly-CSharp.dll";
        private const int StaticField = 0x10, Literal = 0x40, ClassType = 0x12;

        /// <summary>A place where a script of the game writes down an object: of the class itself, or of the one object of that class.</summary>
        private sealed class Spot
        {
            public string Name;
            public IntPtr Field;
            public Object Holder; // null: the class itself
            public int Offset; // in the holder
            public Object Own; // also keeps its script alive in memory
            public IntPtr OwnAt;
        }

        private static readonly List<Spot> Spots = new();
        private static readonly HashSet<string> Restored = new();
        private static float _volume;

        /// <summary>Before the first level is loaded. Looks at everything there is, so only once per start.</summary>
        public static void Learn()
        {
            Forget();
            _volume = AudioListener.volume; // a level that wakes up makes the game silent
            IntPtr anyObject = Il2CppClassPointerStore<Object>.NativeClassPtr, script = Il2CppClassPointerStore<MonoBehaviour>.NativeClassPtr;
            var seen = new HashSet<IntPtr>();
            // The classes of scripts that exist now: those are in use, so reading them is safe.
            foreach (MonoBehaviour one in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
            {
                if (one == null) continue;
                for (IntPtr type = IL2CPP.il2cpp_object_get_class(one.Pointer); type != IntPtr.Zero && type != script && seen.Add(type); type = IL2CPP.il2cpp_class_get_parent(type))
                    if (Text(IL2CPP.il2cpp_image_get_name(IL2CPP.il2cpp_class_get_image(type))) == Code && il2cpp_class_get_static_field_data(type) != IntPtr.Zero)
                        foreach (var (field, of) in Fields(type, true, anyObject))
                        {
                            Spot spot = Add(type, field, null);
                            if (of == type && spot.Own != null) // the one object of this class: what it points to counts too
                                foreach (var (inner, _) in Fields(type, false, anyObject)) Add(type, inner, spot.Own);
                        }
            }
        }

        private static List<(IntPtr field, IntPtr of)> Fields(IntPtr type, bool ofClass, IntPtr anyObject)
        {
            var found = new List<(IntPtr, IntPtr)>();
            IntPtr at = IntPtr.Zero;
            for (IntPtr field; (field = IL2CPP.il2cpp_class_get_fields(type, ref at)) != IntPtr.Zero;)
            {
                int flags = (int)IL2CPP.il2cpp_field_get_flags(field);
                if ((flags & StaticField) != 0 != ofClass || (flags & Literal) != 0 || (int)IL2CPP.il2cpp_field_get_offset(field) < 0) continue;
                IntPtr kind = IL2CPP.il2cpp_field_get_type(field);
                if ((int)IL2CPP.il2cpp_type_get_type(kind) != ClassType) continue;
                IntPtr of = IL2CPP.il2cpp_class_from_type(kind);
                if (of != IntPtr.Zero && IL2CPP.il2cpp_class_is_subclass_of(of, anyObject, false)) found.Add((field, of));
            }
            return found;
        }

        private static Spot Add(IntPtr type, IntPtr field, Object holder)
        {
            var spot = new Spot { Name = Text(IL2CPP.il2cpp_class_get_name(type)), Field = field, Holder = holder, Offset = (int)IL2CPP.il2cpp_field_get_offset(field) };
            Remember(spot, Read(spot));
            Spots.Add(spot);
            return spot;
        }

        private static void Remember(Spot spot, IntPtr now) => (spot.OwnAt, spot.Own) = (now, now == IntPtr.Zero ? null : new Object(now));

        private static IntPtr Read(Spot spot)
        {
            if (spot.Holder is not null) return *(IntPtr*)(spot.Holder.Pointer + spot.Offset);
            IntPtr now = IntPtr.Zero;
            IL2CPP.il2cpp_field_static_get_value(spot.Field, &now);
            return now;
        }

        private static void Write(Spot spot, IntPtr to)
        {
            if (spot.Holder is null) IL2CPP.il2cpp_field_static_set_value(spot.Field, (void*)to);
            else IL2CPP.il2cpp_gc_wbarrier_set_field(spot.Holder.Pointer, spot.Holder.Pointer + spot.Offset, to);
        }

        /// <summary>Every picture while levels come and go; it only reads as long as nothing changed.</summary>
        /// <param name="level">The level that is next to the menu now.</param>
        public static void Keep(string level)
        {
            foreach (Spot spot in Spots)
            {
                IntPtr now = Read(spot);
                if (now == spot.OwnAt) continue;
                Object other = now == IntPtr.Zero ? null : new Object(now);
                bool gone = other == null;
                // The lobby itself may choose something else in the meantime, or nothing.
                if (gone ? now == IntPtr.Zero && spot.Holder is not null : !IsOf(other, level)) { Remember(spot, now); continue; }
                if (spot.Own == null) Remember(spot, IntPtr.Zero);
                Write(spot, spot.OwnAt);
                Restored.Add(spot.Name);
            }
        }

        public static void Loud() => AudioListener.volume = _volume;

        private static bool IsOf(Object thing, string level)
        {
            GameObject body = thing.TryCast<GameObject>();
            if (body == null) { Component part = thing.TryCast<Component>(); body = part == null ? null : part.gameObject; }
            return body != null && level != null && body.scene.name == level;
        }

        /// <summary>All levels are gone.</summary>
        public static void Forget()
        {
            if (Restored.Count > 0) Core.Log($"CHECK OK  the lobby has its own things back after the furniture: {string.Join(", ", Restored)} ({Spots.Count} places watched)");
            Restored.Clear();
            Spots.Clear();
        }

        private static string Text(IntPtr name) => Marshal.PtrToStringUTF8(name);

        [DllImport("GameAssembly", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr il2cpp_class_get_static_field_data(IntPtr type);
    }
}
