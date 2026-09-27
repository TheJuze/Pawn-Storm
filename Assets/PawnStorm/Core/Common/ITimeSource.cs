using System;
using System.Diagnostics;

namespace PawnStorm.Core
{
    /// <summary>Monotonic time. Real games use <see cref="StopwatchTimeSource"/>, tests use <see cref="ManualTimeSource"/>.</summary>
    public interface ITimeSource
    {
        TimeSpan Now { get; }
    }

    public sealed class StopwatchTimeSource : ITimeSource
    {
        readonly Stopwatch _sw = Stopwatch.StartNew();
        public TimeSpan Now => _sw.Elapsed;
    }

    public sealed class ManualTimeSource : ITimeSource
    {
        public TimeSpan Now { get; private set; }
        public void Advance(TimeSpan dt) => Now += dt;
        public void AdvanceSeconds(double s) => Now += TimeSpan.FromSeconds(s);
    }
}
