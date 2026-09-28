using System;
using System.Threading;
using System.Threading.Tasks;
using PawnStorm.Core;
using UnityEngine;

namespace PawnStorm.Game
{
    /// <summary>
    /// Runs the AI search on the Unity main thread, for WebGL where Task.Run never executes (no threads)
    /// and Task.Delay is unreliable. Waits a frame first so the "thinking" state is drawn; the search itself
    /// then blocks that frame.
    /// </summary>
    public sealed class MainThreadAiRunner : IAiRunner
    {
        public static readonly MainThreadAiRunner Instance = new MainThreadAiRunner();

        /// <summary>The runner for the current platform.</summary>
        public static IAiRunner ForPlatform =>
            Application.platform == RuntimePlatform.WebGLPlayer ? Instance : ThreadPoolAiRunner.Instance;

        public async Task<Move> Search(Func<Move> search, CancellationToken ct)
        {
            await Awaitable.NextFrameAsync(ct);
            return search();
        }

        public async Task Delay(int milliseconds, CancellationToken ct) =>
            await Awaitable.WaitForSecondsAsync(milliseconds / 1000f, ct);
    }
}
