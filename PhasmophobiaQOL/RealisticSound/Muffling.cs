using System;

namespace RealisticSound
{
    /// <summary>The sums: where the rays go, how much of a sound comes around the corner, and what that does to it. Without Unity, so they can be tested.</summary>
    internal static class Muffling
    {
        /// <summary>The directions never change. They are cast in groups that take turns, and each group alone looks all around.</summary>
        public const int Groups = 4, InGroup = Level + 2 * Slanting, Rays = Groups * InGroup;

        private const int Level = 10, Slanting = 5;
        private const float Steepness = 40f, Degree = MathF.PI / 180f;
        private const float Detour = 3f; // so many extra metres make a bounce count half
        private const float Doorway = 0.05f * Rays; // so much weight gives half of what an open room gives; it grows with the rays, so more of them make nothing louder
        private const float Most = 0.95f, ThroughWall = 0.12f, NextWall = 0.5f, ThroughDoor = 0.5f;
        private const float Quietest = 0.01f, OtherFloor = 0.5f, SmoothTime = 0.15f;
        private const float SameFloor = 1.8f, NextFloor = 2.8f; // metres up or down; the game already muffles what is on another floor
        private const float Opens = 0.2f, Closes = 0.35f; // seconds: a sound that comes out from behind something is noticed sooner
        private const float Unheard = 0.3f; // decibels
        private const float Squeeze = 36f; // decibels: the smaller, the less a wall takes away of the loudness. The dullness stays
        private const float DryFaster = 2.2f; // the direct sound goes down this much faster than the whole
        private const float DullPerDecibel = 150f;
        // The ghost's sounds stay clearer: never more decibels in between than this, more of the direct sound, and less dull.
        private const float GhostMost = 10f, GhostDryFaster = 1.5f, GhostDull = 80f;
        private const float StepMost = 8f, StepDryFaster = 1.3f, StepDull = 60f;
        private const float Silence = -10000f;
        private const float SameSide = 0.2f, OtherSide = 0.5f; // about 11 and 29 degrees
        private const float SameWithin = 5f, FullFrom = 10f, MostFarther = 1.3f; // metres

        /// <summary>Of each group, rays 0 to 9 are level, 10 to 14 slant up and 15 to 19 down. The groups fill each other's gaps.</summary>
        public static (float x, float y, float z) Direction(int ray, int group)
        {
            float part = (group * 2 % Groups + group / 2) / (float)Groups; // the first two groups are half a step apart: 0, 2, 1, 3
            bool level = ray < Level;
            float step = 360f / (level ? Level : Slanting), turn = ((level ? ray : (ray - Level) % Slanting) + part) * step * Degree;
            float steep = level ? 0f : (ray < Level + Slanting ? Steepness : -Steepness) * Degree, flat = MathF.Cos(steep);
            return (MathF.Sin(turn) * flat, MathF.Sin(steep), MathF.Cos(turn) * flat);
        }

        /// <summary>What one bounce point that sees the sound adds: 1 without a detour, less for each extra metre.</summary>
        public static float Weight(float toBounce, float bounceToSound, float straight)
        {
            float extra = toBounce + bounceToSound - straight;
            return float.IsFinite(extra) ? 1f / (1f + MathF.Max(0f, extra) / Detour) : 0f;
        }

        /// <summary>How clearly a sound is heard that isn't in sight, from 0 to 1.</summary>
        /// <param name="weights">Of all bounce points that see it.</param>
        public static float Clear(float weights, int walls, int doors)
        {
            var (around, through) = Ways(weights, walls, doors);
            return MathF.Min(Most, around + through);
        }

        /// <summary>The two ways of a sound that isn't in sight: around the corner, and what goes straight through adds to that.</summary>
        private static (float around, float through) Ways(float weights, int walls, int doors)
        {
            float around = float.IsFinite(weights) && weights > 0f ? Most * weights / (weights + Doorway) : 0f;
            float through = walls > 0 ? ThroughWall * MathF.Pow(NextWall, walls - 1) : 1f;
            if (doors > 0) through *= MathF.Pow(ThroughDoor, doors);
            return (around, through * (1f - around));
        }

        /// <summary>
        /// How much a ray says about where a sound comes from. The shortest ways say nearly all: those go through the doorway,
        /// and the others only bounce off the walls around the player.
        /// </summary>
        public static float Leads(float weight) => weight * weight * weight * weight;

        /// <summary>Which part of the sound comes from where the rays found it; the rest comes straight through the wall.</summary>
        public static float PartAround(float weights, int walls, int doors)
        {
            var (around, through) = Ways(weights, walls, doors);
            return around + through > 0f ? around / (around + through) : 0f;
        }

        /// <summary>
        /// How much this mod has to place a sound itself, from 0 to 1: only when the doorway is really on another side than the
        /// sound. "off" is the distance between both ways, each of length 1.
        /// </summary>
        public static float Turns(float off, float sight) => (1f - Gradual(sight)) * Gradual((off - SameSide) / (OtherSide - SameSide));

        /// <summary>
        /// How loud a sound is by its distance, from 0 to 1, as the engine works it out: "own" is the value of the sound's own
        /// curve, or below 0 without one.
        /// </summary>
        public static float ByDistance(float away, float near, float range, bool fades, float own)
        {
            if (own >= 0f) return MathF.Min(own, 1f);
            if (!(away > near)) return 1f;
            if (!fades) return Math.Clamp(near / MathF.Min(away, MathF.Max(range, near)), 0f, 1f);
            return range > near ? Math.Clamp(1f - (away - near) / (range - near), 0f, 1f) : 0f;
        }

        /// <summary>
        /// The engine lets a sound get softer with the distance only as far as it also places it itself ("blend"). When this mod
        /// places it, the filter has to do the rest: so many hundredths of a decibel, 0 or below.
        /// </summary>
        public static float Instead(float byDistance, float theirBlend, float blend)
        {
            float wanted = 1f + (byDistance - 1f) * theirBlend, has = 1f + (byDistance - 1f) * blend;
            if (!float.IsFinite(wanted) || !float.IsFinite(has) || wanted >= has) return 0f;
            return wanted <= 0.00001f ? Silence : MathF.Max(2000f * MathF.Log10(wanted / has), Silence);
        }

        /// <summary>How clearly a sound is heard as decibels, 0 or below. Everything fades in these: equal steps sound equally big.</summary>
        public static float InDecibels(float clear) => float.IsNaN(clear) ? 0f : 20f * MathF.Log10(Math.Clamp(clear, Quietest, 1f));

        /// <summary>How much a sound is on another floor, from 0 to 1. It goes gradually, or a sound would jump halfway up the stairs.</summary>
        public static float Floors(float height) => Gradual((MathF.Abs(height) - SameFloor) / (NextFloor - SameFloor));

        /// <summary>From 0 to 1 with a slow start and end.</summary>
        public static float Gradual(float part)
        {
            if (!(part > 0f)) return 0f;
            return part < 1f ? part * part * (3f - 2f * part) : 1f;
        }

        /// <summary>For Unity's AudioReverbFilter, in hundredths of a decibel: the direct sound, the reflection that takes its place, and the high tones of that.</summary>
        /// <param name="muffled">In decibels, 0 or below.</param>
        /// <param name="floors">From 0 to 1, see Floors.</param>
        /// <param name="kind">What makes the sound.</param>
        public static (float dry, float room, float roomHigh) Levels(float muffled, float strength, float floors, Kind kind = Kind.Other)
        {
            var (most, dryFaster, dull) = kind switch
            {
                Kind.Footstep => (StepMost, StepDryFaster, StepDull),
                Kind.Ghost => (GhostMost, GhostDryFaster, GhostDull),
                _ => (0f, DryFaster, DullPerDecibel)
            };
            float all = Muffled(most > 0f ? Clearer(muffled, most) : muffled, strength, floors);
            if (all >= 0f) return (0f, Silence, 0f);
            float dry = all * dryFaster, loud = Loudness(all);
            // Together they are as loud as asked for: the reflection gets what the direct sound leaves.
            float rest = MathF.Pow(10f, loud / 10f) - MathF.Pow(10f, dry / 10f);
            float room = rest > 0f ? 1000f * MathF.Log10(rest) : Silence;
            return (Math.Clamp(dry * 100f, Silence, 0f), Math.Clamp(room, Silence, 0f), Math.Clamp(all * dull, Silence, 0f));
        }

        /// <summary>
        /// Less in between, up to "most" decibels for the most that there can be. It bends gradually, so that each wall more still
        /// sounds a little farther away.
        /// </summary>
        private static float Clearer(float muffled, float most)
        {
            float least = InDecibels(0f), now = Math.Clamp(muffled, least, 0f);
            return now / (1f - now * (1f / most + 1f / least));
        }

        /// <summary>The same as loudness only, in decibels, for when the filter can't be used.</summary>
        public static float Volume(float muffled, float strength, float floors) => Loudness(Muffled(muffled, strength, floors));

        /// <summary>The loudness goes down less than the clearness, so walking through the house doesn't turn sounds up and down so much.</summary>
        private static float Loudness(float all) => all / (1f - all / Squeeze);

        /// <summary>
        /// How many times as far a sound carries: 1 close by, so nothing there gets louder, and more for what is farther away in
        /// the house. It fades in between, so that walking away from a sound always makes it softer.
        /// </summary>
        public static float Farther(float away) => float.IsFinite(away) ? 1f + (MostFarther - 1f) * Math.Clamp((away - SameWithin) / (FullFrom - SameWithin), 0f, 1f) : 1f;

        /// <summary>A step on the way to the target, as big as the time that has passed.</summary>
        public static float Toward(float now, float target, float seconds)
        {
            if (!float.IsFinite(target)) return now;
            if (!float.IsFinite(now)) return target;
            return seconds > 0f ? now + (target - now) * (1f - MathF.Exp(-seconds / SmoothTime)) : now;
        }

        /// <summary>
        /// One frame of a fade without corners: it speeds up and slows down (a critically damped spring, worked out exactly, so the
        /// frame rate doesn't matter). A new target on the way only bends it.
        /// </summary>
        public static void Fade(ref float now, ref float speed, float target, float seconds)
        {
            if (!float.IsFinite(target)) return;
            if (!float.IsFinite(now) || !float.IsFinite(speed)) (now, speed) = (target, 0f);
            if (!(seconds > 0f)) return;
            float pull = 2f / (target > now ? Opens : Closes), off = now - target, step = (speed + pull * off) * seconds, left = MathF.Exp(-pull * seconds);
            speed = (speed - pull * step) * left;
            now = target + (off + step) * left;
            if (now > 0f) (now, speed) = (0f, 0f);
            if (MathF.Abs(now - target) < 0.02f && MathF.Abs(speed) < 0.1f) (now, speed) = (target, 0f);
        }

        /// <summary>The new target, or the old one when nobody would hear the difference.</summary>
        public static float Settle(float old, float target) => target < 0f && MathF.Abs(target - old) < Unheard ? old : target;

        private static float Muffled(float muffled, float strength, float floors)
        {
            if (float.IsNaN(muffled) || float.IsNaN(strength) || float.IsNaN(floors)) return 0f;
            return Math.Clamp(muffled, 20f * MathF.Log10(Quietest), 0f) * Math.Clamp(strength, 0f, 1f) * (1f + (OtherFloor - 1f) * Math.Clamp(floors, 0f, 1f));
        }
    }

    /// <summary>
    /// What each group of rays last found out about one sound. All groups together give the answer, so it stays the same while
    /// nothing moves, and it changes a quarter at a time when something does.
    /// </summary>
    internal sealed class Paths
    {
        private const float Same = 0.02f; // of a ray
        private readonly (float weights, float leads, float x, float y, float z)[] _found = new (float, float, float, float, float)[Muffling.Groups];
        private int _next;

        /// <summary>How many groups have looked.</summary>
        public int Known { get; private set; }

        public void Forget() => (Known, _next) = (0, 0);

        /// <summary>The group whose turn it is.</summary>
        public int Next => _next;

        /// <summary>What that group found: the sums of its rays that see the sound.</summary>
        /// <returns>Whether it is something else than the last time.</returns>
        public bool Add(float weights, float leads, float x, float y, float z)
        {
            bool other = Known <= _next || MathF.Abs(_found[_next].weights - weights) > Same;
            _found[_next] = (weights, leads, x, y, z);
            Known = Math.Max(Known, _next + 1);
            _next = (_next + 1) % Muffling.Groups;
            return other;
        }

        /// <summary>As if all rays had looked, also when some groups haven't yet.</summary>
        public (float weights, float leads, float x, float y, float z) All
        {
            get
            {
                var all = (weights: 0f, leads: 0f, x: 0f, y: 0f, z: 0f);
                for (int n = 0; n < Known; n++)
                {
                    var one = _found[n];
                    all = (all.weights + one.weights, all.leads + one.leads, all.x + one.x, all.y + one.y, all.z + one.z);
                }
                if (Known > 0) all.weights *= (float)Muffling.Groups / Known;
                return all;
            }
        }
    }
}
