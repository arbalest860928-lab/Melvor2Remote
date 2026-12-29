using System.Diagnostics.CodeAnalysis;

namespace Melvor2Remote.Core;

/// <summary>
/// Runs each request id at most once. When the phone loses the response and resends the same command,
/// it gets the first result back instead of buying or selling twice.
/// </summary>
public sealed class CommandDeduplicator(Func<long>? nowMs = null)
{
    public const long RetentionMs = 120_000;

    private sealed record Entry(Lazy<CommandResult> Result, long CreatedMs);

    private readonly Func<long> _nowMs = nowMs ?? (() => Environment.TickCount64);
    private readonly object _lock = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    /// <summary>
    /// Concurrent calls with the same id wait for the first one. A <see cref="TimeoutException"/> means the
    /// command never ran, so the id is released and may be tried again.
    /// </summary>
    public CommandResult Execute(string? requestId, Func<CommandResult> run)
    {
        if (string.IsNullOrEmpty(requestId)) return RunGuarded(run);

        Entry entry;
        lock (_lock)
        {
            long now = _nowMs();
            foreach (var key in _entries.Where(e => now - e.Value.CreatedMs > RetentionMs).Select(e => e.Key).ToList())
                _entries.Remove(key);

            if (!_entries.TryGetValue(requestId, out entry!))
            {
                entry = new Entry(new Lazy<CommandResult>(() => RunGuarded(run)), now);
                _entries[requestId] = entry;
            }
        }

        try
        {
            return entry.Result.Value;
        }
        catch
        {
            lock (_lock)
            {
                if (_entries.TryGetValue(requestId, out var current) && ReferenceEquals(current, entry))
                    _entries.Remove(requestId);
            }
            throw;
        }
    }

    public bool TryGetCompleted(string? requestId, [NotNullWhen(true)] out CommandResult? result)
    {
        result = null;
        if (string.IsNullOrEmpty(requestId)) return false;
        lock (_lock)
        {
            if (!_entries.TryGetValue(requestId, out var entry) || !entry.Result.IsValueCreated) return false;
            result = entry.Result.Value;
            return true;
        }
    }

    private static CommandResult RunGuarded(Func<CommandResult> run)
    {
        try
        {
            return run();
        }
        catch (CommandOutcomeUnknownException)
        {
            return CommandResult.Fail(
                "遊戲還在處理這次操作，請先確認結果再重試 (Still processing; check the result before retrying)");
        }
    }
}
