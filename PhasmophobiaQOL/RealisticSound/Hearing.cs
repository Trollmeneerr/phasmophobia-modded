using UnityEngine;

namespace RealisticSound
{
    /// <summary>
    /// Finds out with rays how a sound reaches the player. 80 rays from the ears, 20 at a time, find places on the walls around;
    /// all sounds share those. A sound that can't be heard straight but can "see" some of them comes around a corner or through a
    /// doorway. The directions are always the same and each sound remembers what all 80 found, so nothing changes by itself.
    /// All rays count for a fixed number per frame.
    /// </summary>
    internal static class Hearing
    {
        // The game's layers: floors and ceilings, walls with their windows, and doors. Furniture and invisible walls let sound through.
        private const int Walls = 1 << 12 | 1 << 13, Doors = 1 << 14;
        private const float Reach = 15f, Every = 0.1f, AtRest = 0.4f; // at rest only doors can change something
        private const float Moved = 0.1f;
        private const float OffTheWall = 0.05f; // or the way on from a bounce place starts inside the wall
        private const float BeforeTheSound = 0.3f; // a sound often lies in what makes it: a door, or the floor under a thing
        private const float ThroughAWall = 0.3f; // both halves of one wall count once
        private const int MostWalls = 3, RaysPerFrame = 32, MostDebt = 64, MuchDebt = 512;
        private const int Points = 6; // around the head, for a sound that is half behind something
        private const float HeadRoom = 0.35f;

        private static readonly Vector3[] Places = new Vector3[Muffling.Rays];
        private static readonly float[] Away = new float[Muffling.Rays]; // from the ears; 0: nothing there yet
        private static readonly Vector3[] CastFrom = new Vector3[Muffling.Groups];
        private static readonly Vector3[] Ways = new Vector3[Muffling.Rays]; // worked out once
        private static readonly Vector3[] Around = new Vector3[Points], Beside = new Vector3[Points]; // the ways, and the points as they are now
        private static Vector3 _ears;
        private static int _group, _left;
        private static float _nextGroup;

        static Hearing()
        {
            for (int n = 0; n < Muffling.Rays; n++)
            {
                var (x, y, z) = Muffling.Direction(n % Muffling.InGroup, n / Muffling.InGroup);
                Ways[n] = new Vector3(x, y, z);
            }
            for (int n = 0; n < Points; n++)
            {
                float turn = n * 2f * System.MathF.PI / Points;
                Around[n] = new Vector3(System.MathF.Sin(turn), 0f, System.MathF.Cos(turn));
            }
        }

        /// <summary>Rays of this frame that are left. Below 0 when a new sound couldn't wait.</summary>
        public static bool HasRays => _left > 0;
        /// <summary>For the log.</summary>
        public static int Cast { get; private set; }

        public static void Reset()
        {
            System.Array.Clear(Away, 0, Away.Length);
            (_group, _nextGroup, _left, Cast) = (0, 0f, 0, 0);
        }

        /// <summary>Every frame, first: casts the next group of rays around the player when it is time.</summary>
        public static void Listen(Vector3 ears, float now)
        {
            _ears = ears;
            // What was too much in one frame is taken off the next ones.
            _left = System.Math.Min(_left + RaysPerFrame, RaysPerFrame);
            if (now < _nextGroup || !HasRays) return;
            CastGroup(_group);
            CastBeside();
            _group = (_group + 1) % Muffling.Groups;
            _nextGroup = now + ((ears - CastFrom[_group]).sqrMagnitude > Moved * Moved ? Every : AtRest);
        }

        /// <summary>All rays at once: when there are none yet.</summary>
        public static void ListenNow(Vector3 ears)
        {
            _ears = ears;
            for (int n = 0; n < Muffling.Groups; n++) CastGroup(n);
            CastBeside();
        }

        private static void CastGroup(int group)
        {
            CastFrom[group] = _ears;
            for (int n = group * Muffling.InGroup, end = n + Muffling.InGroup; n < end; n++)
            {
                Count();
                // Without a wall it is open there, and a sound outside can still come that way.
                float far = Physics.Raycast(_ears, Ways[n], out RaycastHit hit, Reach, Walls | Doors, QueryTriggerInteraction.Ignore) ? Mathf.Max(hit.distance - OffTheWall, 0.01f) : Reach;
                Places[n] = _ears + Ways[n] * far;
                Away[n] = far;
            }
        }

        /// <summary>Points beside the head, but never through a wall.</summary>
        private static void CastBeside()
        {
            for (int n = 0; n < Points; n++)
            {
                Count();
                Beside[n] = Around[n] * (Physics.Raycast(_ears, Around[n], out RaycastHit hit, HeadRoom, Walls | Doors, QueryTriggerInteraction.Ignore) ? Mathf.Max(hit.distance - OffTheWall, 0f) : HeadRoom);
            }
        }

        private static bool Sees(Vector3 point, Vector3 sound)
        {
            Vector3 way = sound - point;
            float far = way.magnitude;
            if (far <= BeforeTheSound) return true;
            Count();
            return !Physics.Raycast(point, way / far, far - BeforeTheSound, Walls | Doors, QueryTriggerInteraction.Ignore);
        }

        /// <summary>Which part of the head has the sound in sight, from 0 to 1, so that it fades when it goes behind something.</summary>
        private static float InSight(Vector3 sound, Vector3 way)
        {
            // The points most to the left and right first. When those and the middle agree, so do the others.
            int side = 0;
            float most = -1f;
            for (int n = 0; n < Points / 2; n++)
            {
                float off = System.Math.Abs(Around[n].x * way.z - Around[n].z * way.x);
                if (off > most) (most, side) = (off, n);
            }
            int other = side + Points / 2;
            int seen = (Sees(_ears, sound) ? 1 : 0) + (Sees(_ears + Beside[side], sound) ? 1 : 0) + (Sees(_ears + Beside[other], sound) ? 1 : 0);
            if (seen is 0 or 3) return seen / 3f;
            for (int n = 0; n < Points; n++) if (n != side && n != other && Sees(_ears + Beside[n], sound)) seen++;
            return seen / (Points + 1f);
        }

        /// <summary>How clearly a sound is heard here: 1 is straight, near 0 is only through walls.</summary>
        /// <param name="paths">Of this sound: what the rays found before.</param>
        /// <param name="from">The way it comes from: through a doorway when the rays go there. Shorter than 1 when it comes from all around.</param>
        /// <param name="sight">Which part of the head has it in sight, from 0 to 1.</param>
        /// <param name="changed">Something is different from the last time.</param>
        public static float ClearnessOf(Vector3 sound, Paths paths, out Vector3 from, out float sight, out bool changed)
        {
            Vector3 way = sound - _ears;
            float straight = way.magnitude;
            (from, sight, changed) = (Vector3.zero, 1f, false);
            if (straight <= BeforeTheSound) return 1f;
            way /= straight;
            from = way;
            sight = InSight(sound, way);
            if (sight >= 1f) return 1f;

            float until = straight - BeforeTheSound;
            int walls = 0;
            for (float start = 0f; walls < MostWalls && start < until; walls++)
            {
                Count();
                if (!Physics.Raycast(_ears + way * start, way, out RaycastHit hit, until - start, Walls, QueryTriggerInteraction.Ignore)) break;
                start += hit.distance + ThroughAWall;
            }
            Count();
            int doors = Physics.Raycast(_ears, way, until, Doors, QueryTriggerInteraction.Ignore) ? 1 : 0;

            // One group each time. A new sound gets all of them when there is room, and otherwise two for a good first answer; only when very many start at once is it one.
            do changed |= Look(sound, paths, straight);
            while (paths.Known < (_left > -MostDebt ? Muffling.Groups : _left > -MuchDebt ? 2 : 1));

            var (weights, leads, x, y, z) = paths.All;
            if (leads > 0f) from = Vector3.Lerp(way, new Vector3(x, y, z) / leads, Muffling.PartAround(weights, walls, doors));
            float around = Muffling.Clear(weights, walls, doors);
            return around + (1f - around) * sight;
        }

        private static bool Look(Vector3 sound, Paths paths, float straight)
        {
            float weights = 0f, leads = 0f;
            Vector3 around = Vector3.zero;
            for (int n = paths.Next * Muffling.InGroup, end = n + Muffling.InGroup; n < end; n++)
            {
                if (Away[n] <= 0f || !Sees(Places[n], sound)) continue;
                float weight = Muffling.Weight(Away[n], (sound - Places[n]).magnitude, straight), lead = Muffling.Leads(weight);
                weights += weight;
                leads += lead;
                around += Ways[n] * lead;
            }
            return paths.Add(weights, leads, around.x, around.y, around.z);
        }

        private static void Count()
        {
            _left--;
            Cast++;
        }
    }
}
