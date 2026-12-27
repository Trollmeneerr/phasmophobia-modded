using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2Cpp;
using Il2CppInterop.Common;
using HuntLogic = Il2Cpp.ObjectPublicGhNaPhGaLeSoObPlLiPlUnique;

namespace CustomGhosts
{
    /// <summary>
    /// Finds the steps of the game's hunt that the added ghosts change. The game hides their names behind numbers
    /// (Method_Private_Void_11) that move with every update, so the same name can be another step next time. So they are
    /// found by their parameters and by what their code does (HuntScan). Every step also has copies, some of them never
    /// used; all copies are taken, as hooking an unused one does nothing.
    ///
    /// A step that isn't found is left alone, and only the abilities that need it are off (see Core.PatchAll).
    /// </summary>
    internal static class HuntCode
    {
        public static readonly List<MethodBase> Speed = new(), Sight = new(), Kill = new(), Voice = new(), Electronics = new();

        /// <summary>Whether the kill distances and the list of killed players are still where this mod reads them.</summary>
        public static bool KillReachKnown { get; private set; }
        public static bool KilledListKnown { get; private set; }

        // The names in this version of the game, for when its code can't be read.
        private const string CheckedVersion = "0.21.1.0";
        private static readonly string[] SpeedNames = { "Method_Private_Void_11", "Method_Private_Void_30", "Method_Private_Void_37" };
        private const string VoiceName = "Method_Private_Boolean_Player_4", ElectronicsName = "Method_Private_Boolean_Player_5";

        /// <summary>Looks everything up. Before any hook of this mod, because a hooked step's code is somewhere else.</summary>
        public static void Find()
        {
            MethodInfo[] methods = typeof(HuntLogic).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(m => m.Name.StartsWith("Method_")).ToArray();

            // These are the only ones with such parameters.
            Sight.AddRange(methods.Where(m => Has(m, typeof(bool), typeof(Player), typeof(bool))));
            Kill.AddRange(methods.Where(m => Has(m, typeof(bool), typeof(Player), typeof(bool), typeof(float), typeof(float))));

            Dictionary<MethodBase, HuntScan.Function> code;
            long talking;
            try
            {
                code = ReadCode(methods);
                talking = Address(typeof(PlayerAudio).GetMethod(nameof(PlayerAudio.IsTalkingLoudly)));
            }
            catch (Exception ex)
            {
                Core.Warn($"Couldn't read the game's hunt code ({ex.Message}); going by the names of game version {CheckedVersion} instead.");
                code = new();
                talking = 0;
            }

            MethodInfo[] plain = methods.Where(m => Has(m, typeof(void)) && m.Name.StartsWith("Method_Private_")).ToArray();
            MethodInfo[] perPlayer = methods.Where(m => Has(m, typeof(bool), typeof(Player))).ToArray();
            Pick(Speed, plain, code, HuntScan.IsSpeedStep, SpeedNames);
            Pick(Voice, perPlayer, code, f => talking != 0 && HuntScan.Calls(f, talking), VoiceName);
            Pick(Electronics, perPlayer, code, HuntScan.IsElectronicsCheck, ElectronicsName);

            bool checkedVersion = UnityEngine.Application.version == CheckedVersion;
            KillReachKnown = checkedVersion || methods.Any(m => Has(m, typeof(bool), typeof(Player), typeof(float), typeof(float)) && code.TryGetValue(m, out var f) && HuntScan.UsesKillReach(f));
            KilledListKnown = checkedVersion || Sight.Any(m => code.TryGetValue(m, out var f) && HuntScan.UsesKilledList(f));

            Core.Log($"Hunt steps found: speed {Speed.Count}, sight {Sight.Count}, voices {Voice.Count}, electronics {Electronics.Count}, kills {Kill.Count}.");
        }

        private static bool Has(MethodInfo method, Type returns, params Type[] parameters) =>
            method.ReturnType == returns && method.GetParameters().Select(p => p.ParameterType).SequenceEqual(parameters);

        private static void Pick(List<MethodBase> into, MethodInfo[] from, Dictionary<MethodBase, HuntScan.Function> code, Func<HuntScan.Function, bool> isIt, params string[] names)
        {
            into.AddRange(from.Where(m => code.TryGetValue(m, out var f) && isIt(f)));
            // Nothing recognised (another mod may have hooked it first): the names, but only in the version they are from.
            if (into.Count == 0 && UnityEngine.Application.version == CheckedVersion) into.AddRange(from.Where(m => names.Contains(m.Name)));
        }

        private static Dictionary<MethodBase, HuntScan.Function> ReadCode(MethodInfo[] methods)
        {
            ProcessModule game = Process.GetCurrentProcess().Modules.Cast<ProcessModule>()
                .First(m => string.Equals(m.ModuleName, "GameAssembly.dll", StringComparison.OrdinalIgnoreCase));
            long from = game.BaseAddress.ToInt64(), to = from + game.ModuleMemorySize;

            // A step that another mod hooked has its address outside the game: it can't be recognised.
            // The constructor is only there to mark where the function before it ends.
            var all = methods.Cast<MethodBase>().Concat(typeof(HuntLogic).GetConstructors().Where(c => c.GetParameters().All(p => p.ParameterType != typeof(IntPtr))));
            var addresses = all.Select(m => (method: m, at: Address(m))).Where(x => x.at >= from && x.at < to).ToList();
            var functions = HuntScan.Cut(addresses.Select(x => x.at), (at, length) =>
            {
                var bytes = new byte[(int)Math.Min(length, to - at)];
                Marshal.Copy(new IntPtr(at), bytes, 0, bytes.Length);
                return bytes;
            });
            var code = new Dictionary<MethodBase, HuntScan.Function>();
            foreach (var (method, at) in addresses) code[method] = functions[at];
            return code;
        }

        /// <summary>Where a function of the game starts in memory; 0 when unknown.</summary>
        private static long Address(MethodBase method)
        {
            object info = method == null ? null : Il2CppInteropUtils.GetIl2CppMethodInfoPointerFieldForGeneratedMethod(method)?.GetValue(null);
            return info is IntPtr pointer && pointer != IntPtr.Zero ? Marshal.ReadIntPtr(pointer).ToInt64() : 0;
        }
    }
}
