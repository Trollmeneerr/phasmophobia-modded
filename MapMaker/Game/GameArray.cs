using System;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace MapMaker.Game
{
    /// <summary>
    /// Arrays for the game. The game cleans up its memory a little at a time, and has to be told of everything that is put in an array
    /// while it does that. Il2CppReferenceArray doesn't: what only such an array still knew could be thrown away. That is how the blocked
    /// version of a hiding place got lost, and the game then stopped blocking the others too.
    /// </summary>
    internal static class GameArray
    {
        private static readonly int First = 4 * IntPtr.Size; // the head of an array

        public static Il2CppReferenceArray<T> Of<T>(params T[] things) where T : Il2CppObjectBase
        {
            var made = new Il2CppReferenceArray<T>(things);
            IntPtr array = made.Pointer;
            for (int n = 0; n < things.Length; n++)
                if (things[n] != null) IL2CPP.il2cpp_gc_wbarrier_set_field(array, array + First + n * IntPtr.Size, things[n].Pointer);
            GC.KeepAlive(things);
            return made;
        }
    }
}
