using System.Collections.Concurrent;

namespace Melvor2Remote.Core;

/// <summary>
/// The caller stopped waiting while the job was already running, so whether it took effect is unknown.
/// </summary>
public sealed class CommandOutcomeUnknownException(string message) : Exception(message);

/// <summary>
/// Marshals work from HTTP server threads onto the Godot main thread (called from ModContext.Frame).
/// A job whose caller timed out before it started is cancelled and never runs.
/// </summary>
public sealed class MainThreadDispatcher
{
    private const int Pending = 0;
    private const int Started = 1;
    private const int Cancelled = 2;

    private readonly ConcurrentQueue<Action> _queue = new();

    public void Drain(int maxItems = 64)
    {
        int processed = 0;
        while (processed < maxItems && _queue.TryDequeue(out Action? action))
        {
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

    public T Invoke<T>(Func<T> func, int timeoutMs = 4000, int runningTimeoutMs = 10_000)
    {
        int state = Pending;
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Enqueue(() =>
        {
            // Exactly one side wins: either the job starts, or the timed-out caller cancels it.
            if (Interlocked.CompareExchange(ref state, Started, Pending) != Pending) return;
            try
            {
                tcs.TrySetResult(func());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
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

    public void Post(Action action) => _queue.Enqueue(action);
}
