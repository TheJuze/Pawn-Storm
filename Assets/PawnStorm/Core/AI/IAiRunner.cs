using System;
using System.Threading;
using System.Threading.Tasks;

namespace PawnStorm.Core
{
    /// <summary>
    /// Where the AI search and its minimum think delay run. The default uses the thread pool; platforms
    /// without threads (WebGL) supply a main-thread runner from the Game layer.
    /// </summary>
    public interface IAiRunner
    {
        Task<Move> Search(Func<Move> search, CancellationToken ct);
        Task Delay(int milliseconds, CancellationToken ct);
    }

    public sealed class ThreadPoolAiRunner : IAiRunner
    {
        public static readonly ThreadPoolAiRunner Instance = new ThreadPoolAiRunner();

        public Task<Move> Search(Func<Move> search, CancellationToken ct) => Task.Run(search, ct);

        public Task Delay(int milliseconds, CancellationToken ct) => Task.Delay(milliseconds, ct);
    }
}
