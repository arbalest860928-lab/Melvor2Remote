using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Melvor2Remote.Core;
using Melvor2Remote.Server;
using Xunit;

namespace Melvor2Remote.Tests;

public class AuthAndServerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly RemoteConfig _config;
    private readonly AuthManager _auth;
    private readonly MockGameBridge _bridge;
    private readonly RemoteHttpServer _server;
    private readonly HttpClient _http;
    private readonly string _baseUrl;

    public AuthAndServerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "melvor2remote_test_" + Guid.NewGuid().ToString("N"));
        _config = new RemoteConfig(_tempDir);
        _auth = new AuthManager(_config);
        _bridge = new MockGameBridge();
        _server = new RemoteHttpServer(_bridge, _auth, _config);
        _server.Start("127.0.0.1", 0);
        _baseUrl = $"http://127.0.0.1:{_server.Port}";
        _http = new HttpClient { BaseAddress = new Uri(_baseUrl) };
    }

    public void Dispose()
    {
        _http.Dispose();
        _server.Dispose();
        try { Directory.Delete(_tempDir, true); } catch { }
    }

    [Fact]
    public void NetworkDiscovery_EnforcesTailscaleAndLanRules()
    {
        var tailscaleHost = IPAddress.Parse("100.100.1.5");
        Assert.True(NetworkDiscovery.IsTailscaleAddress(tailscaleHost));
        Assert.True(NetworkDiscovery.IsAllowedRemoteIp(IPAddress.Parse("100.64.99.10"), tailscaleHost));
        Assert.False(NetworkDiscovery.IsAllowedRemoteIp(IPAddress.Parse("192.168.1.50"), tailscaleHost));
        Assert.False(NetworkDiscovery.IsAllowedRemoteIp(IPAddress.Parse("8.8.8.8"), tailscaleHost));
        Assert.True(NetworkDiscovery.IsAllowedRemoteIp(IPAddress.Loopback, tailscaleHost));

        var lanHost = IPAddress.Parse("192.168.1.10");
        Assert.True(NetworkDiscovery.IsAllowedRemoteIp(IPAddress.Parse("192.168.1.42"), lanHost));
        Assert.False(NetworkDiscovery.IsAllowedRemoteIp(IPAddress.Parse("192.168.2.42"), lanHost));
        Assert.False(NetworkDiscovery.IsAllowedRemoteIp(IPAddress.Parse("100.64.0.1"), lanHost));
        Assert.False(NetworkDiscovery.IsAllowedRemoteIp(IPAddress.Parse("203.0.113.5"), lanHost));
    }

    [Fact]
    public async Task AppIcons_LinkedByPageAndManifest_ArePngsOfTheDeclaredSize()
    {
        string html = await _http.GetStringAsync("/");
        var manifest = JsonDocument.Parse(await _http.GetStringAsync("/manifest.webmanifest")).RootElement;
        var icons = manifest.GetProperty("icons").EnumerateArray()
            .Select(i => (Src: i.GetProperty("src").GetString()!, Size: i.GetProperty("sizes").GetString()!))
            .Append(("/app-icon-180.png", "180x180"))
            .Append(("/app-icon-32.png", "32x32"));
        Assert.Contains("rel=\"apple-touch-icon\" sizes=\"180x180\" href=\"/app-icon-180.png\"", html);
        Assert.Contains("href=\"/app-icon-32.png\"", html);

        foreach (var (src, size) in icons.Append(("/apple-touch-icon.png", "180x180")))
        {
            var res = await _http.GetAsync(src);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Equal("image/png", res.Content.Headers.ContentType?.MediaType);
            byte[] png = await res.Content.ReadAsByteArrayAsync();
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
            int width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16));
            int height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20));
            Assert.Equal(size, $"{width}x{height}");
        }
    }

    [Fact]
    public async Task AuthFlow_PairRotatePwaTicketBearerAndSignOut()
    {
        // Unauthenticated snapshot -> 401
        var unauth = await _http.GetAsync("/api/snapshot");
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        // Pair using current 6-char code
        string firstCode = _auth.CurrentPairingCode;
        Assert.Equal(6, firstCode.Length);
        var pairRes = await _http.PostAsJsonAsync("/api/auth/pair", new { code = firstCode.ToLowerInvariant(), label = "iPhone" });
        Assert.Equal(HttpStatusCode.OK, pairRes.StatusCode);
        var pairJson = await pairRes.Content.ReadFromJsonAsync<JsonElement>();
        string token = pairJson.GetProperty("token").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(token));

        // Reusing rotated code -> 401
        Assert.NotEqual(firstCode, _auth.CurrentPairingCode);
        var reuseRes = await _http.PostAsJsonAsync("/api/auth/pair", new { code = firstCode, label = "Attacker" });
        Assert.Equal(HttpStatusCode.Unauthorized, reuseRes.StatusCode);

        // Authorized snapshot -> 200
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var snapRes = await _http.GetAsync("/api/snapshot");
        Assert.Equal(HttpStatusCode.OK, snapRes.StatusCode);

        // Request PWA install ticket
        var ticketRes = await _http.PostAsync("/api/auth/pwa-ticket", null);
        Assert.Equal(HttpStatusCode.OK, ticketRes.StatusCode);
        string ticket = (await ticketRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("ticket").GetString()!;

        // Manifest embeds the valid ticket in start_url
        var manifestRes = await _http.GetAsync($"/manifest.webmanifest?ticket={Uri.EscapeDataString(ticket)}");
        Assert.Equal(HttpStatusCode.OK, manifestRes.StatusCode);
        string manifestText = await manifestRes.Content.ReadAsStringAsync();
        Assert.Contains($"/?pwa_ticket={ticket}", manifestText);

        // Exchange PWA ticket once -> 200
        var exch1 = await _http.PostAsJsonAsync("/api/auth/pwa-exchange", new { ticket });
        Assert.Equal(HttpStatusCode.OK, exch1.StatusCode);
        string pwaToken = (await exch1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        Assert.NotEqual(token, pwaToken);

        // Reuse PWA ticket -> 401
        var exch2 = await _http.PostAsJsonAsync("/api/auth/pwa-exchange", new { ticket });
        Assert.Equal(HttpStatusCode.Unauthorized, exch2.StatusCode);

        // Sign out all devices invalidates both tokens
        _auth.SignOutAllDevices();
        var afterRevoke1 = await _http.GetAsync("/api/snapshot");
        Assert.Equal(HttpStatusCode.Unauthorized, afterRevoke1.StatusCode);

        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pwaToken);
        var afterRevoke2 = await _http.GetAsync("/api/snapshot");
        Assert.Equal(HttpStatusCode.Unauthorized, afterRevoke2.StatusCode);
    }

    [Theory]
    [InlineData("https://desktop.tail1a2b.ts.net", "laptop.tail1a2b.ts.net", true)]
    [InlineData("https://desktop.tail1a2b.ts.net", "LAPTOP.tail1a2b.ts.net:443", true)]
    [InlineData("http://desktop.tail1a2b.ts.net", "laptop.tail1a2b.ts.net", false)]
    [InlineData("https://desktop.other.ts.net", "laptop.tail1a2b.ts.net", false)]
    [InlineData("https://tail1a2b.ts.net.evil.com", "laptop.tail1a2b.ts.net", false)]
    [InlineData("https://evil.com", "laptop.tail1a2b.ts.net", false)]
    [InlineData("https://evil.com", "100.100.1.5:17842", false)]
    [InlineData("null", "laptop.tail1a2b.ts.net", false)]
    [InlineData(null, "laptop.tail1a2b.ts.net", false)]
    public async Task OnlyAnotherComputerOfTheSameTailnet_MayReadResponses(string? origin, string host, bool allowed)
    {
        foreach (var method in new[] { HttpMethod.Options, HttpMethod.Get })
        {
            var req = new HttpRequestMessage(method, "/api/ping");
            req.Headers.Host = host;
            if (origin != null) req.Headers.TryAddWithoutValidation("Origin", origin);
            var res = await _http.SendAsync(req);
            Assert.Equal(allowed, res.Headers.TryGetValues("Access-Control-Allow-Origin", out var value));
            if (allowed) Assert.Equal(origin, value!.Single());
        }
    }

    [Fact]
    public async Task Page_CarriesTheIdThatPageJsonAndSnapshotsReport()
    {
        var info = await _http.GetFromJsonAsync<JsonElement>("/page.json");
        string id = info.GetProperty("id").GetString()!;
        Assert.Contains($"<meta name=\"m2r-page\" content=\"{ModVersion.Current} {id}\" />", await _http.GetStringAsync("/"));
        foreach (var file in info.GetProperty("files").EnumerateArray())
            Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync(file.GetString())).StatusCode);

        string token = (await (await _http.PostAsJsonAsync("/api/auth/pair", new { code = _auth.CurrentPairingCode }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var snapshot = await _http.GetFromJsonAsync<JsonElement>("/api/snapshot");
        Assert.Equal(id, snapshot.GetProperty("pageId").GetString());
        Assert.Equal(ModVersion.Current, snapshot.GetProperty("serverVersion").GetString());
    }

    [Fact]
    public async Task Ping_NeedsAPairedPhone()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync("/api/ping")).StatusCode);
        string token = (await (await _http.PostAsJsonAsync("/api/auth/pair", new { code = _auth.CurrentPairingCode }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var body = await _http.GetFromJsonAsync<JsonElement>("/api/ping");
        Assert.Equal(Environment.MachineName, body.GetProperty("computerName").GetString());
    }

    [Fact]
    public async Task ReadOnlyMode_BlocksGameplayMutationsWith403()
    {
        string code = _auth.CurrentPairingCode;
        var pairRes = await _http.PostAsJsonAsync("/api/auth/pair", new { code });
        string token = (await pairRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // AllowControls defaults to false
        var blocked = await _http.PostAsJsonAsync("/api/command", new CommandRequest { Action = "sell_item", ItemId = "ore_copper", Quantity = 1 });
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);

        // Enabling AllowControls permits mutation
        _config.Update(c => c.AllowControls = true);
        var allowed = await _http.PostAsJsonAsync("/api/command", new CommandRequest { Action = "sell_item", ItemId = "ore_copper", Quantity = 1 });
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task Command_RepeatedRequestIdRunsOnlyOnce()
    {
        var pairRes = await _http.PostAsJsonAsync("/api/auth/pair", new { code = _auth.CurrentPairingCode, label = "iPhone" });
        var pairJson = await pairRes.Content.ReadFromJsonAsync<JsonElement>();
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pairJson.GetProperty("token").GetString());
        _config.Update(c => c.AllowControls = true);

        // toggle_auto_slayer flips state on every run, so a second run would answer differently.
        async Task<(HttpStatusCode, string)> Toggle(string id, long ageMs)
        {
            var res = await _http.PostAsJsonAsync("/api/command", new
            {
                action = "toggle_auto_slayer",
                requestId = id,
                clientTimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - ageMs
            });
            var body = await res.Content.ReadFromJsonAsync<JsonElement>();
            return (res.StatusCode, body.TryGetProperty("message", out var m) ? m.GetString()! : "");
        }

        var first = await Toggle("a1", 0);
        Assert.Equal(HttpStatusCode.OK, first.Item1);
        Assert.Equal(first, await Toggle("a1", 0));
        Assert.Equal(first, await Toggle("a1", 60_000)); // late retry still learns the real outcome
        Assert.NotEqual(first, await Toggle("a2", 0));
        Assert.Equal(HttpStatusCode.BadRequest, (await Toggle("a3", 60_000)).Item1);
    }

    [Fact]
    public async Task Command_ResponseCarriesStateAfterTheCommand()
    {
        var pairRes = await _http.PostAsJsonAsync("/api/auth/pair", new { code = _auth.CurrentPairingCode, label = "iPhone" });
        var pairJson = await pairRes.Content.ReadFromJsonAsync<JsonElement>();
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pairJson.GetProperty("token").GetString());
        _config.Update(c => c.AllowControls = true);

        async Task<string?> SkillTargetAfter(object command)
        {
            var res = await _http.PostAsJsonAsync("/api/command", command);
            var body = await res.Content.ReadFromJsonAsync<JsonElement>();
            Assert.True(body.GetProperty("ok").GetBoolean());
            Assert.True(body.GetProperty("snapshot").GetProperty("allowControls").GetBoolean());
            return body.GetProperty("snapshot").GetProperty("activeActivities").EnumerateArray()
                .Single(a => a.GetProperty("kind").GetString() == "skill").GetProperty("targetId").GetString();
        }

        Assert.Equal("iron_helmet", await SkillTargetAfter(new { action = "start_skill", skillId = "smithing", recipeId = "iron_helmet" }));
        Assert.Equal("", await SkillTargetAfter(new { action = "stop" }));
    }

    [Fact]
    public void PersistTokens_StoresOnlySha256HashNotPlaintext()
    {
        _config.Update(c => c.KeepPairedAndControlsOnRestart = true);
        string token = _auth.ExchangePairingCode(_auth.CurrentPairingCode, "Test Phone")!;
        string configText = File.ReadAllText(Path.Combine(_tempDir, "remote-config.json"));

        Assert.DoesNotContain(token, configText);
        Assert.Contains(AuthManager.HashToken(token), configText);
    }

    [Theory]
    [InlineData("100.93.1.2", "100.93.1.2,192.168.1.10", "100.93.1.2")]   // saved choice still there
    [InlineData("192.168.1.10", "100.93.1.2,192.168.1.10", "192.168.1.10")] // LAN choice wins over the Tailscale default
    [InlineData("100.93.1.2", "192.168.1.10", "100.93.1.2")]              // Tailscale still connecting
    [InlineData("100.93.1.2", "100.70.3.4,192.168.1.10", "100.70.3.4")]   // Tailscale address changed
    [InlineData("192.168.1.10", "100.93.1.2,192.168.1.77", "192.168.1.77")] // DHCP gave a new address
    [InlineData("192.168.1.10", "127.0.0.1", "192.168.1.10")]             // no network yet
    [InlineData("127.0.0.1", "100.93.1.2,192.168.1.10", "100.93.1.2")]    // never keep loopback
    [InlineData("", "100.93.1.2,192.168.1.10", "100.93.1.2")]             // nothing saved
    public void ResolveStartIp_KeepsTheSavedNetwork(string saved, string available, string expected)
    {
        var endpoints = available.Split(',')
            .Select(ip => new NetworkEndpointOption(ip, ip, NetworkDiscovery.IsTailscaleAddress(IPAddress.Parse(ip)), "nic"))
            .ToList();
        Assert.Equal(expected, NetworkDiscovery.ResolveStartIp(saved, endpoints));
    }

    [Fact]
    public async Task Restart_KeepsPairedPhoneControlsAndQrAddress()
    {
        _config.Update(c =>
        {
            c.KeepPairedAndControlsOnRestart = true;
            c.AllowControls = true;
            c.SelectedInterfaceIp = "100.93.1.2";
        });
        string token = _auth.ExchangePairingCode(_auth.CurrentPairingCode, "Phone")!;
        _server.Stop();

        // Same steps as a game restart: everything is rebuilt from the file on disk.
        var config = new RemoteConfig(_tempDir);
        var auth = new AuthManager(config);
        using var server = new RemoteHttpServer(_bridge, auth, config);
        var bootEndpoints = new List<NetworkEndpointOption> { new("192.168.1.10", "LAN", false, "nic") }; // Tailscale not up yet
        server.Start(NetworkDiscovery.ResolveStartIp(config.Snapshot().SelectedInterfaceIp, bootEndpoints), 0);

        Assert.StartsWith($"http://100.93.1.2:{server.Port}/?pair=", server.GetPairingUrl());
        Assert.True(config.Snapshot().AllowControls);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/snapshot")).StatusCode);
    }
}
