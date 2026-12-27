using System;
using System.Numerics;
using MapMaker.Data;

namespace MapMaker.Editor
{
    public enum CameraKind { Build, Free, Walk }

    /// <summary>
    /// The three ways to look at the map. "Build" looks down on the house and comes closer without steps, to things in a room;
    /// "Free" flies as in Blender; the third one walks. Only numbers; the game's own camera follows them.
    /// </summary>
    public sealed class Cameras
    {
        public const float Fov = 60f, EyeHeight = 1.7f, BodyRadius = 0.25f;
        /// <summary>How close to and far from what it looks at the building camera can be, and how steeply it looks down there.</summary>
        public const float Nearest = 1.2f, Furthest = 50f, Flattest = 24f, Steepest = 50f;
        private const float Look = 0.15f, Drag = 0.25f, Rad = MathF.PI / 180f, Usual = 0.7f, SteepFrom = 12f;
        /// <summary>So far a held button may move and still be a click.</summary>
        private const float ClickSlip = 6f;
        public const float Slowest = 0.5f, Fastest = 40f;

        private enum Hold { None, Look, Orbit, Pan }

        // Every camera keeps its own place. "To" is where it is going, softly.
        private float _x = 14f, _z = 12f, _y = Usual, _yTo = Usual, _yaw, _shownYaw, _away = 19f, _shownAway = 19f;
        private Vector3 _free = new(14f, 12f, -2f), _glide, _walk;
        private float _freeYaw, _freePitch = 45f, _around = 15f, _walkYaw, _walkPitch;
        private bool _walked;

        // While it comes closer, this place stays under the mouse.
        private bool _anchored;
        private Vector3 _anchor;
        private float _anchorX, _anchorY;

        private Hold _hold;
        private bool _wasRight, _wasMiddle, _begun;
        private float _slip;
        private Vector3 _pivot;

        public CameraKind Kind { get; private set; }
        /// <summary>The camera to go back to after walking.</summary>
        public CameraKind Before { get; private set; }
        public Vector3 Place { get; private set; }
        public float Yaw { get; private set; }
        public float Pitch { get; private set; }
        /// <summary>The part of the screen with the 3D picture.</summary>
        public float ViewX, ViewY, ViewW = 100f, ViewH = 100f;

        /// <summary>The camera turns with the mouse: the mouse itself has to stay where it was, at <see cref="HeldX"/> and <see cref="HeldY"/>.</summary>
        public bool Looking { get; private set; }
        public float HeldX { get; private set; }
        public float HeldY { get; private set; }
        /// <summary>The right button was let go without looking around: that stops what is being done.</summary>
        public bool RightClick { get; private set; }
        /// <summary>The right button is held to fly; the wheel changes how fast.</summary>
        public bool Flying => Looking && _hold == Hold.Look && Kind == CameraKind.Free;
        /// <summary>Metres per second.</summary>
        public float Speed { get; private set; } = 5f;

        /// <summary>For the walls that are cut away, in steps of 45 degrees. Only when it looks straight along the walls beside it, those can stay: from a little aside they would be in the way.</summary>
        public float WayYaw
        {
            get
            {
                float yaw = Kind == CameraKind.Build ? _yaw : Yaw, straight = MathF.Round(yaw / 90f) * 90f;
                return Layout.Degrees(MathF.Abs(yaw - straight) < 4f ? straight : MathF.Floor(yaw / 90f) * 90f + 45f);
            }
        }

        /// <summary>The nearest of the four directions of the map.</summary>
        public float Quarter => Layout.Degrees(MathF.Round((Kind == CameraKind.Build ? _yaw : Yaw) / 90f) * 90f);

        /// <summary>What the building camera looks at, on the floor.</summary>
        public Vector2 Middle => new(_x, _z);
        /// <summary>The building camera is so low that walls can stand between it and what it looks at.</summary>
        public bool Low => Kind == CameraKind.Build && Place.Y < Layout.Height + 0.4f;

        public Vector3 Ahead => new(MathF.Sin(Yaw * Rad) * MathF.Cos(Pitch * Rad), -MathF.Sin(Pitch * Rad), MathF.Cos(Yaw * Rad) * MathF.Cos(Pitch * Rad));
        public Vector3 Right => new(MathF.Cos(Yaw * Rad), 0f, -MathF.Sin(Yaw * Rad));
        public Vector3 Up => new(MathF.Sin(Yaw * Rad) * MathF.Sin(Pitch * Rad), MathF.Cos(Pitch * Rad), MathF.Cos(Yaw * Rad) * MathF.Sin(Pitch * Rad));

        public Cameras() => Set();

        /// <param name="start">For walking the first time: where to stand, and what to look at.</param>
        public void Choose(CameraKind kind, Vector2 start = default, Vector2 look = default)
        {
            if (kind == Kind) return;
            if (kind == CameraKind.Walk)
            {
                Before = Kind;
                if (!_walked) (_walk, _walkYaw, _walkPitch, _walked) = (new Vector3(start.X, EyeHeight, start.Y), look == start ? Yaw : MathF.Atan2(look.X - start.X, look.Y - start.Y) / Rad, 0f, true);
            }
            Kind = kind;
            (_hold, Looking, _anchored, _glide) = (Hold.None, false, false, Vector3.Zero);
            Set();
        }

        /// <summary>For walking: how high the player stands, on stairs.</summary>
        public float Feet { get => _walk.Y - EyeHeight; set { _walk.Y = value + EyeHeight; Set(); } }

        /// <summary>The next walk starts at a new place: another map was opened.</summary>
        public void ForgetWalk() => _walked = false;

        /// <summary>Brings a place on the floor into view, with this many metres around it.</summary>
        public void Show(float x, float z, float size) => See(new Vector3(x, Kind == CameraKind.Free ? 0.5f : Usual, z), Math.Clamp(size * 1.25f, 5f, Furthest));

        /// <summary>Fills the picture with one thing, also with a small one.</summary>
        /// <param name="size">Its longest side.</param>
        public void Closely(Vector3 middle, float size) => See(middle, Math.Clamp(size * 1.7f + 0.5f, Nearest, Furthest));

        private void See(Vector3 at, float away)
        {
            if (Kind == CameraKind.Build)
            {
                (_x, _z, _yTo, _away) = (Math.Clamp(at.X, Layout.West - 6f, Layout.East), Math.Clamp(at.Z, Layout.South, Layout.North), Math.Clamp(at.Y, 0.2f, Layout.Height), away);
                _anchored = false;
            }
            else if (Kind == CameraKind.Free) (_free, _around, _glide) = (at - Ahead * away, away, Vector3.Zero);
            Set();
        }

        // ── Every frame ─────────────────────────────────────────────────────────

        /// <summary>First of all: which button holds the camera. From the press on, until it is let go, wherever the mouse is.</summary>
        /// <param name="inside">The mouse is over the 3D picture.</param>
        public void Take(in EditorInput i, bool inside)
        {
            bool right = i.Right && !_wasRight, middle = i.Middle && !_wasMiddle;
            (_wasRight, _wasMiddle, RightClick) = (i.Right, i.Middle, false);
            if (Kind == CameraKind.Walk) { (_hold, Looking) = (Hold.None, false); return; }
            if (_hold != Hold.None && !(_hold == Hold.Look ? i.Right : i.Middle))
            {
                RightClick = _hold == Hold.Look && !Looking;
                (_hold, Looking) = (Hold.None, false);
            }
            if (_hold == Hold.None && inside && (right || middle))
            {
                _hold = right ? Hold.Look : Kind == CameraKind.Free && !i.Shift ? Hold.Orbit : Hold.Pan;
                (_begun, _slip, HeldX, HeldY) = (true, 0f, i.X, i.Y);
            }
            if (_hold is not (Hold.Look or Hold.Orbit) || Looking) return;
            _slip += MathF.Abs(i.MovedX) + MathF.Abs(i.MovedY);
            Looking = _slip > ClickSlip || _hold == Hold.Look && Kind == CameraKind.Free && (i.Forward != 0f || i.Side != 0f || i.Rise != 0f || i.Wheel != 0f);
        }

        /// <param name="inside">The mouse is over the 3D picture: the wheel is for the camera.</param>
        /// <param name="wheel">False when the wheel is used for something else.</param>
        /// <param name="under">What is under the mouse, when a button was just pressed or the wheel turned.</param>
        /// <param name="chosen">The middle of what is chosen: that is turned around.</param>
        /// <param name="blocked">Whether somebody can't stand at this x and z.</param>
        public void Update(in EditorInput i, bool inside, bool wheel, Vector3? under, Vector3? chosen, Func<float, float, bool> blocked)
        {
            float time = Math.Clamp(i.Time, 0f, 0.1f), steps = inside && i.Wheel != 0f ? MathF.Sign(i.Wheel) : 0f;
            switch (Kind)
            {
                case CameraKind.Build: Build(i, wheel ? steps : 0f, under, time); break;
                case CameraKind.Free: Fly(i, steps, wheel, under, chosen, time); break;
                default: Walk(i, time, blocked); break;
            }
            _begun = false;
            Set();
        }

        /// <summary>Wanted only then; it isn't free to find out.</summary>
        public bool WantsUnder(in EditorInput i) => _begun || i.Wheel != 0f && Kind != CameraKind.Walk;

        private void Build(in EditorInput i, float steps, Vector3? under, float time)
        {
            if (i.TurnLeft) _yaw = (MathF.Floor(_yaw / 45f + 0.01f) + 1f) * 45f;
            if (i.TurnRight) _yaw = (MathF.Ceiling(_yaw / 45f - 0.01f) - 1f) * 45f;
            if (steps != 0f)
            {
                _away = Math.Clamp(_away * MathF.Pow(0.8f, steps), Nearest, Furthest);
                _anchored = under != null;
                if (under is { } at)
                {
                    _yTo = Math.Clamp(at.Y, 0.35f, 1.6f);
                    // On a plane below the camera, wherever it goes; still the same point of the picture.
                    Vector3 way = at - Place;
                    _anchor = at.Y > 0.8f && way.Y < -0.01f ? Place + way * ((0.8f - Place.Y) / way.Y) : at;
                    (_anchorX, _anchorY) = (i.X, i.Y);
                }
            }
            float run = MathF.Max(_shownAway, 2f) * (i.Shift ? 1.6f : 0.8f) * time;
            if (i.Side != 0f || i.Forward != 0f) { Go(i.Side * run, i.Forward * run); _anchored = false; }
            if (_hold == Hold.Pan) { Pan(i.MovedX, i.MovedY); _anchored = false; }
            if (Looking) (_yaw, _shownYaw) = (_yaw + i.MovedX * Drag, _yaw + i.MovedX * Drag);
            // Softly to where it should be.
            float part = i.Time <= 0f ? 1f : 1f - MathF.Exp(-time * 14f);
            _shownYaw = MathF.Abs(_yaw - _shownYaw) < 0.05f ? _yaw : _shownYaw + (_yaw - _shownYaw) * part;
            bool there = MathF.Abs(_away - _shownAway) < _away * 0.002f;
            _shownAway = there ? _away : _shownAway + (_away - _shownAway) * part;
            _y = there ? _yTo : _y + (_yTo - _y) * part;
            if (!_anchored) return;
            Set();
            Vector3 sight = Through(_anchorX, _anchorY);
            if (sight.Y < -0.05f && Place.Y > _anchor.Y)
            {
                Vector3 off = _anchor - (Place + sight * ((_anchor.Y - Place.Y) / sight.Y));
                if (off.X * off.X + off.Z * off.Z < 900f) Set(_x + off.X, _z + off.Z);
            }
            if (there) _anchored = false;
        }

        private void Fly(in EditorInput i, float steps, bool wheel, Vector3? under, Vector3? chosen, float time)
        {
            if (_begun)
            {
                if (under is { } at) _around = MathF.Max(0.3f, Vector3.Distance(at, _free));
                _pivot = chosen ?? under ?? _free + Ahead * _around;
            }
            if (_hold == Hold.Look && Looking)
            {
                if (steps != 0f) Speed = Math.Clamp(Speed * MathF.Pow(1.25f, steps), Slowest, Fastest);
                Turn(i, Look, ref _freeYaw, ref _freePitch);
                Set();
                var way = Ahead * i.Forward + Right * i.Side + Vector3.UnitY * i.Rise;
                if (way.LengthSquared() > 1f) way = Vector3.Normalize(way);
                _free += way * (Speed * (i.Shift ? 3f : 1f) * time);
            }
            else if (_hold == Hold.Orbit && Looking)
            {
                // The point it turns around stays where it is in the picture.
                Vector3 seen = Seen(_pivot);
                Turn(i, Drag, ref _freeYaw, ref _freePitch);
                Set();
                _free = _pivot - Right * seen.X - Up * seen.Y - Ahead * seen.Z;
            }
            else if (_hold == Hold.Pan) Pan(i.MovedX, i.MovedY);
            else if (steps != 0f && wheel)
            {
                Vector3 from = _free + _glide, to = (under ?? from + Through(i.X, i.Y) * _around) - from;
                float far = to.Length();
                if (far > 0.01f) _glide += to / far * (steps > 0f ? MathF.Max(0f, MathF.Min(far * 0.2f, far - 0.3f)) : -far * 0.25f);
                _around = MathF.Max(0.3f, far * (steps > 0f ? 0.8f : 1.25f));
            }
            Vector3 now = i.Time <= 0f ? _glide : _glide * (1f - MathF.Exp(-time * 18f));
            _free += now;
            _glide -= now;
            _free = new Vector3(Math.Clamp(_free.X, -60f, 90f), Math.Clamp(_free.Y, 0.2f, 60f), Math.Clamp(_free.Z, -60f, 90f));
        }

        private void Walk(in EditorInput i, float time, Func<float, float, bool> blocked)
        {
            Turn(i, Look, ref _walkYaw, ref _walkPitch);
            var (sin, cos) = MathF.SinCos(_walkYaw * Rad);
            float speed = (i.Shift ? 4.2f : 2.2f) * time;
            var way = new Vector2(i.Side * cos + i.Forward * sin, i.Forward * cos - i.Side * sin);
            if (way.LengthSquared() > 1f) way = Vector2.Normalize(way);
            // Small steps, so that nobody runs through a wall; along a wall when straight on isn't possible.
            int steps = Math.Max(1, (int)MathF.Ceiling(speed / 0.05f));
            for (int n = 0; n < steps; n++)
            {
                float x = _walk.X + way.X * speed / steps, z = _walk.Z + way.Y * speed / steps;
                bool stuck = blocked(_walk.X, _walk.Z); // furniture was put there: always let them out
                if (stuck || !blocked(x, _walk.Z)) _walk.X = x;
                if (stuck || !blocked(_walk.X, z)) _walk.Z = z;
            }
        }

        /// <summary>Moves with the mouse, as if the ground was held.</summary>
        public void Pan(float dx, float dy)
        {
            float tan = 2f * MathF.Tan(Fov / 2f * Rad) / ViewH;
            if (Kind == CameraKind.Build) Go(-dx * _shownAway * tan, dy * _shownAway * tan / MathF.Sin(Pitch * Rad));
            else if (Kind == CameraKind.Free) _free += (Right * -dx + Up * dy) * (_around * tan);
        }

        private void Go(float side, float forward)
        {
            var (sin, cos) = MathF.SinCos(_shownYaw * Rad);
            Set(_x + side * cos + forward * sin, _z + forward * cos - side * sin);
        }

        private void Set(float x, float z) => (_x, _z) = (Math.Clamp(x, Layout.West - 6f, Layout.East), Math.Clamp(z, Layout.South, Layout.North));

        private static void Turn(in EditorInput i, float by, ref float yaw, ref float pitch)
        {
            yaw = Layout.Degrees(yaw + i.MovedX * by);
            pitch = Math.Clamp(pitch + i.MovedY * by, -88f, 88f);
        }

        /// <summary>The closer the building camera is, the less it looks down: then one sees the sides of things and not only their tops.</summary>
        public static float PitchAt(float away)
        {
            float part = Math.Clamp(MathF.Log(away / Nearest) / MathF.Log(SteepFrom / Nearest), 0f, 1f);
            return Flattest + (Steepest - Flattest) * part * part * (3f - 2f * part);
        }

        private void Set()
        {
            if (Kind == CameraKind.Build)
            {
                (Yaw, Pitch) = (_shownYaw, PitchAt(_shownAway));
                // From far away it looks at the ground, and close by at the height of the things.
                Place = new Vector3(_x, _y * Math.Clamp((14f - _shownAway) / 10f, 0f, 1f), _z) - Ahead * _shownAway;
            }
            else (Place, Yaw, Pitch) = Kind == CameraKind.Free ? (_free, _freeYaw, _freePitch) : (_walk, _walkYaw, _walkPitch);
        }

        // ── Between the screen and the world ────────────────────────────────────

        /// <summary>The way through a point of the screen, one metre long along the view.</summary>
        public Vector3 Through(float x, float y)
        {
            float half = ViewH / 2f, tan = MathF.Tan(Fov / 2f * Rad);
            return Vector3.Normalize(Ahead + Right * ((x - ViewX - ViewW / 2f) / half * tan) + Up * ((ViewY + half - y) / half * tan));
        }

        /// <summary>Seen from the camera: to the right, up, and away.</summary>
        private Vector3 Seen(Vector3 at) { Vector3 d = at - Place; return new Vector3(Vector3.Dot(d, Right), Vector3.Dot(d, Up), Vector3.Dot(d, Ahead)); }

        private (float x, float y) Screen(Vector3 seen)
        {
            float half = ViewH / 2f, by = half / (MathF.Tan(Fov / 2f * Rad) * seen.Z);
            return (ViewX + ViewW / 2f + seen.X * by, ViewY + half - seen.Y * by);
        }

        /// <returns>False when it's behind the camera or outside the picture.</returns>
        public bool OnScreen(Vector3 at, out float x, out float y)
        {
            (x, y) = (0f, 0f);
            Vector3 seen = Seen(at);
            if (seen.Z < 0.1f) return false;
            (x, y) = Screen(seen);
            return x >= ViewX && x <= ViewX + ViewW && y >= ViewY && y <= ViewY + ViewH;
        }

        public void Line(DrawList d, Vector3 a, Vector3 b, int thick, uint color)
        {
            Vector3 from = Seen(a), to = Seen(b);
            const float near = 0.1f;
            if (from.Z < near && to.Z < near) return;
            if (from.Z < near) from = Vector3.Lerp(from, to, (near - from.Z) / (to.Z - from.Z));
            if (to.Z < near) to = Vector3.Lerp(to, from, (near - to.Z) / (from.Z - to.Z));
            var (x0, y0) = Screen(from);
            var (x1, y1) = Screen(to);
            // Only the part inside the picture.
            float t0 = 0f, t1 = 1f, dx = x1 - x0, dy = y1 - y0;
            if (Within(-dx, x0 - ViewX, ref t0, ref t1) && Within(dx, ViewX + ViewW - x0, ref t0, ref t1) && Within(-dy, y0 - ViewY, ref t0, ref t1) && Within(dy, ViewY + ViewH - y0, ref t0, ref t1) && t0 < t1)
                d.Line(x0 + dx * t0, y0 + dy * t0, x0 + dx * t1, y0 + dy * t1, thick, color);

            static bool Within(float p, float q, ref float t0, ref float t1)
            {
                if (p == 0f) return q >= 0f;
                if (p < 0f) t0 = MathF.Max(t0, q / p); else t1 = MathF.Min(t1, q / p);
                return true;
            }
        }
    }
}
