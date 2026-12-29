using System.Collections.Concurrent;
using System.Diagnostics;

namespace Melvor2Remote.Core;

/// <summary>
/// The caller stopped waiting while the job was already running, so whether it took effect is unknown.
/// </summary>
public sealed class CommandOutcomeUnknownException(string message) : Exception(message);

/// <summary>Order in which queued work runs on the game's main thread.</summary>
public enum JobPriority
{
    /// <summary>Something the player tapped. Runs before everything else.</summary>
    Command,
    /// <summary>Reading game state for the page.</summary>
    State,
    /// <summary>Icon encoding. Spread over frames so a page full of new icons cannot stall the game or a command.</summary>
    Background
}

/// <summary>
/// Marshals work from HTTP server threads onto the Godot main thread (called from ModContext.Frame).
/// A job whose caller timed out before it started is cancelled and never runs.
/// </summary>
public sealed class MainThreadDispatcher(Action<string>? log = null, double backgroundBudgetMs = 6)
{
    private const int Pending = 0;
    private const int Started = 1;
    private const int Cancelled = 2;

    private const double SlowWaitMs = 500;
    private const double SlowRunMs = 100;
    private const long SlowLogIntervalMs = 60_000;

    private readonly ConcurrentQueue<Action>[] _queues = [new(), new(), new()];
    private readonly ConcurrentDictionary<string, long> _lastSlowLogMs = new(StringComparer.Ordinal);

    public void Drain(int maxItems = 64)
    {
        int processed = 0;
        long started = Stopwatch.GetTimestamp();
        bool ranBackground = false;
        while (processed < maxItems)
        {
            if (!_queues[(int)JobPriority.Command].TryDequeue(out Action? action) &&
                !_queues[(int)JobPriority.State].TryDequeue(out action))
            {
                // At least one per frame, so background work always finishes eventually.
                if (ranBackground && Stopwatch.GetElapsedTime(started).TotalMilliseconds >= backgroundBudgetMs) return;
                if (!_queues[(int)JobPriority.Background].TryDequeue(out action)) return;
                ranBackground = true;
            }
            try
            {
                action();
            }
            catch
            {
                // Individual job exceptions are captured on their TaskCompletionSource.
            }
            processed++;
        }
    }

    public T Invoke<T>(Func<T> func, int timeoutMs = 4000, int runningTimeoutMs = 10_000,
        JobPriority priority = JobPriority.State, string label = "job")
    {
        int state = Pending;
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        long queued = Stopwatch.GetTimestamp();
        _queues[(int)priority].Enqueue(() =>
        {
            // Exactly one side wins: either the job starts, or the timed-out caller cancels it.
            if (Interlocked.CompareExchange(ref state, Started, Pending) != Pending) return;
            long began = Stopwatch.GetTimestamp();
            try
            {
                tcs.TrySetResult(func());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
            LogIfSlow(label, Stopwatch.GetElapsedTime(queued, began).TotalMilliseconds, Stopwatch.GetElapsedTime(began).TotalMilliseconds);
        });

        // WaitAny does not throw when the job faults; GetResult below rethrows the original exception.
        if (Task.WaitAny([tcs.Task], timeoutMs) < 0)
        {
            if (Interlocked.CompareExchange(ref state, Cancelled, Pending) == Pending)
                throw new TimeoutException("Timed out waiting for game main thread; the job was cancelled.");

            if (Task.WaitAny([tcs.Task], runningTimeoutMs) < 0)
                throw new CommandOutcomeUnknownException("Game main thread is still running the job.");
        }

        return tcs.Task.GetAwaiter().GetResult();
    }

    /// <summary>Tells a busy game (long wait) apart from slow work of our own (long run), at most once a minute per label.</summary>
    private void LogIfSlow(string label, double waitMs, double runMs)
    {
        if (log == null || (waitMs < SlowWaitMs && runMs < SlowRunMs)) return;
        long now = Environment.TickCount64;
        if (_lastSlowLogMs.TryGetValue(label, out long last) && now - last < SlowLogIntervalMs) return;
        _lastSlowLogMs[label] = now;
        log($"Slow {label}: waited {waitMs:0} ms for the game, ran {runMs:0} ms.");
    }
}
