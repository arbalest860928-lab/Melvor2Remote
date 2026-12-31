using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Melvor2Remote.Core;

/// <summary>A release newer than this one that fixes something serious, and the version to get now.</summary>
public sealed record UrgentUpdate(Version Fix, Version Latest, string Url);

/// <summary>
/// Tells the player when an urgent update is out. A version whose third number is above 0 (v1.3.1) is urgent: it fixes
/// something that can cost the player items or their character. Other updates are never announced.
/// Only asks GitHub for the public list of releases. Sends nothing about the player, and never downloads or installs.
/// </summary>
public sealed partial class UpdateChecker : IDisposable
{
    private const string ReleasesPage = "https://github.com/arbalest860928-lab/Melvor2Remote/releases";
    private static readonly Uri ReleasesApi = new("https://api.github.com/repos/arbalest860928-lab/Melvor2Remote/releases?per_page=100");

    /// <summary>Keeps the first check clear of the game's own start.</summary>
    public static readonly TimeSpan FirstCheckDelay = TimeSpan.FromMinutes(1);
    /// <summary>The game often stays open for days, so one check per launch is not enough.</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);
    public static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);

    private readonly Version? _current;
    private readonly Func<CancellationToken, Task<string>> _fetch;
    private readonly Action<string> _log;
    private readonly CancellationTokenSource _stop = new();
    private volatile UrgentUpdate? _available;

    public UpdateChecker(string currentVersion, Action<string>? log = null, Func<CancellationToken, Task<string>>? fetch = null)
    {
        _current = ParseVersion(currentVersion);
        _log = log ?? (_ => { });
        _fetch = fetch ?? FetchReleasesAsync;
    }

    /// <summary>Null when there is none, or none is known.</summary>
    public UrgentUpdate? Available => _available;

    /// <summary>Raised on a background thread.</summary>
    public event Action? Changed;

    public void Start() => _ = Task.Run(async () =>
    {
        try
        {
            await Task.Delay(FirstCheckDelay, _stop.Token).ConfigureAwait(false);
            while (true)
            {
                bool ok = await CheckAsync(_stop.Token).ConfigureAwait(false);
                await Task.Delay(ok ? CheckInterval : RetryInterval, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    });

    public void Dispose() => _stop.Cancel();

    /// <summary>False when the releases could not be read. What was known before then stays.</summary>
    public async Task<bool> CheckAsync(CancellationToken ct = default)
    {
        if (_current == null) return true;
        UrgentUpdate? found;
        try
        {
            found = FindUrgent(_current, await _fetch(ct).ConfigureAwait(false));
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return false; // Being offline is normal, so nobody is bothered with it.
        }

        if (found == _available) return true;
        _available = found;
        if (found != null) _log($"Urgent update v{found.Fix} is out (installed: v{_current}, latest: v{found.Latest}): {found.Url}");
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// The player may be several versions behind, so any urgent release in between counts, even when the latest one is not urgent.
    /// </summary>
    public static UrgentUpdate? FindUrgent(Version current, string releasesJson)
    {
        using var doc = JsonDocument.Parse(releasesJson);
        var newer = new List<Version>();
        foreach (var release in doc.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) continue;
            if (ParseVersion(release.GetProperty("tag_name").GetString()) is { } version && version > current) newer.Add(version);
        }
        Version? fix = newer.Where(v => v.Build > 0).Max();
        if (fix == null) return null;
        Version latest = newer.Max()!;
        return new UrgentUpdate(fix, latest, $"{ReleasesPage}/tag/v{latest}");
    }

    public static AlertDto ToAlert(UrgentUpdate update, bool zh) => new()
    {
        Id = $"urgent_update_{update.Fix}", // A later fix is news again.
        Severity = "danger",
        Title = zh ? "請更新 Melvor2Remote" : "Please update Melvor2Remote",
        Detail = zh
            ? $"v{update.Fix} 修正了嚴重問題，例如物品消失或角色死亡。目前版本：v{ModVersion.Current}，最新版本：v{update.Latest}"
            : $"v{update.Fix} fixes a serious problem, such as lost items or character death. Installed: v{ModVersion.Current}, latest: v{update.Latest}",
        Url = update.Url
    };

    private static Version? ParseVersion(string? text) =>
        text != null && VersionPattern().IsMatch(text) && Version.TryParse(text.TrimStart('v'), out var version) ? version : null;

    [GeneratedRegex(@"\Av?\d+\.\d+\.\d+\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    private static async Task<string> FetchReleasesAsync(CancellationToken ct)
    {
        // Checks are hours apart, so nothing is kept open in between.
        using var http = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All, UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(20),
            MaxResponseContentBufferSize = 8 * 1024 * 1024
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Melvor2Remote"); // GitHub refuses requests without one.
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return await http.GetStringAsync(ReleasesApi, ct).ConfigureAwait(false);
    }
}
