using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using MelonLoader;
using MelonLoader.Utils;

[assembly: MelonInfo(typeof(PhasmophobiaQOL.Core), "Phasmophobia QOL", "1.4.1-beta", "TheFridge")]
[assembly: MelonGame("Kinetic Games", "Phasmophobia")]
// Each part is patched on its own below, so a game update that breaks one part leaves the others working.
[assembly: HarmonyDontPatchAll]

namespace PhasmophobiaQOL
{
    /// <summary>
    /// Six small mods in one file, each with its own switch: Ghost Book Order, NavMesh Fixer, Prestige Button Hider,
    /// Realistic Sound, Faster Cameras and Smoother Frames. This only passes the game's events on. A problem in one part never stops the others.
    /// </summary>
    public sealed class Core : MelonMod
    {
        private QolPart[] _parts = Array.Empty<QolPart>();
        private readonly HashSet<(string Part, string Where)> _told = new();

        public override void OnInitializeMelon()
        {
            ModLog.Start(LoggerInstance);
            var parts = new List<QolPart>();
            foreach (QolPart part in new QolPart[] { new GhostBookOrderMod.Core(), new NavMeshFixer.Core(), new PrestigeButtonHider.Core(), new RealisticSound.Core(), new CameraScreens.Core(), new SmootherFrames.Core() })
            {
                // The old separate mod would do everything a second time.
                if (File.Exists(Path.Combine(MelonEnvironment.ModsDirectory, part.Id + ".dll")))
                {
                    ModLog.Error($"The old {part.Id}.dll is still in the Mods folder, so that one runs and not the newer one in Phasmophobia QOL. Remove it in the launcher, or delete the file.");
                    continue;
                }
                try
                {
                    Patch(part);
                    part.OnInitializeMelon();
                    parts.Add(part);
                }
                catch (Exception ex)
                {
                    ModLog.Error($"{part.Id} could not start, so it does nothing: {ex}");
                }
            }
            _parts = parts.ToArray();
        }

        private void Patch(QolPart part)
        {
            foreach (Type type in part.GetType().Assembly.GetTypes().Where(t => t.Namespace == part.GetType().Namespace && t.IsDefined(typeof(HarmonyPatch), false)))
            {
                try { HarmonyInstance.CreateClassProcessor(type).Patch(); }
                catch (Exception ex) { ModLog.Error($"{part.Id} can't follow part of the game ({type.Name}). A game update may have changed it: {ex}"); }
            }
        }

        public override void OnLateInitializeMelon()
        {
            foreach (QolPart part in _parts)
                try { part.OnLateInitializeMelon(); } catch (Exception ex) { Failed(part, "the late start", ex); }
        }

        public override void OnDeinitializeMelon()
        {
            foreach (QolPart part in _parts)
                try { part.OnDeinitializeMelon(); } catch (Exception ex) { Failed(part, "stopping", ex); }
        }

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            foreach (QolPart part in _parts)
                try { part.OnSceneWasLoaded(buildIndex, sceneName); } catch (Exception ex) { Failed(part, "loading a scene", ex); }
        }

        public override void OnSceneWasInitialized(int buildIndex, string sceneName)
        {
            foreach (QolPart part in _parts)
                try { part.OnSceneWasInitialized(buildIndex, sceneName); } catch (Exception ex) { Failed(part, "starting a scene", ex); }
        }

        public override void OnSceneWasUnloaded(int buildIndex, string sceneName)
        {
            foreach (QolPart part in _parts)
                try { part.OnSceneWasUnloaded(buildIndex, sceneName); } catch (Exception ex) { Failed(part, "leaving a scene", ex); }
        }

        public override void OnUpdate()
        {
            foreach (QolPart part in _parts)
                try { part.OnUpdate(); } catch (Exception ex) { Failed(part, "a frame", ex); }
        }

        public override void OnLateUpdate()
        {
            foreach (QolPart part in _parts)
                try { part.OnLateUpdate(); } catch (Exception ex) { Failed(part, "the end of a frame", ex); }
        }

        /// <summary>Once for each part and place, because it can happen every frame.</summary>
        private void Failed(QolPart part, string where, Exception ex)
        {
            if (_told.Add((part.Id, where))) ModLog.Error($"{part.Id} had a problem with {where}: {ex}");
        }
    }
}
