using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MapMaker.Game
{
    /// <summary>
    /// Measures whether the game gets slower while the mouse moves fast, in the editor, in a custom map and in the game's own maps,
    /// and where the time goes, for the log. Fast is a speed: in a slow picture the mouse also gets further. It is compared with the
    /// calm pictures shortly after, so in the same place and with the same things to draw.
    /// </summary>
    internal static class Smooth
    {
        /// <summary>What this mod does in a picture. Editor, House and Outline are parts of Other.</summary>
        public enum Part { Other, Editor, House, Outline, Late, Paint }

        private const float Fast = 1500f, Slow = 0.025f, Every = 30f, Near = 1.5f; // pixels per second, seconds, seconds, seconds
        private const int Most = 20, MostHitches = 25;
        private static readonly int Parts = Enum.GetValues<Part>().Length;

        private sealed class Sum
        {
            public int Frames, Slow, Cleanings, GameCleanings;
            public float Time, Worst;
            public double Scripts, Draw;
            public readonly double[] Own = new double[Parts];
            public void Clear() { (Frames, Slow, Cleanings, GameCleanings, Time, Worst, Scripts, Draw) = (0, 0, 0, 0, 0f, 0f, 0d, 0d); Array.Clear(Own, 0, Own.Length); }
            public override string ToString() => Frames == 0 ? "not seen"
                : $"{Frames} pictures of {Time / Frames * 1000f:0.0} ms (worst {Worst * 1000f:0}, {Slow} over 25): scripts {Scripts / Frames:0.0}, drawing {Draw / Frames:0.0}, the rest {Time / Frames * 1000f - (Scripts + Draw) / Frames:0.0}; {GameCleanings}+{Cleanings} memory cleanings; this mod {(Own[0] + Own[4] + Own[5]) / Frames:0.00} ({PartsOf(Own, Frames)})";
        }

        private static string PartsOf(double[] own, int frames)
        {
            var text = new StringBuilder();
            for (int n = 0; n < Parts; n++) if (own[n] / frames > 0.01) text.Append(text.Length == 0 ? "" : ", ").Append(((Part)n).ToString().ToLowerInvariant()).Append(' ').Append((own[n] / frames).ToString("0.00"));
            return text.ToString();
        }

        public readonly struct Timer : IDisposable
        {
            private readonly Part _part;
            private readonly long _from;
            public Timer(Part part) => (_part, _from) = (part, Stopwatch.GetTimestamp());
            public void Dispose() => Now[(int)_part] += Since(_from);
        }

        private static double Since(long from) => (Stopwatch.GetTimestamp() - from) * 1000d / Stopwatch.Frequency;

        private static readonly double[] Now = new double[Parts];
        private static readonly Sum FastOnes = new(), Calm = new();
        private static readonly List<string> Hitches = new(), Freezes = new();
        private const float Freeze = 0.1f; // seconds
        private const int MostFreezes = 8;
        private static float _freezesFrom;
        private static string _where;
        private static float _since, _fastAt = -100f;
        private static int _reports, _cleanings, _gameCleanings, _hitches;
        // The moments in a picture: the first script, after the scripts, and when the interface was drawn.
        private static long _first, _scriptsDone, _drawn;
        public static bool Off;

        public static Timer Measure(Part part) => new(part);
        public static void ScriptsDone() => _scriptsDone = Stopwatch.GetTimestamp();
        public static void Drawn() => _drawn = Stopwatch.GetTimestamp();

        /// <summary>First thing in a picture: everything that is known now is about the one before.</summary>
        /// <param name="where">Null: nothing to measure here.</param>
        public static void Update(string where)
        {
            if (Off) return;
            long first = _first;
            _first = Stopwatch.GetTimestamp();
            if (where != _where) { Start(where); return; }
            if (where == "editor") Stopped(first);
            if (where == null || World.Packs.Busy || _reports >= Most) { Array.Clear(Now, 0, Now.Length); return; }
            float took = Mathf.Max(0.0005f, Time.unscaledDeltaTime), time = Time.realtimeSinceStartup;
            int cleanings = GC.CollectionCount(0), gameCleanings = Il2CppSystem.GC.CollectionCount(0);
            int cleaned = cleanings - _cleanings, gameCleaned = gameCleanings - _gameCleanings;
            (_cleanings, _gameCleanings) = (cleanings, gameCleanings);
            // What the mouse did while that picture was made comes in with this one.
            bool fast = Mouse.current is { } mouse && mouse.delta.ReadValue().magnitude / took > Fast;
            if (fast) _fastAt = time;
            if (fast || time - _fastAt < Near)
            {
                Sum sum = fast ? FastOnes : Calm;
                double scripts = _scriptsDone > first ? (_scriptsDone - first) * 1000d / Stopwatch.Frequency : 0d, draw = _drawn > _scriptsDone && _scriptsDone > first ? (_drawn - _scriptsDone) * 1000d / Stopwatch.Frequency : 0d;
                sum.Frames++;
                sum.Time += took;
                sum.Worst = Mathf.Max(sum.Worst, took);
                sum.Scripts += scripts;
                sum.Draw += draw;
                if (took > Slow)
                {
                    sum.Slow++;
                    if (fast && _hitches < MostHitches && Hitches.Count < 5)
                    {
                        _hitches++;
                        Hitches.Add($"{took * 1000f:0} ms (scripts {scripts:0}, drawing {draw:0}{(gameCleaned > 0 ? ", the game cleaned its memory" : "")}{(cleaned > 0 ? ", the mods' memory was cleaned" : "")}; this mod {Now[0] + Now[4] + Now[5]:0.0})");
                    }
                }
                sum.Cleanings += cleaned;
                sum.GameCleanings += gameCleaned;
                for (int n = 0; n < Parts; n++) sum.Own[n] += Now[n];
            }
            Array.Clear(Now, 0, Now.Length);
            if (time < _since + Every || FastOnes.Frames < 60) return;
            Core.Log($"CHECK      fast mouse in the {where}: {FastOnes}. Just after it: {Calm}");
            if (Hitches.Count > 0) Core.Log("CHECK      slow pictures with a fast mouse: " + string.Join("; ", Hitches));
            _reports++;
            Clear(time);
        }

        /// <summary>Pictures that stood still, also while a map is loaded or cleaned up, and what was going on.</summary>
        private static void Stopped(long first)
        {
            float took = Time.unscaledDeltaTime, time = Time.realtimeSinceStartup;
            if (took > Freeze && Freezes.Count < MostFreezes)
            {
                if (Freezes.Count == 0) _freezesFrom = time;
                double scripts = _scriptsDone > first ? (_scriptsDone - first) * 1000d / Stopwatch.Frequency : 0d;
                Freezes.Add($"{DateTime.Now:HH:mm:ss} {took * 1000f:0} ms (other maps: {World.Packs.Doing}; scripts {scripts:0}; this mod {PartsOf(Now, 1)})");
            }
            if (Freezes.Count == 0 || time < _freezesFrom + Every) return;
            Core.Log("CHECK      pictures that stood still: " + string.Join("; ", Freezes));
            Freezes.Clear();
        }

        private static void Clear(float time)
        {
            _since = time;
            FastOnes.Clear();
            Calm.Clear();
            Hitches.Clear();
        }

        private static void Start(string where)
        {
            (_where, _reports, _hitches, _fastAt) = (where, 0, 0, -100f);
            Clear(Time.realtimeSinceStartup);
            Array.Clear(Now, 0, Now.Length);
            (_cleanings, _gameCleanings) = (GC.CollectionCount(0), Il2CppSystem.GC.CollectionCount(0));
        }
    }
}
