using System;
using System.Threading;
using System.Threading.Tasks;

namespace AnoMech.Core.Game;

// The framework thread owns the slot. The worker owns only its input and its unpublished result.
// Taking or discarding detaches the task exactly once. Neither path waits for in-flight work.
internal sealed class MusicPreparation<T> where T : class, IDisposable
{
    private const float PlaybackWaitLimit = 2f;
    private Task<T>? loading;
    private CancellationTokenSource? cancellation;
    private float waited;
    private ushort track;
    private float offset;

    internal bool Matches(ushort id, float secondsIn)
        => loading != null && id == track && MathF.Abs(MathF.Max(0, secondsIn) - offset) <= .05f;

    internal void Begin(ushort id, float secondsIn, Func<CancellationToken, T> load)
    {
        var next = new CancellationTokenSource();
        var token = next.Token;
        Set(id, secondsIn, Task.Run(() => load(token), token));
        cancellation = next;
    }

    internal void Set(ushort id, float secondsIn, Task<T> task)
    {
        Discard();
        waited = 0;
        track = id;
        offset = MathF.Max(0, secondsIn);
        loading = task;
    }

    internal bool TryTake(out T? result, out string? error, float playbackDelta = 0)
    {
        result = null;
        error = null;
        if (loading is not { } ready) return false;
        if (!ready.IsCompleted)
        {
            // Preload time does not count. Bound silence only after playback has been requested.
            waited += MathF.Max(0, playbackDelta);
            if (waited < PlaybackWaitLimit) return false;
            Discard();
            error = "Preparation timed out";
            return true;
        }
        loading = null;
        cancellation?.Dispose();
        cancellation = null;
        if (ready.IsCompletedSuccessfully) result = ready.Result;
        else error = ready.Exception?.GetBaseException().Message ?? "Preparation cancelled";
        return true;
    }

    internal void Discard()
    {
        if (loading is not { } retired) return;
        loading = null;
        var owner = cancellation;
        cancellation = null;
        owner?.Cancel();
        _ = retired.ContinueWith(static (task, state) =>
        {
            try
            {
                if (task.IsCompletedSuccessfully) task.Result.Dispose();
                else _ = task.Exception;
            }
            catch (Exception error)
            {
                // The plugin may already be gone when a retired output finishes.
                System.Diagnostics.Trace.TraceWarning("Closing retired audio output failed: {0}", error.Message);
            }
            finally { (state as CancellationTokenSource)?.Dispose(); }
        }, owner, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }
}
