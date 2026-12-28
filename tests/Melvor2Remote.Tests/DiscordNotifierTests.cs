using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Melvor2Remote.Core;
using Melvor2Remote.Server;
using Xunit;

namespace Melvor2Remote.Tests;

public class DiscordNotifierTests : IDisposable
{
    private readonly string _tempDir;
    private readonly RemoteConfig _config;

    public DiscordNotifierTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "melvor2remote_dc_test_" + Guid.NewGuid().ToString("N"));
        _config = new RemoteConfig(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { }
    }

    [Theory]
    [InlineData("https://discord.com/api/webhooks/123456789012345678/AbCdEfGhIjKlMnOpQrStUvWxYz123456", true)]
    [InlineData("https://discordapp.com/api/webhooks/987654321/tok_en-1234", true)]
    [InlineData("https://ptb.discord.com/api/v10/webhooks/111222/secret_token", true)]
    [InlineData("https://canary.discord.com/api/webhooks/111222/secret-token/", true)]
    [InlineData("http://discord.com/api/webhooks/123/abc", false)]
    [InlineData("http://127.0.0.1/api/webhooks/123/abc", false)]
    [InlineData("https://evil.example.com/api/webhooks/123/abc", false)]
    [InlineData("https://discord.com:8443/api/webhooks/123/abc", false)]
    [InlineData("https://discord.com/api/webhooks/123/", false)]
    [InlineData("", false)]
    public void IsValidDiscordWebhookUrl_EnforcesStrictDiscordHttpsOnly(string url, bool expected)
    {
        bool ok = DiscordAlertNotifier.IsValidDiscordWebhookUrl(url, out Uri? normalized);
        Assert.Equal(expected, ok);
        if (expected)
        {
            Assert.NotNull(normalized);
            Assert.Equal("https", normalized!.Scheme);
            Assert.False(normalized.AbsolutePath.EndsWith('/'));
        }
    }

    [Fact]
    public void EvaluateAndEnqueue_IdleDebounceDedupeCooldownAndCategoryFilters()
    {
        var sentPayloads = new List<string>();
        var notifier = new DiscordAlertNotifier(_config, (uri, json, ct) =>
        {
            lock (sentPayloads) sentPayloads.Add(json);
            return Task.FromResult((204, ""));
        });

        _config.Update(c =>
        {
            c.DiscordEnabled = true;
            c.DiscordWebhookUrl = "https://discord.com/api/webhooks/123456789/SecretToken9999";
            c.DiscordNotifyCombat = true;
            c.DiscordNotifyIdle = true;
            c.DiscordNotifyBankFull = true;
            c.DiscordNotifyFarming = true;
        });
        var cfg = _config.Snapshot();

        var idleAlert = new[] { new AlertDto { Id = "idle", Severity = "warn", Title = "角色目前閒置", Detail = "閒置中" } };

        // Debounce: must NOT fire at t=0 or t=4000ms
        Assert.Empty(notifier.EvaluateAndEnqueue("gshon", idleAlert, cfg, 0));
        Assert.Empty(notifier.EvaluateAndEnqueue("gshon", idleAlert, cfg, 4_000));

        // Fires once at t=6500ms
        var q1 = notifier.EvaluateAndEnqueue("gshon", idleAlert, cfg, 6_500);
        Assert.Single(q1, "idle");

        // Does NOT re-fire while still idle
        Assert.Empty(notifier.EvaluateAndEnqueue("gshon", idleAlert, cfg, 10_000));

        // Clears when active at t=15000ms
        Assert.Empty(notifier.EvaluateAndEnqueue("gshon", Array.Empty<AlertDto>(), cfg, 15_000));

        // Even if idle again briefly at t=25000..32000ms, cooldown (60s) suppresses repeat
        Assert.Empty(notifier.EvaluateAndEnqueue("gshon", idleAlert, cfg, 25_000));
        Assert.Empty(notifier.EvaluateAndEnqueue("gshon", idleAlert, cfg, 32_000));

        // Clear and re-trigger after >60s cooldown elapsed since t=6500ms
        Assert.Empty(notifier.EvaluateAndEnqueue("gshon", Array.Empty<AlertDto>(), cfg, 65_000));
        Assert.Empty(notifier.EvaluateAndEnqueue("gshon", idleAlert, cfg, 70_000));
        var q2 = notifier.EvaluateAndEnqueue("gshon", idleAlert, cfg, 76_500);
        Assert.Single(q2, "idle");

        // Combat danger fires immediately without debounce
        var noFood = new[] { new AlertDto { Id = "no_food", Severity = "danger", Title = "食物已耗盡", Detail = "無食物" } };
        Assert.Single(notifier.EvaluateAndEnqueue("gshon", noFood, cfg, 80_000), "no_food");

        // Category filter disables combat alert
        _config.Update(c => c.DiscordNotifyCombat = false);
        Assert.Empty(notifier.EvaluateAndEnqueue("gshon", Array.Empty<AlertDto>(), _config.Snapshot(), 150_000));
        Assert.Empty(notifier.EvaluateAndEnqueue("gshon", noFood, _config.Snapshot(), 151_000));
    }

    [Fact]
    public async Task ServerIntegration_MasksSecretEnforcesAuthAndValidatesWebhook()
    {
        int testCalls = 0;
        var discord = new DiscordAlertNotifier(_config, (uri, json, ct) =>
        {
            Interlocked.Increment(ref testCalls);
            return Task.FromResult((204, ""));
        });
        var auth = new AuthManager(_config);
        var bridge = new MockGameBridge();
        using var server = new RemoteHttpServer(bridge, auth, _config, discord: discord);
        server.Start("127.0.0.1", 0);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };

        var pairRes = await http.PostAsJsonAsync("/api/auth/pair", new { code = auth.CurrentPairingCode });
        string token = (await pairRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        const string validUrl = "https://discord.com/api/webhooks/123456789012345678/SuperSecretWebhookToken3456";

        // View-only mode blocks save_discord_settings with 403
        var blocked = await http.PostAsJsonAsync("/api/command", new CommandRequest
        {
            Action = "save_discord_settings",
            WebhookUrl = validUrl,
            Flag = true
        });
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);

        // Enable controls
        _config.Update(c => c.AllowControls = true);

        // SSRF / non-Discord URL rejected with 400
        var bad = await http.PostAsJsonAsync("/api/command", new CommandRequest
        {
            Action = "save_discord_settings",
            WebhookUrl = "https://evil.example.com/api/webhooks/1/abc",
            Flag = true
        });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        // Valid Discord URL saved -> 200
        var ok = await http.PostAsJsonAsync("/api/command", new CommandRequest
        {
            Action = "save_discord_settings",
            WebhookUrl = validUrl,
            Flag = true,
            NotifyCombat = true,
            NotifyIdle = true,
            NotifyBankFull = false,
            NotifyFarming = true
        });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        // Snapshot exposes masked webhook only (NEVER plaintext secret!)
        string snapText = await http.GetStringAsync("/api/snapshot");
        Assert.DoesNotContain("SuperSecretWebhookToken3456", snapText);
        using var snapDoc = JsonDocument.Parse(snapText);
        string masked = snapDoc.RootElement.GetProperty("discord").GetProperty("maskedWebhook").GetString()!;
        Assert.Contains("••••3456", masked);

        // Verify persisted across reload from disk even when KeepPairedAndControlsOnRestart is false
        var reloaded = new RemoteConfig(_tempDir).Snapshot();
        Assert.True(reloaded.DiscordEnabled);
        Assert.Equal(validUrl, reloaded.DiscordWebhookUrl);
        Assert.False(reloaded.DiscordNotifyBankFull);

        // Test endpoint triggers mock transport and returns 200
        var testRes = await http.PostAsJsonAsync("/api/command", new CommandRequest { Action = "test_discord" });
        Assert.Equal(HttpStatusCode.OK, testRes.StatusCode);
        Assert.Equal(1, testCalls);
    }
}
