using UnityEngine;

namespace MapMaker.Game
{
    /// <summary>
    /// A moment that lies a while ahead and can't come too early. Unity's own clocks stand still during a frame that loads
    /// a level and jump over the whole wait in the next one; the real clock goes on while the game can't do anything.
    /// So it takes both: real time, and pictures in which the game could do its work.
    /// </summary>
    internal readonly struct Moment
    {
        private readonly float _at;
        private readonly int _frame;

        private Moment(float at, int frame) => (_at, _frame) = (at, frame);
        public static Moment In(float seconds, int frames = 20) => new(Time.realtimeSinceStartup + seconds, Time.frameCount + frames);

        /// <summary>False for "never".</summary>
        public bool IsSet => _frame > 0;
        public bool Passed => IsSet && Time.realtimeSinceStartup >= _at && Time.frameCount >= _frame;
    }
}
