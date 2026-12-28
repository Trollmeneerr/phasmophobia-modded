using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using HarmonyLib;
using Il2Cpp;
using UnityEngine;
using UnityEngine.AzureSky;
using Object = UnityEngine.Object;

namespace RealisticSound
{
    /// <summary>
    /// The sounds of the level that have a place. The ones that play nearby get a filter while something is in between: it makes
    /// the direct sound softer and puts a short, dull reflection in its place. Their volume stays. Such a sound also comes from
    /// the side of the doorway its rays go through. Moving the source would move what the ghost hears too, so this mod takes the
    /// left and right over from the engine, and with that how it gets softer with the distance.
    /// </summary>
    internal static class Sounds
    {
        private const int MostAtOnce = 40, // a hunt makes all lights flicker, and one that is left out would be loud through the walls
            Closely = 16, // of the first ones
            SeenPerFrame = 40, NoiseLayer = 16;
        private const float SearchEvery = 5f, ListenerEvery = 1f, JudgeEvery = 0.2f, AtRest = 0.4f, SortEvery = 0.5f, FarSlower = 2f;
        private const float Moved = 0.1f, Elsewhere = 1.5f, Remembers = 2f; // metres, metres, seconds
        private const float JustStarted = 0.5f; // seconds
        private const float Silent = 0.001f;
        private const float Free = -0.05f; // decibels
        private const float Step = 10f; // in hundredths of a decibel: smaller changes aren't heard
        private const float PanStep = 0.01f, TurnsSlower = 0.6f; // a sound shouldn't tremble or jump to another side

        /// <summary>One sound source, with its filter from the first time that something was in between.</summary>
        private sealed class Sound
        {
            public AudioSource Source;
            public Transform At;
            public AudioReverbFilter Filter;
            public bool Stays; // not muffled, whatever is in between
            public Kind Kind;
            public IntPtr Root; // of the object that it was part of when its kind was looked up
            public bool Heard; // close enough, and not silent
            public bool First => Kind != Kind.Other && Heard; // of the ghost: goes before all others
            public bool Theirs; // the filter was there already, for an effect of the game or another mod
            public float TheirDry, TheirRoom, TheirHigh;
            public bool Followed, On;
            public bool Fades; // to silence at its range; the other kind of the engine has no end
            public float TheirRange, Range; // of the game, and what this mod made of it; 0: nothing yet
            public float Now, Speed, Target, Next, Away, Dry, Room, High; // the first three in decibels, 0 or below: how much is in between
            public readonly Paths Paths = new();
            public Vector3 JudgedAt, EarsThen;
            public float JudgedWhen = float.NegativeInfinity;
            public float Sight = 1f;
            public int Rank; // 0 is the first: the ghost's, and then the nearest
            public int Busy; // so many times more it is judged quickly, until all groups of rays have seen the change
            public bool Learned, Placeable, Placed; // looked at once; it can come from another side; it does now
            public AnimationCurve Curve; // its own, of how it gets softer; null: one of the engine's
            public float TheirBlend, TheirPan, Blend, Pan, Near, Far;
            public float Turned, TurnTarget; // how much of the placing is done by this mod, from 0 to 1
            public Vector3 From, FromTarget;
        }

        private static readonly Dictionary<IntPtr, Sound> Known = new(); // keeps them all, or another source could get the address of a lost one
        private static readonly List<Sound> All = new();
        private static readonly List<Sound> Followed = new(MostAtOnce);
        private static readonly List<AudioSource> Started = new();
        private static AudioListener _listener;
        private static Transform _ears, _body;
        private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<AudioSource> _found;
        private static int _read, _look, _judge;
        private static float _nextSearch, _nextListener, _nextSort;
        private static readonly Comparison<Sound> InOrder = (a, b) => Slots.Compare(a.First, a.Away, b.First, b.Away);
        private static bool _ready;

        public static float Strength { get; set; } = 0.75f;
        /// <summary>Muffled sounds come from the side of the doorway.</summary>
        public static bool Sides { get; set; } = true;

        /// <summary>For the log only: it makes new text.</summary>
        public static string Status
        {
            get
            {
                var text = new StringBuilder($"{All.Count} sounds known, {Hearing.Cast} rays since the level began. {Followed.Count} followed. Now playing nearby:");
                foreach (Sound sound in Followed) if (sound.Source != null) text.Append($" {sound.Source.name}{(sound.Kind == Kind.Other ? "" : sound.Kind == Kind.Footstep ? " (ghost step)" : " (ghost)")} {sound.Away:0.0} m {sound.Now:0.0} dB{(sound.Placed ? $" side {sound.Pan:0.0}" : "")}{(sound.Source.isVirtual ? " NO VOICE" : "")};");
                return text.ToString();
            }
        }

        public static void Reset()
        {
            PutBack();
            Known.Clear();
            All.Clear();
            Started.Clear();
            (_listener, _ears, _body, _found, _read, _look, _nextSearch, _nextListener, _ready) = (null, null, null, null, 0, 0, 0f, 0f, false);
            Hearing.Reset();
        }

        /// <summary>Everything sounds as in the normal game again, at once.</summary>
        public static void PutBack()
        {
            foreach (Sound sound in All)
            {
                Release(sound);
                (sound.Now, sound.Speed, sound.Target, sound.Turned, sound.TurnTarget, sound.JudgedWhen) = (0f, 0f, 0f, 0f, 0f, float.NegativeInfinity);
                if (sound.Range != sound.TheirRange && sound.Source != null && sound.Source.maxDistance == sound.Range) sound.Source.maxDistance = sound.TheirRange;
                sound.Range = sound.TheirRange = 0f;
            }
            Followed.Clear();
            Started.Clear();
            _ready = false; // the places around the player are old by the time it goes on again
        }

        /// <summary>Every frame.</summary>
        public static void Update()
        {
            float now = Time.unscaledTime;
            if (!FindEars(now)) { Started.Clear(); return; }
            Vector3 ears = _ears.position;
            Hearing.Listen(ears, now);
            if (!_ready) Hearing.ListenNow(ears);
            _ready = true;

            Search(now);
            // What starts now is judged at once, or a door that slams behind a wall would start loud.
            foreach (AudioSource source in Started) if (source != null) Follow(Get(source), ears, true);
            Started.Clear();
            for (int n = Math.Min(SeenPerFrame, All.Count); n > 0; n--)
            {
                if (_look >= All.Count) _look = 0;
                Sound sound = All[_look];
                if (sound.Source == null) { Forget(_look); continue; }
                _look++;
                if (sound.Followed) continue;
                if (sound.On && !sound.Source.isPlaying) Release(sound); // it lost its place while it played
                Follow(sound, ears);
            }

            for (int n = Followed.Count - 1; n >= 0; n--)
            {
                Sound sound = Followed[n];
                if (sound.Source != null && sound.Source.isPlaying) continue;
                if (sound.Source != null) Release(sound);
                sound.Followed = false;
                Followed.RemoveAt(n);
            }
            if (now >= _nextSort)
            {
                _nextSort = now + SortEvery;
                Followed.Sort(InOrder);
                for (int n = 0; n < Followed.Count; n++) Followed[n].Rank = n;
            }
            // The one that couldn't be judged for lack of rays is the first of the next frame.
            for (int n = Followed.Count; n > 0; n--)
            {
                if (_judge >= Followed.Count) _judge = 0;
                Sound sound = Followed[_judge];
                if (now >= sound.Next)
                {
                    if (!Hearing.HasRays) break;
                    Judge(sound, ears, now);
                }
                _judge++;
            }

            float passed = Time.unscaledDeltaTime, turn = passed * TurnsSlower;
            Vector3 right = _ears.right;
            foreach (Sound sound in Followed)
            {
                // A sound that is placed here has to follow the player's head, and one on the stairs changes with the height, so every frame.
                if (sound.Now == sound.Target && sound.Turned == sound.TurnTarget && !sound.Placed && !sound.On) continue;
                Muffling.Fade(ref sound.Now, ref sound.Speed, sound.Target, passed);
                sound.Turned = Muffling.Toward(sound.Turned, sound.TurnTarget, passed);
                if (Math.Abs(sound.Turned - sound.TurnTarget) < 0.01f) sound.Turned = sound.TurnTarget;
                sound.From = new Vector3(Muffling.Toward(sound.From.x, sound.FromTarget.x, turn), Muffling.Toward(sound.From.y, sound.FromTarget.y, turn), Muffling.Toward(sound.From.z, sound.FromTarget.z, turn));
                Apply(sound, ears, right);
            }
        }

        /// <summary>By the hook below.</summary>
        public static void Starts(AudioSource source)
        {
            if (_ready && source != null && Started.Count < MostAtOnce) Started.Add(source);
        }

        private static bool FindEars(float now)
        {
            if (LevelController.field_Public_Static_LevelController_0 == null) return false;
            if (_listener != null && _listener.isActiveAndEnabled) return true;
            if (now < _nextListener) return false;
            _nextListener = now + ListenerEvery;
            _listener = Object.FindObjectOfType<AudioListener>();
            _ears = _listener == null ? null : _listener.transform;
            _body = _ears == null ? null : _ears.root;
            return _ears != null;
        }

        /// <summary>A level has a thousand sources. They are looked up once in a while and then read a few per frame.</summary>
        private static void Search(float now)
        {
            if (_found == null)
            {
                if (now < _nextSearch) return;
                _nextSearch = now + SearchEvery;
                _found = Object.FindObjectsOfType<AudioSource>();
                _read = 0;
            }
            int until = Math.Min(_read + SeenPerFrame, _found.Length);
            for (; _read < until; _read++)
                // Only the address, as reading the source itself makes a new object each time.
                if (!Known.ContainsKey(Marshal.ReadIntPtr(_found.Pointer + (4 + _read) * IntPtr.Size)) && _found[_read] is { } source && source != null) Get(source);
            if (_read >= _found.Length) _found = null;
        }

        private static Sound Get(AudioSource source)
        {
            if (Known.TryGetValue(source.Pointer, out Sound sound)) return sound;
            sound = new Sound { Source = source, At = source.transform, Stays = !HasPlace(source), Fades = source.rolloffMode != AudioRolloffMode.Logarithmic };
            if (!sound.Stays)
            {
                FindKind(sound);
                All.Add(sound);
            }
            Known[source.Pointer] = sound;
            return sound;
        }

        /// <summary>Once, and again only when the game has moved the source to another object.</summary>
        private static void FindKind(Sound sound)
        {
            IntPtr root = sound.At.root.Pointer;
            if (root == sound.Root) return;
            sound.Root = root;
            // The game keeps objects ready that are switched off, so those count too. The steps of players have no Footstep.
            sound.Kind = sound.Source.GetComponentInParent<Footstep>(true) != null ? Kind.Footstep
                : sound.Source.GetComponentInParent<GhostAI>(true) != null || sound.Source.GetComponentInParent<GhostEventPlayer>(true) != null
                    || sound.Source.GetComponentInParent<GhostVocalization>(true) != null ? Kind.Ghost : Kind.Other;
        }

        /// <summary>Once, the first time that it is heard: can this mod choose from which side it comes?</summary>
        private static void Learn(Sound sound)
        {
            sound.Learned = true;
            AudioSource source = sound.Source;
            // The game copies the settings of this one to the voices of players, so it keeps its own.
            PlayerVoice voice = source.GetComponentInParent<PlayerVoice>();
            if (source.bypassEffects || voice != null && voice.templateSource != null && voice.templateSource.Pointer == source.Pointer) return;
            // A blend that grows with the distance would be lost.
            sound.Placeable = source.GetCustomCurve(AudioSourceCurveType.SpatialBlend) is { length: <= 1 };
            if (sound.Placeable && source.rolloffMode == AudioRolloffMode.Custom) sound.Curve = source.GetCustomCurve(AudioSourceCurveType.CustomRolloff);
        }

        /// <summary>Not the weather, the walkie-talkie, the menu, and what plays the same everywhere.</summary>
        private static bool HasPlace(AudioSource source)
        {
            Transform at = source.transform;
            // The game's noises can have a blend that grows with the distance; the number is that of close by.
            if (source.spatialBlend < 0.01f && source.gameObject.layer != NoiseLayer) return false;
            if (source.GetComponentInParent<WeatherObject>() != null || source.GetComponentInParent<AzureEffectsController>() != null || source.GetComponentInParent<AzureThunderEffect>() != null) return false;
            if (source.GetComponentInParent<WalkieTalkie>() != null) return false;
            for (Transform t = at; t != null; t = t.parent)
            {
                string name = t.name;
                if (name.Contains("Ambient Audio") || name.Contains("WalkieTalkie") || name.Contains("Rain") || name.Contains("3DToneSource") || name.Contains("FolliageSpot")) return false;
            }
            return true;
        }

        private static void Forget(int n)
        {
            Known.Remove(All[n].Source.Pointer);
            All[n] = All[^1];
            All.RemoveAt(All.Count - 1);
        }

        /// <summary>From now on, when it plays and can be heard from here. With too many at once the farthest one goes, but not the ghost's.</summary>
        /// <param name="starts">It starts just now.</param>
        private static void Follow(Sound sound, Vector3 ears, bool starts = false)
        {
            if (sound.Stays || !sound.Source.isPlaying) return;
            if (starts) FindKind(sound);
            float now = Time.unscaledTime;
            Vector3 at = sound.At.position;
            if (sound.Followed)
            {
                // The game uses a source again in another place: what was in between there says nothing here.
                if (!starts || (at - sound.JudgedAt).sqrMagnitude < Elsewhere * Elsewhere) return;
                Judge(sound, ears, now);
                (sound.Now, sound.Speed, sound.Turned, sound.From) = (sound.Target, 0f, sound.TurnTarget, sound.FromTarget);
                Apply(sound, ears, _ears.right);
                return;
            }
            float away = (at - ears).magnitude;
            if (away > Reach(sound, away) || sound.Source.volume < Silent) return;
            bool ghost = sound.Kind != Kind.Other;
            if (Followed.Count >= MostAtOnce)
            {
                int far = 0;
                for (int n = 1; n < Followed.Count; n++) if (InOrder(Followed[n], Followed[far]) > 0) far = n;
                if (!Slots.TakesPlace(ghost, away, Followed[far].First, Followed[far].Away))
                {
                    // It can't be followed, but it may not be loud through the walls either.
                    if (!starts && now - sound.JudgedWhen < Remembers) return;
                    sound.Rank = MostAtOnce;
                    Judge(sound, ears, now);
                    (sound.Now, sound.Speed) = (sound.Target, 0f);
                    Park(sound, ears);
                    return;
                }
                Park(Followed[far], ears);
                Followed.RemoveAt(far);
            }
            sound.Followed = true;
            sound.Rank = Slots.FirstRank(ghost, Followed.Count);
            if (ghost) _nextSort = 0f; // the others move up in this frame
            Followed.Add(sound);
            if (!sound.Learned) Learn(sound);
            // The next footstep, or a sound that got its place back, goes on where it was.
            bool goesOn = now - sound.JudgedWhen < Remembers && (at - sound.JudgedAt).sqrMagnitude < Elsewhere * Elsewhere;
            Judge(sound, ears, now);
            if (!goesOn && !sound.On)
            {
                // One that has been playing in the open fades; anything else starts as it should be.
                bool fades = !starts && sound.Source.time > JustStarted;
                (sound.Now, sound.Speed, sound.Turned, sound.From) = (fades ? 0f : sound.Target, 0f, fades ? 0f : sound.TurnTarget, sound.FromTarget);
            }
            Apply(sound, ears, _ears.right);
        }

        /// <summary>No more rays for a sound that still plays. It stays as muffled as it is, or it would suddenly be loud.</summary>
        private static void Park(Sound sound, Vector3 ears)
        {
            sound.Followed = false;
            // The engine places it again, as nobody follows the player's head for it.
            sound.Turned = sound.TurnTarget = 0f;
            Apply(sound, ears, _ears.right);
        }

        /// <summary>Lets a sound far away in the house carry a bit farther. Its volume stays, and close by nothing changes.</summary>
        /// <returns>How far it can be heard now.</returns>
        private static float Reach(Sound sound, float away)
        {
            float range = sound.Source.maxDistance;
            if (!sound.Fades) return range;
            if (range != sound.Range) sound.TheirRange = range; // the game sets it for each footstep, for example
            sound.Range = sound.TheirRange * Muffling.Farther(away);
            if (Math.Abs(sound.Range - range) > 0.001f) sound.Source.maxDistance = sound.Range;
            else sound.Range = range;
            return sound.Range;
        }

        private static void Judge(Sound sound, Vector3 ears, float now)
        {
            Vector3 at = sound.At.position;
            sound.Away = (at - ears).magnitude;
            sound.Far = Reach(sound, sound.Away);
            sound.Near = sound.Source.minDistance;
            sound.Heard = sound.Away <= sound.Far && sound.Source.volume >= Silent;
            // What the rays found long ago, or for another place, says nothing any more.
            if (now - sound.JudgedWhen > Remembers || (at - sound.JudgedAt).sqrMagnitude > Elsewhere * Elsewhere) sound.Paths.Forget();
            float clear = 1f, sight = 1f;
            bool changed = false;
            // What the player holds can stick through a wall.
            if (!sound.At.IsChildOf(_body)) clear = Hearing.ClearnessOf(at, sound.Paths, out sound.FromTarget, out sight, out changed);
            sound.Target = Muffling.Settle(sound.Target, Muffling.InDecibels(clear));
            // The engine takes a sound that it doesn't place itself for a loud one close by, and it only has 32 real voices. So
            // this mod places few of them: the ghost's and the nearest, and only when the doorway is on another side.
            bool places = Sides && sound.Placeable && Slots.Places(sound.Rank, sound.Placed) && sight < 1f;
            sound.TurnTarget = places ? Muffling.Turns((sound.FromTarget - (at - ears) / Mathf.Max(sound.Away, 0.01f)).magnitude, sight) : 0f;

            if (changed || sight != sound.Sight || (at - sound.JudgedAt).sqrMagnitude > Moved * Moved || (ears - sound.EarsThen).sqrMagnitude > Moved * Moved)
                (sound.Busy, sound.JudgedAt, sound.EarsThen) = (Muffling.Groups + 1, at, ears);
            else if (sound.Busy > 0) sound.Busy--;
            (sound.JudgedWhen, sound.Sight) = (now, sight);
            sound.Next = now + (sound.Busy > 0 ? JudgeEvery : AtRest) * (sound.Rank < Closely ? 1f : FarSlower);
        }

        private static void Apply(Sound sound, Vector3 ears, Vector3 right)
        {
            if (sound.Now >= Free && sound.Turned <= 0f)
            {
                if (sound.On) Neutral(sound);
                return;
            }
            if (sound.Filter == null) AddFilter(sound);
            Vector3 at = sound.At.position;
            var (dry, room, high) = Muffling.Levels(sound.Now, Strength, Muffling.Floors(at.y - ears.y), sound.Kind);
            // The filter of something else can be off, and then the sound would be as loud as close by.
            float turned = sound.Theirs ? 0f : sound.Turned, blend = 0f;
            bool places = turned > 0f;
            if (places)
            {
                blend = NewBlend(sound, turned);
                float away = (at - ears).magnitude, own = sound.Curve != null && sound.Far > 0f ? Mathf.Max(sound.Curve.Evaluate(away / sound.Far), 0f) : -1f;
                float softer = Muffling.Instead(Muffling.ByDistance(away, sound.Near, sound.Far, sound.Fades, own), sound.TheirBlend, blend);
                (dry, room) = (Math.Max(dry + softer, -10000f), Math.Max(room + softer, -10000f));
            }
            // An effect that was there already goes down with the sound.
            if (sound.Theirs) (dry, room, high) = (Math.Max(sound.TheirDry + dry, -10000f), Math.Max(sound.TheirRoom + dry / 2f, -10000f), Math.Max(sound.TheirHigh + high, -10000f));
            if (!sound.On || Math.Abs(dry - sound.Dry) > Step) sound.Filter.dryLevel = sound.Dry = dry;
            if (!sound.On || Math.Abs(room - sound.Room) > Step) sound.Filter.room = sound.Room = room;
            if (!sound.On || Math.Abs(high - sound.High) > Step) sound.Filter.roomHF = sound.High = high;
            if (!sound.On && !sound.Theirs) sound.Filter.enabled = true;
            sound.On = true;
            // After the filter: it must be softer before the engine stops making it softer.
            if (places) Place(sound, blend, Vector3.Dot(sound.From, right));
            else if (sound.Placed) Unplace(sound);
        }

        /// <summary>How much the engine still places a sound itself.</summary>
        private static float NewBlend(Sound sound, float turned)
        {
            float now = sound.Source.spatialBlend;
            if (!sound.Placed) (sound.TheirBlend, sound.TheirPan) = (now, sound.Source.panStereo);
            else if (Math.Abs(now - sound.Blend) > 0.001f) sound.TheirBlend = now; // the game changed it
            return sound.TheirBlend * (1f - turned);
        }

        private static void Place(Sound sound, float blend, float side)
        {
            if (!sound.Placed || Math.Abs(blend - sound.Blend) > 0.0005f) sound.Source.spatialBlend = sound.Blend = blend;
            if (!sound.Placed || Math.Abs(side - sound.Pan) > PanStep) sound.Source.panStereo = sound.Pan = Mathf.Clamp(side, -1f, 1f);
            sound.Placed = true;
        }

        /// <summary>The engine places it again, before the filter lets go of it.</summary>
        private static void Unplace(Sound sound)
        {
            sound.Placed = false;
            if (sound.Source == null) return;
            if (Math.Abs(sound.Source.spatialBlend - sound.Blend) <= 0.001f) sound.Source.spatialBlend = sound.TheirBlend;
            sound.Source.panStereo = sound.TheirPan;
        }

        private static void AddFilter(Sound sound)
        {
            AudioReverbFilter filter = sound.Source.GetComponent<AudioReverbFilter>();
            sound.Theirs = filter != null;
            if (sound.Theirs) (sound.TheirDry, sound.TheirRoom, sound.TheirHigh) = (filter.dryLevel, filter.room, filter.roomHF);
            else
            {
                filter = sound.Source.gameObject.AddComponent<AudioReverbFilter>();
                filter.enabled = false;
                filter.reverbPreset = AudioReverbPreset.User; // first: any other one ignores the rest
                filter.hfReference = 1000f;
                filter.decayTime = 0.15f;
                filter.decayHFRatio = 0.1f;
                filter.reflectionsLevel = 0f;
                filter.reflectionsDelay = 0f;
                filter.reverbLevel = 0f;
                filter.reverbDelay = 0f;
                filter.diffusion = 100f;
                filter.density = 100f;
            }
            sound.Filter = filter;
        }

        private static void Neutral(Sound sound)
        {
            sound.On = false;
            if (sound.Placed) Unplace(sound);
            if (sound.Filter == null) return;
            if (!sound.Theirs) { sound.Filter.enabled = false; return; }
            sound.Filter.dryLevel = sound.TheirDry;
            sound.Filter.room = sound.TheirRoom;
            sound.Filter.roomHF = sound.TheirHigh;
        }

        private static void Release(Sound sound)
        {
            if (sound.On) Neutral(sound);
            sound.Followed = false;
        }

        /// <summary>Nearly everything that makes a noise in the house goes through this.</summary>
        [HarmonyPatch(typeof(Noise), nameof(Noise.PlaySound))]
        private static class NoiseStarts
        {
            private static bool _failed;

            private static void Postfix(Noise __instance)
            {
                if (_failed || !_ready) return;
                try { Starts(__instance.GetComponent<AudioSource>()); }
                catch (Exception ex)
                {
                    _failed = true;
                    ModLog.Error("New sounds behind walls may start too loud: " + ex);
                }
            }
        }
    }
}
