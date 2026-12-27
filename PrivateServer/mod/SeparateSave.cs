using System.IO;
using HarmonyLib;
using MelonLoader.Utils;
using UnityEngine;

namespace PrivateServer
{
    /// <summary>
    /// Gives modded mode its own save folder, so nothing from here reaches the normal game or Steam Cloud.
    /// It starts as a copy of the normal save.
    /// </summary>
    [HarmonyPatch(typeof(Application), nameof(Application.persistentDataPath), MethodType.Getter)]
    internal static class SeparateSave
    {
        private static string _folder;

        /// <summary>Call before patching, while the game still reports its normal folder.</summary>
        public static void Prepare()
        {
            string normal = Application.persistentDataPath;
            string folder = Path.Combine(MelonEnvironment.GameRootDirectory, "ModdedSave");
            if (!Directory.Exists(folder))
            {
                // Copy to a temporary name first, so an interrupted copy is never mistaken for a save.
                string copy = folder + ".new";
                if (Directory.Exists(copy)) Directory.Delete(copy, true);
                Directory.CreateDirectory(copy);
                foreach (string file in Directory.GetFiles(normal))
                    if (!file.EndsWith(".log") && !file.EndsWith(".vdf")) File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
                Directory.Move(copy, folder);
            }
            _folder = folder.Replace('\\', '/');
        }

        private static void Postfix(ref string __result) => __result = _folder ?? __result;
    }
}
