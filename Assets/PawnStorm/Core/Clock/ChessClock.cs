using System;
using System.Globalization;

namespace PawnStorm.Core
{
    /// <summary>Base time plus Fischer increment. <see cref="Unlimited"/> = no clock.</summary>
    [Serializable]
    public struct TimeControl : IEquatable<TimeControl>
    {
        public int InitialSeconds;
        public int IncrementSeconds;

        public TimeControl(int initialSeconds, int incrementSeconds)
        {
            InitialSeconds = initialSeconds;
            IncrementSeconds = incrementSeconds;
        }

        public static TimeControl Minutes(int minutes, int incrementSeconds = 0) => new TimeControl(minutes * 60, incrementSeconds);
        public static readonly TimeControl Unlimited = new TimeControl(0, 0);

        public static readonly TimeControl[] Presets =
        {
            Minutes(1), Minutes(3, 2), Minutes(5), Minutes(10), Minutes(15, 10), Minutes(30), Unlimited
        };

        /// <summary>Base times a custom game offers, seconds (chips in the custom-time window).</summary>
        public static readonly int[] CustomBaseSeconds = { 60, 120, 180, 300, 600, 900, 1200, 1800, 2700, 3600, 5400 };
        /// <summary>Increments a custom game offers, seconds.</summary>
        public static readonly int[] CustomIncrements = { 0, 1, 2, 3, 5, 10, 15, 30 };

        /// <summary>Index of the step closest to <paramref name="value"/> (a saved value that is not offered any more).</summary>
        public static int NearestStep(int[] steps, int value)
        {
            int best = 0;
            for (int i = 1; i < steps.Length; i++)
                if (Math.Abs(steps[i] - value) < Math.Abs(steps[best] - value)) best = i;
            return best;
        }

        public bool IsUnlimited => InitialSeconds <= 0;

        /// <summary>"5+0", "3+2", "∞". Fractional minutes shown as seconds would be ambiguous, so minutes use up to 2 decimals.</summary>
        public string Name => IsUnlimited ? "∞"
            : (InitialSeconds / 60f).ToString("0.##", CultureInfo.InvariantCulture) + "+" + IncrementSeconds;

        /// <summary>PGN TimeControl tag value: "300+2" or "-".</summary>
        public string PgnValue => IsUnlimited ? "-" : InitialSeconds + "+" + IncrementSeconds;

        public bool Equals(TimeControl o) => InitialSeconds == o.InitialSeconds && IncrementSeconds == o.IncrementSeconds;
        public override bool Equals(object obj) => obj is TimeControl t && Equals(t);
        public override int GetHashCode() => InitialSeconds * 397 ^ IncrementSeconds;
        public override string ToString() => Name;
    }

    /// <summary>Both players' remaining time and whose clock was running. Used to roll clocks back on takeback.</summary>
    public struct ClockSnapshot
    {
        public TimeSpan White;
        public TimeSpan Black;
        /// <summary>-1 = none running, else (int)Side.</summary>
        public int Running;

        public TimeSpan Of(Side s) => s == Side.White ? White : Black;
    }

    /// <summary>
    /// Two-sided game clock driven by an <see cref="ITimeSource"/>. The owner decides when it runs:
    /// <see cref="Run"/> one side, <see cref="Pause"/> (duels under ClockDuringDuel.Paused, promotion choice),
    /// <see cref="CompleteTurn"/> after a finished turn (adds the increment once, PLAN R4).
    /// </summary>
    public sealed class ChessClock
    {
        readonly ITimeSource _time;
        readonly TimeSpan[] _left = new TimeSpan[2];
        int _running = -1;
        TimeSpan _since;

        public TimeControl Control { get; }
        public bool IsUnlimited => Control.IsUnlimited;

        public ChessClock(TimeControl control, ITimeSource time)
        {
            Control = control;
            _time = time ?? throw new ArgumentNullException(nameof(time));
            _left[0] = _left[1] = TimeSpan.FromSeconds(Math.Max(0, control.InitialSeconds));
        }

        /// <summary>Side whose time is running, or null.</summary>
        public Side? Running => _running < 0 ? (Side?)null : (Side)_running;

        public TimeSpan Remaining(Side s)
        {
            TimeSpan t = _left[(int)s];
            if (_running == (int)s) t -= _time.Now - _since;
            return t < TimeSpan.Zero ? TimeSpan.Zero : t;
        }

        public bool IsFlagged(Side s) => !IsUnlimited && Remaining(s) <= TimeSpan.Zero;

        /// <summary>The side that has run out of time, if any (only the running side can flag).</summary>
        public Side? Flagged
        {
            get
            {
                if (IsUnlimited) return null;
                if (IsFlagged(Side.White)) return Side.White;
                if (IsFlagged(Side.Black)) return Side.Black;
                return null;
            }
        }

        /// <summary>Stops whichever clock is running and starts <paramref name="side"/>'s.</summary>
        public void Run(Side side)
        {
            Settle();
            _running = (int)side;
            _since = _time.Now;
        }

        public void Pause()
        {
            Settle();
            _running = -1;
        }

        /// <summary>Mover finished a turn: gets the Fischer increment and the opponent's clock starts.</summary>
        public void CompleteTurn(Side mover)
        {
            Settle();
            if (!IsUnlimited && _left[(int)mover] > TimeSpan.Zero)
                _left[(int)mover] += TimeSpan.FromSeconds(Control.IncrementSeconds);
            _running = (int)mover.Opponent();
            _since = _time.Now;
        }

        public ClockSnapshot Snapshot()
        {
            return new ClockSnapshot { White = Remaining(Side.White), Black = Remaining(Side.Black), Running = _running };
        }

        public void Restore(ClockSnapshot s)
        {
            _left[0] = s.White;
            _left[1] = s.Black;
            _running = s.Running;
            _since = _time.Now;
        }

        void Settle()
        {
            if (_running < 0) return;
            TimeSpan now = _time.Now;
            _left[_running] -= now - _since;
            if (_left[_running] < TimeSpan.Zero) _left[_running] = TimeSpan.Zero;
            _since = now;
        }

        /// <summary>Result when <paramref name="flagged"/> runs out of time: loss, or draw if the opponent has only a king.</summary>
        public static GameStatus TimeoutStatus(Position pos, Side flagged)
        {
            Side other = flagged.Opponent();
            return StatusEvaluator.HasOnlyKing(pos, other)
                ? GameStatus.Draw(GameEndReason.TimeoutVsLoneKing)
                : GameStatus.Win(other, GameEndReason.Timeout);
        }
    }

    public static class ClockFormat
    {
        public static readonly TimeSpan LowTime = TimeSpan.FromSeconds(10);

        public static bool IsLow(TimeSpan t) => t < LowTime;

        /// <summary>"mm:ss"; under 10 seconds "00:09.4" (tenths, rounded down so a clock never shows time it doesn't have).</summary>
        public static string Format(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            int minutes = (int)t.TotalMinutes;
            if (IsLow(t))
            {
                int tenths = (int)(t.Ticks / (TimeSpan.TicksPerSecond / 10));
                return $"{minutes:00}:{tenths / 10:00}.{tenths % 10}";
            }
            return $"{minutes:00}:{t.Seconds:00}";
        }
    }
}
