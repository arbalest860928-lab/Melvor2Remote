namespace Melvor2Remote.Core;

/// <summary>
/// Tracks net positive bank item gains during the active game session using a bucketed
/// rolling window so items immediately consumed (e.g. forged bars) do not inflate gains.
/// </summary>
public sealed class GainsTracker
{
    private sealed record DeltaSample(long TimestampMs, string ItemId, string Name, string? IconUrl, long Delta);

    private readonly object _lock = new();
    private readonly List<DeltaSample> _samples = new();
    private readonly Dictionary<string, (string Name, string? IconUrl, long NetTotal)> _totalsByItem = new();
    private long _sessionStartMs;
    private readonly Func<long> _clockMs;

    public GainsTracker(Func<long>? clockMs = null)
    {
        _clockMs = clockMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        _sessionStartMs = _clockMs();
    }

    public void Reset()
    {
        lock (_lock)
        {
            _samples.Clear();
            _totalsByItem.Clear();
            _sessionStartMs = _clockMs();
        }
    }

    public void RecordDelta(string itemId, string name, string? iconUrl, long delta)
    {
        if (delta == 0 || string.IsNullOrEmpty(itemId)) return;
        long now = _clockMs();
        lock (_lock)
        {
            _samples.Add(new DeltaSample(now, itemId, name, iconUrl, delta));
            if (_totalsByItem.TryGetValue(itemId, out var existing))
                _totalsByItem[itemId] = (name, iconUrl ?? existing.IconUrl, existing.NetTotal + delta);
            else
                _totalsByItem[itemId] = (name, iconUrl, delta);

            PruneLocked(now - 24L * 60 * 60 * 1000);
        }
    }

    public GainsSnapshotDto BuildSnapshot(int windowMinutes)
    {
        int clampedMinutes = Math.Clamp(windowMinutes, 1, 1440);
        long now = _clockMs();
        long cutoff = now - clampedMinutes * 60L * 1000L;

        lock (_lock)
        {
            PruneLocked(now - 24L * 60 * 60 * 1000);
            long windowStart = Math.Max(_sessionStartMs, cutoff);
            double effectiveMinutes = Math.Max(0.1, (now - windowStart) / 60000.0);
            double hours = effectiveMinutes / 60.0;

            var netByItem = new Dictionary<string, (string Name, string? IconUrl, long Net)>();
            foreach (var sample in _samples)
            {
                if (sample.TimestampMs < windowStart) continue;
                if (netByItem.TryGetValue(sample.ItemId, out var prev))
                    netByItem[sample.ItemId] = (sample.Name, sample.IconUrl ?? prev.IconUrl, prev.Net + sample.Delta);
                else
                    netByItem[sample.ItemId] = (sample.Name, sample.IconUrl, sample.Delta);
            }

            var items = netByItem
                .Where(kv => kv.Value.Net > 0)
                .OrderByDescending(kv => kv.Value.Net)
                .Take(40)
                .Select(kv => new GainsItemDto
                {
                    ItemId = kv.Key,
                    Name = kv.Value.Name,
                    IconUrl = kv.Value.IconUrl,
                    Gained = kv.Value.Net,
                    PerHour = hours > 0 ? Math.Round(kv.Value.Net / hours, 1) : 0
                })
                .ToList();

            return new GainsSnapshotDto
            {
                WindowMinutes = clampedMinutes,
                EffectiveMinutes = Math.Round(effectiveMinutes, 1),
                SessionStartedAtMs = _sessionStartMs,
                Items = items
            };
        }
    }

    private void PruneLocked(long olderThanMs)
    {
        if (_samples.Count > 20_000 || (_samples.Count > 0 && _samples[0].TimestampMs < olderThanMs))
        {
            _samples.RemoveAll(s => s.TimestampMs < olderThanMs);
        }
    }
}
