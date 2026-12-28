using System.Collections.Concurrent;

namespace Melvor2Remote.Core;

/// <summary>
/// Marshals work from HTTP server threads onto the Godot main thread (called from ModContext.Frame).
/// </summary>
public sealed class MainThreadDispatcher
{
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

    public T Invoke<T>(Func<T> func, int timeoutMs = 4000)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Enqueue(() =>
        {
            try
            {
                tcs.TrySetResult(func());
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });

        if (!tcs.Task.Wait(timeoutMs))
            throw new TimeoutException("Timed out waiting for game main thread.");

        return tcs.Task.GetAwaiter().GetResult();
    }

    public void Post(Action action) => _queue.Enqueue(action);
}
