using System.Diagnostics;
using System.Text.Json;

namespace Melvor2Remote.Server;

/// <summary>
/// Finds the https://name.tailnet.ts.net addresses that "tailscale serve" gives this computer.
/// Only reads Tailscale's settings, never changes them.
/// </summary>
public static class TailscaleServe
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The HTTPS address of each local port that has one. Empty when Tailscale is missing or not set up for it.
    /// Starts Tailscale's command line tool, so keep it off the game's main thread and out of its startup.
    /// </summary>
    public static async Task<IReadOnlyDictionary<int, string>> ReadAsync()
    {
        try
        {
            string serve = await RunAsync("serve", "status", "--json").ConfigureAwait(false);
            if (!serve.Contains("\"Web\"", StringComparison.Ordinal)) return new Dictionary<int, string>();
            string status = await RunAsync("status", "--json", "--peers=false").ConfigureAwait(false);
            return Parse(serve, status);
        }
        catch (Exception)
        {
            // Not installed, not running, too old or too slow: the plain address still works.
            return new Dictionary<int, string>();
        }
    }

    /// <param name="serveJson">Output of "tailscale serve status --json".</param>
    /// <param name="statusJson">Output of "tailscale status --json".</param>
    public static IReadOnlyDictionary<int, string> Parse(string serveJson, string statusJson)
    {
        var found = new Dictionary<int, string>();
        using var status = JsonDocument.Parse(statusJson);
        // Settings made under an earlier name of the computer stay listed, but that name no longer answers.
        string name = status.RootElement.GetProperty("Self").GetProperty("DNSName").GetString()!.TrimEnd('.');
        if (name.Length == 0) return found;

        using var serve = JsonDocument.Parse(serveJson);
        AddFrom(serve.RootElement, name, found);
        // "tailscale serve" without --bg is listed apart, per command window that is still open.
        foreach (var session in Members(serve.RootElement, "Foreground"))
            AddFrom(session.Value, name, found);
        return found;
    }

    private static void AddFrom(JsonElement config, string name, Dictionary<int, string> found)
    {
        var httpsPorts = Members(config, "TCP")
            .Where(p => p.Value.TryGetProperty("HTTPS", out var https) && https.ValueKind == JsonValueKind.True)
            .Select(p => p.Name).ToHashSet();

        foreach (var site in Members(config, "Web"))
        {
            int colon = site.Name.LastIndexOf(':');
            if (colon < 0 || !site.Name[..colon].Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            string port = site.Name[(colon + 1)..];
            if (!httpsPorts.Contains(port)) continue;

            // The page asks for /app.js and the like, so it only works when served from the root.
            var root = Members(site.Value, "Handlers").FirstOrDefault(h => h.Name == "/").Value;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Proxy", out var proxy)) continue;
            if (!Uri.TryCreate(proxy.GetString(), UriKind.Absolute, out var target) ||
                target.Scheme != Uri.UriSchemeHttp || !target.IsLoopback || target.AbsolutePath != "/") continue;

            if (port == "443") found[target.Port] = $"https://{name}/";
            else found.TryAdd(target.Port, $"https://{name}:{port}/");
        }
    }

    private static IEnumerable<JsonProperty> Members(JsonElement parent, string key) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(key, out var child) && child.ValueKind == JsonValueKind.Object
            ? child.EnumerateObject()
            : Enumerable.Empty<JsonProperty>();

    private static async Task<string> RunAsync(params string[] args)
    {
        // A full path on Windows, so that a file of the same name in the game's folder is never run.
        string tool = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tailscale", "tailscale.exe")
            : "tailscale";
        var start = new ProcessStartInfo(tool, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true
        };
        using var process = Process.Start(start)!;
        using var giveUp = new CancellationTokenSource(Timeout);
        try
        {
            string output = await process.StandardOutput.ReadToEndAsync(giveUp.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(giveUp.Token).ConfigureAwait(false);
            return process.ExitCode == 0 ? output : "";
        }
        catch (OperationCanceledException)
        {
            process.Kill();
            throw;
        }
    }
}
