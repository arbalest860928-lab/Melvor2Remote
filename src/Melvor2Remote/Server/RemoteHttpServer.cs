using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using Melvor2Remote.Core;

namespace Melvor2Remote.Server;

/// <summary>
/// Lightweight async HTTP/1.1 server built directly on TcpListener so Windows players
/// never need Administrator rights or netsh urlacl reservations.
/// Enforces remote IP filtering matching the selected interface (Tailscale or LAN).
/// </summary>
public sealed class RemoteHttpServer : IDisposable
{
    private readonly IGameBridge _bridge;
    private readonly AuthManager _auth;
    private readonly RemoteConfig _config;
    private readonly CommandDeduplicator _commands = new();
    private readonly DiscordAlertNotifier _discord;
    private readonly UpdateChecker? _updates;
    private readonly Action<string> _log;

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private IPAddress? _allowedInterfaceIp;
    private int _port;
    /// <summary>By local port; see <see cref="TailscaleServe"/>.</summary>
    private IReadOnlyDictionary<int, string> _httpsUrls = new Dictionary<int, string>();
    private readonly object _stateLock = new();

    private readonly byte[] _indexHtml;
    private readonly byte[] _stylesCss;
    private readonly byte[] _appJs;
    private readonly byte[] _serviceWorkerJs;
    private readonly byte[] _pageJson;
    /// <summary>Changes whenever a file of the page does, also between two builds with the same version number.</summary>
    private readonly string _pageId;
    private readonly Dictionary<string, byte[]> _appIcons;

    public bool IsRunning { get { lock (_stateLock) return _listener != null; } }
    public int Port { get { lock (_stateLock) return _port; } }
    public string BoundIp { get { lock (_stateLock) return _allowedInterfaceIp?.ToString() ?? "127.0.0.1"; } }

    public event Action? StateChanged;

    public RemoteHttpServer(IGameBridge bridge, AuthManager auth, RemoteConfig config, Action<string>? log = null, DiscordAlertNotifier? discord = null, UpdateChecker? updates = null)
    {
        _bridge = bridge;
        _auth = auth;
        _config = config;
        _log = log ?? (_ => { });
        _discord = discord ?? new DiscordAlertNotifier(config, log: _log);
        _updates = updates;

        _indexHtml = LoadEmbeddedResource("Melvor2Remote.WebUI.index.html");
        _stylesCss = LoadEmbeddedResource("Melvor2Remote.WebUI.styles.css");
        _appJs = LoadEmbeddedResource("Melvor2Remote.WebUI.app.js");
        _serviceWorkerJs = LoadEmbeddedResource("Melvor2Remote.WebUI.sw.js");
        // iOS ignores SVG touch icons, so every icon is served as PNG.
        _appIcons = new[] { 32, 180, 192, 512 }.ToDictionary(
            size => $"/app-icon-{size}.png",
            size => LoadEmbeddedResource($"Melvor2Remote.WebUI.icons.app-icon-{size}.png"));

        var files = new[] { _indexHtml, _stylesCss, _appJs, _serviceWorkerJs, _appIcons["/app-icon-180.png"] };
        _pageId = Convert.ToHexString(SHA256.HashData(files.SelectMany(SHA256.HashData).ToArray()))[..12].ToLowerInvariant();
        _pageJson = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            version = ModVersion.Current,
            id = _pageId,
            files = new[] { "/", "/styles.css", "/app.js", "/app-icon-180.png" }
        }, RemoteJson.Options));
        _indexHtml = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(_indexHtml)
            .Replace("{{version}}", ModVersion.Current).Replace("{{pageId}}", _pageId));
        _appIcons["/apple-touch-icon.png"] = _appIcons["/app-icon-180.png"];
    }

    /// <summary>
    /// The address for the phone. With Tailscale chosen and "tailscale serve" set up, that is the HTTPS one:
    /// only from there can the page keep a copy of itself and switch between devices.
    /// </summary>
    public string GetBaseUrl()
    {
        lock (_stateLock)
        {
            if (_allowedInterfaceIp != null && NetworkDiscovery.IsTailscaleAddress(_allowedInterfaceIp) &&
                _httpsUrls.TryGetValue(_port, out string? https)) return https;
        }
        return $"http://{BoundIp}:{Port}/";
    }

    public string GetPairingUrl() => $"{GetBaseUrl()}?pair={_auth.CurrentPairingCode}";

    /// <summary>Looks up the HTTPS address again and raises <see cref="StateChanged"/> if it is another one.</summary>
    public async Task CheckHttpsAddressAsync(Func<Task<IReadOnlyDictionary<int, string>>>? read = null)
    {
        string before = GetBaseUrl();
        var urls = await Task.Run(read ?? TailscaleServe.ReadAsync).ConfigureAwait(false);
        lock (_stateLock) _httpsUrls = urls;
        if (GetBaseUrl() != before) StateChanged?.Invoke();
    }

    public void Start(string interfaceIp, int port = 17842)
    {
        lock (_stateLock)
        {
            if (_listener != null) StopInternal();

            if (!IPAddress.TryParse(interfaceIp, out IPAddress? parsedIp))
                parsedIp = IPAddress.Loopback;

            var listener = new TcpListener(IPAddress.Any, port);
            listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            listener.Start(64);

            _listener = listener;
            _allowedInterfaceIp = parsedIp;
            _port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _cts = new CancellationTokenSource();

            var token = _cts.Token;
            _ = Task.Run(() => AcceptLoopAsync(listener, token), token);
            _log($"Server started on http://{parsedIp}:{_port}/");
        }
        StateChanged?.Invoke();
    }

    public void Stop()
    {
        lock (_stateLock)
        {
            StopInternal();
        }
        StateChanged?.Invoke();
    }

    private void StopInternal()
    {
        if (_cts != null)
        {
            try { _cts.Cancel(); } catch { }
            _cts.Dispose();
            _cts = null;
        }
        if (_listener != null)
        {
            try { _listener.Stop(); } catch { }
            _listener = null;
            _log("Server stopped.");
        }
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { if (ct.IsCancellationRequested) break; continue; }

            _ = Task.Run(() => HandleClientAsync(client, ct), ct);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            client.ReceiveTimeout = 10_000;
            client.SendTimeout = 10_000;

            var remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
            IPAddress? allowedIp;
            lock (_stateLock) allowedIp = _allowedInterfaceIp;

            if (remoteIp == null || !NetworkDiscovery.IsAllowedRemoteIp(remoteIp, allowedIp))
            {
                return;
            }

            using var stream = client.GetStream();
            var req = await ReadHttpRequestAsync(stream, ct).ConfigureAwait(false);
            if (req == null) return;

            try
            {
                await RouteRequestAsync(stream, req, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log($"HTTP error on {req.Method} {req.Path}: {ex.Message}");
                await WriteJsonAsync(new ResponseTarget(stream, null), 500, CommandResult.Fail("Internal server error."), ct).ConfigureAwait(false);
            }
        }
    }

    private async Task RouteRequestAsync(Stream client, ParsedRequest req, CancellationToken ct)
    {
        string path = req.Path;
        var stream = new ResponseTarget(client, NetworkDiscovery.CrossComputerOrigin(
            req.Headers.GetValueOrDefault("origin"), req.Headers.GetValueOrDefault("host")));

        if (req.Method == "OPTIONS")
        {
            await WriteResponseAsync(stream, 204, "text/plain", Array.Empty<byte>(), new[]
            {
                "Access-Control-Allow-Methods: GET, POST",
                "Access-Control-Allow-Headers: Authorization, Content-Type",
                "Access-Control-Max-Age: 7200"
            }, ct).ConfigureAwait(false);
            return;
        }

        // Static public assets (no auth required so browser & iOS Home Screen can bootstrap).
        if (req.Method == "GET" && (path == "/" || path == "/index.html"))
        {
            await WriteResponseAsync(stream, 200, "text/html; charset=utf-8", _indexHtml,
                new[] { "Cache-Control: no-store" }, ct).ConfigureAwait(false);
            return;
        }
        if (req.Method == "GET" && path == "/styles.css")
        {
            await WriteResponseAsync(stream, 200, "text/css; charset=utf-8", _stylesCss,
                new[] { "Cache-Control: no-store" }, ct).ConfigureAwait(false);
            return;
        }
        if (req.Method == "GET" && path == "/app.js")
        {
            await WriteResponseAsync(stream, 200, "application/javascript; charset=utf-8", _appJs,
                new[] { "Cache-Control: no-store" }, ct).ConfigureAwait(false);
            return;
        }
        // What the page is made of, for the copy that sw.js keeps on the phone.
        if (req.Method == "GET" && path == "/page.json")
        {
            await WriteResponseAsync(stream, 200, "application/json; charset=utf-8", _pageJson,
                new[] { "Cache-Control: no-store" }, ct).ConfigureAwait(false);
            return;
        }
        if (req.Method == "GET" && path == "/sw.js")
        {
            await WriteResponseAsync(stream, 200, "application/javascript; charset=utf-8", _serviceWorkerJs,
                new[] { "Cache-Control: no-store" }, ct).ConfigureAwait(false);
            return;
        }
        if (req.Method == "GET" && _appIcons.TryGetValue(path, out var appIcon))
        {
            await WriteResponseAsync(stream, 200, "image/png", appIcon,
                new[] { "Cache-Control: public, max-age=86400" }, ct).ConfigureAwait(false);
            return;
        }
        if (req.Method == "GET" && path == "/manifest.webmanifest")
        {
            string? ticket = req.Query.TryGetValue("ticket", out var t) ? t : null;
            bool validTicket = _auth.IsValidPwaTicket(ticket);
            string startUrl = validTicket ? $"/?pwa_ticket={Uri.EscapeDataString(ticket!)}" : "/";
            var manifest = new
            {
                name = "Melvor2Remote",
                short_name = "Melvor2",
                start_url = startUrl,
                scope = "/",
                display = "standalone",
                background_color = "#151413",
                theme_color = "#151413",
                icons = new[]
                {
                    new { src = "/app-icon-192.png", sizes = "192x192", type = "image/png", purpose = "any" },
                    new { src = "/app-icon-512.png", sizes = "512x512", type = "image/png", purpose = "any" }
                }
            };
            byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(manifest, RemoteJson.Options));
            await WriteResponseAsync(stream, 200, "application/manifest+json; charset=utf-8", bytes,
                new[] { "Cache-Control: no-store" }, ct).ConfigureAwait(false);
            return;
        }

        // Auth endpoints
        if (req.Method == "POST" && path == "/api/auth/pair")
        {
            var body = DeserializeBody<PairRequest>(req.Body);
            string? token = _auth.ExchangePairingCode(body?.Code, body?.Label ?? "Phone");
            if (token == null)
            {
                await WriteJsonAsync(stream, 401, CommandResult.Fail("Invalid or expired pairing code."), ct).ConfigureAwait(false);
                return;
            }
            StateChanged?.Invoke(); // Code rotated on UI
            await WriteJsonAsync(stream, 200, new { ok = true, token, computerName = Environment.MachineName }, ct).ConfigureAwait(false);
            return;
        }

        if (req.Method == "POST" && path == "/api/auth/pwa-exchange")
        {
            var body = DeserializeBody<PwaTicketRequest>(req.Body);
            string? token = _auth.ExchangePwaTicket(body?.Ticket, "Home Screen App");
            if (token == null)
            {
                await WriteJsonAsync(stream, 401, CommandResult.Fail("Install ticket expired or already used."), ct).ConfigureAwait(false);
                return;
            }
            await WriteJsonAsync(stream, 200, new { ok = true, token, computerName = Environment.MachineName }, ct).ConfigureAwait(false);
            return;
        }

        // Icons are requested via <img>, so allow either Bearer token or valid ?token= query param.
        if (req.Method == "GET" && path.StartsWith("/api/icon/", StringComparison.Ordinal))
        {
            string? token = ExtractToken(req, allowQuery: true);
            if (!_auth.ValidateBearerToken(token))
            {
                await WriteJsonAsync(stream, 401, CommandResult.Fail("Unauthorized"), ct).ConfigureAwait(false);
                return;
            }
            string key = Uri.UnescapeDataString(path["/api/icon/".Length..]);
            var icon = _bridge.GetIcon(key);
            if (icon == null)
            {
                await WriteResponseAsync(stream, 404, "text/plain", Encoding.UTF8.GetBytes("Not found"), null, ct).ConfigureAwait(false);
                return;
            }
            if (req.Headers.TryGetValue("if-none-match", out string? inm) && inm == icon.Value.ETag)
            {
                await WriteResponseAsync(stream, 304, icon.Value.ContentType, Array.Empty<byte>(),
                    new[] { $"ETag: {icon.Value.ETag}", "Cache-Control: private, max-age=86400" }, ct).ConfigureAwait(false);
                return;
            }
            await WriteResponseAsync(stream, 200, icon.Value.ContentType, icon.Value.Bytes,
                new[] { $"ETag: {icon.Value.ETag}", "Cache-Control: private, max-age=86400" }, ct).ConfigureAwait(false);
            return;
        }

        // All remaining /api/* routes strictly require Bearer Authorization header.
        if (!path.StartsWith("/api/", StringComparison.Ordinal))
        {
            await WriteResponseAsync(stream, 404, "text/plain", Encoding.UTF8.GetBytes("Not found"), null, ct).ConfigureAwait(false);
            return;
        }

        string? bearer = ExtractToken(req, allowQuery: false);
        if (!_auth.ValidateBearerToken(bearer))
        {
            await WriteJsonAsync(stream, 401, CommandResult.Fail("Unauthorized"), ct).ConfigureAwait(false);
            return;
        }

        if (req.Method == "POST" && path == "/api/auth/pwa-ticket")
        {
            string ticket = _auth.CreatePwaInstallTicket(300);
            await WriteJsonAsync(stream, 200, new { ok = true, ticket }, ct).ConfigureAwait(false);
            return;
        }

        // Lets the phone see which of its computers are on, without the cost of a snapshot.
        if (req.Method == "GET" && path == "/api/ping")
        {
            await WriteJsonAsync(stream, 200, new { ok = true, computerName = Environment.MachineName }, ct).ConfigureAwait(false);
            return;
        }

        if (req.Method == "GET" && path == "/api/snapshot")
        {
            await WriteJsonAsync(stream, 200, BuildSnapshot(req), ct).ConfigureAwait(false);
            return;
        }

        if (req.Method == "GET" && path == "/api/skills")
        {
            await WriteJsonAsync(stream, 200, _bridge.GetSkillsSnapshot(), ct).ConfigureAwait(false);
            return;
        }

        if (req.Method == "GET" && path == "/api/bank")
        {
            await WriteJsonAsync(stream, 200, _bridge.GetBankSnapshot(), ct).ConfigureAwait(false);
            return;
        }

        if (req.Method == "GET" && path == "/api/shop")
        {
            await WriteJsonAsync(stream, 200, _bridge.GetShopSnapshot(), ct).ConfigureAwait(false);
            return;
        }

        if (req.Method == "GET" && path == "/api/quests")
        {
            await WriteJsonAsync(stream, 200, _bridge.GetQuestsSnapshot(), ct).ConfigureAwait(false);
            return;
        }

        if (req.Method == "GET" && path == "/api/completion")
        {
            await WriteJsonAsync(stream, 200, _bridge.GetCompletionSnapshot(), ct).ConfigureAwait(false);
            return;
        }

        if (req.Method == "GET" && path == "/api/astrology/nodes")
        {
            string constellationId = req.Query.TryGetValue("id", out var cid) ? cid : "";
            await WriteJsonAsync(stream, 200, _bridge.GetConstellationNodes(constellationId), ct).ConfigureAwait(false);
            return;
        }

        if (req.Method == "GET" && path == "/api/gear/skill")
        {
            string skillId = req.Query.TryGetValue("id", out var kid) ? kid : "";
            await WriteJsonAsync(stream, 200, _bridge.GetSkillGear(skillId), ct).ConfigureAwait(false);
            return;
        }

        if (req.Method == "GET" && path == "/api/gear/slot")
        {
            string slotId = req.Query.TryGetValue("id", out var sid) ? sid : "";
            await WriteJsonAsync(stream, 200, _bridge.GetGearSlotDetail(slotId), ct).ConfigureAwait(false);
            return;
        }

        if (req.Method == "POST" && path == "/api/command")
        {
            var cmd = DeserializeBody<CommandRequest>(req.Body);
            if (cmd == null || string.IsNullOrWhiteSpace(cmd.Action))
            {
                await WriteJsonAsync(stream, 400, CommandResult.Fail("Missing command action."), ct).ConfigureAwait(false);
                return;
            }

            // Read-only preference updates are allowed even when AllowControls is off?
            // Keep strict: gate ALL gameplay & notification mutations behind AllowControls.
            bool isViewPreferenceOnly = cmd.Action is "gains_window" or "gains_reset";
            if (!isViewPreferenceOnly && !_config.Snapshot().AllowControls)
            {
                await WriteJsonAsync(stream, 403, CommandResult.Fail("Controls are disabled on PC (view-only mode)."), ct).ConfigureAwait(false);
                return;
            }

            if (cmd.RequestId is { Length: > 64 })
            {
                await WriteJsonAsync(stream, 400, CommandResult.Fail("Invalid request id."), ct).ConfigureAwait(false);
                return;
            }

            // A retry of a command that already ran gets the original result, even if its timestamp is stale by now.
            if (_commands.TryGetCompleted(cmd.RequestId, out var earlier))
            {
                await WriteCommandResultAsync(stream, req, earlier, ct).ConfigureAwait(false);
                return;
            }

            // Reject stale commands older than 15 seconds if client sends a timestamp.
            if (cmd.ClientTimestampMs.HasValue)
            {
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (Math.Abs(nowMs - cmd.ClientTimestampMs.Value) > 15_000)
                {
                    await WriteJsonAsync(stream, 400, CommandResult.Fail("Command expired."), ct).ConfigureAwait(false);
                    return;
                }
            }

            if (ExtraContent.IsFeatureCommand(cmd) && _config.Snapshot().ExtraContentLevel is not ExtraContent.Features)
            {
                await WriteJsonAsync(stream, 400, CommandResult.Fail("請先在「更多」將模組額外內容設為 Lv.2 (Set Extra mod content to Lv.2 under More first)"), ct).ConfigureAwait(false);
                return;
            }

            if (cmd.Action == "save_discord_settings")
            {
                string? newUrl = null;
                if (!cmd.ClearWebhook && !string.IsNullOrWhiteSpace(cmd.WebhookUrl))
                {
                    if (!DiscordAlertNotifier.IsValidDiscordWebhookUrl(cmd.WebhookUrl, out Uri? normalized) || normalized == null)
                    {
                        await WriteJsonAsync(stream, 400, CommandResult.Fail("無效的 Discord Webhook 網址（需為 https://discord.com/api/webhooks/...）"), ct).ConfigureAwait(false);
                        return;
                    }
                    newUrl = normalized.ToString();
                }

                _config.Update(c =>
                {
                    if (cmd.ClearWebhook)
                    {
                        c.DiscordWebhookUrl = "";
                        c.DiscordEnabled = false;
                    }
                    else if (newUrl != null)
                    {
                        c.DiscordWebhookUrl = newUrl;
                    }

                    bool hasValid = DiscordAlertNotifier.IsValidDiscordWebhookUrl(c.DiscordWebhookUrl, out _);
                    c.DiscordEnabled = !cmd.ClearWebhook && hasValid && cmd.Flag;
                    c.DiscordNotifyCombat = cmd.NotifyCombat;
                    c.DiscordNotifyIdle = cmd.NotifyIdle;
                    c.DiscordNotifyBankFull = cmd.NotifyBankFull;
                    c.DiscordNotifyFarming = cmd.NotifyFarming;
                });

                StateChanged?.Invoke();
                string msg = cmd.ClearWebhook ? "已清除 Discord Webhook" : "已儲存 Discord 通知設定";
                await WriteJsonAsync(stream, 200, CommandResult.Success(msg, DiscordAlertNotifier.BuildSettingsDto(_config.Snapshot())), ct).ConfigureAwait(false);
                return;
            }

            if (cmd.Action == "test_discord")
            {
                var snap = _bridge.GetSnapshot(60);
                bool zh = string.IsNullOrEmpty(snap.Locale) || snap.Locale.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
                string charName = string.IsNullOrWhiteSpace(snap.CharacterName) ? "Melvor2" : snap.CharacterName;
                var testRes = await _discord.SendTestAsync(cmd.WebhookUrl, charName, zh, ct).ConfigureAwait(false);
                await WriteJsonAsync(stream, testRes.Ok ? 200 : 400, testRes, ct).ConfigureAwait(false);
                return;
            }

            CommandResult res;
            try
            {
                res = _commands.Execute(cmd.RequestId, () => _bridge.ExecuteCommand(cmd));
            }
            catch (TimeoutException)
            {
                await WriteJsonAsync(stream, 503, CommandResult.Fail(
                    "遊戲沒有回應，這次操作已取消，請稍後再試 (Game not responding; action cancelled)"), ct).ConfigureAwait(false);
                return;
            }
            await WriteCommandResultAsync(stream, req, res, ct).ConfigureAwait(false);
            return;
        }

        await WriteJsonAsync(stream, 404, CommandResult.Fail("Unknown endpoint."), ct).ConfigureAwait(false);
    }

    private RemoteSnapshot BuildSnapshot(ParsedRequest req)
    {
        var cfgSnap = _config.Snapshot();
        int win = cfgSnap.GainsWindowMinutes;
        if (req.Query.TryGetValue("window", out var wStr) && int.TryParse(wStr, out int parsed))
            win = Math.Clamp(parsed, 1, 1440);
        var snap = _bridge.GetSnapshot(win);
        snap.AllowControls = cfgSnap.AllowControls;
        snap.ComputerName = Environment.MachineName;
        snap.PageId = _pageId;
        snap.Discord = DiscordAlertNotifier.BuildSettingsDto(cfgSnap);
        ExtraContent.Apply(snap, cfgSnap.ExtraContentLevel ?? ExtraContent.DefaultLevel);
        // About the mod itself, not extra content in the game, so it shows on every level.
        if (_updates?.Available is { } update)
            snap.Alerts.Insert(0, UpdateChecker.ToAlert(update, snap.Locale.StartsWith("zh", StringComparison.OrdinalIgnoreCase)));
        return snap;
    }

    /// <summary>
    /// Sends the state after the command along with its result, so the page can show the effect
    /// without another round trip.
    /// </summary>
    private async Task WriteCommandResultAsync(ResponseTarget stream, ParsedRequest req, CommandResult res, CancellationToken ct)
    {
        RemoteSnapshot? snapshot = null;
        try
        {
            snapshot = BuildSnapshot(req);
        }
        catch (Exception ex)
        {
            // The command itself is done: report that, and let the page fetch the state on its own.
            _log($"No snapshot after command: {ex.Message}");
        }
        await WriteJsonAsync(stream, res.Ok ? 200 : 400,
            new { res.Ok, res.Message, res.Error, res.Data, snapshot }, ct).ConfigureAwait(false);
    }

    private static string? ExtractToken(ParsedRequest req, bool allowQuery)
    {
        if (req.Headers.TryGetValue("authorization", out string? auth) &&
            auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return auth["Bearer ".Length..].Trim();
        }
        if (allowQuery && req.Query.TryGetValue("token", out string? qt))
            return qt;
        return null;
    }

    private static T? DeserializeBody<T>(byte[] body)
    {
        if (body.Length == 0) return default;
        try { return JsonSerializer.Deserialize<T>(body, RemoteJson.Options); }
        catch { return default; }
    }

    private static async Task WriteJsonAsync(ResponseTarget stream, int status, object payload, CancellationToken ct)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, RemoteJson.Options));
        await WriteResponseAsync(stream, status, "application/json; charset=utf-8", bytes,
            new[] { "Cache-Control: no-store" }, ct).ConfigureAwait(false);
    }

    private static async Task WriteResponseAsync(
        ResponseTarget target,
        int status,
        string contentType,
        byte[] body,
        string[]? extraHeaders,
        CancellationToken ct)
    {
        string reason = status switch
        {
            200 => "OK",
            204 => "No Content",
            304 => "Not Modified",
            400 => "Bad Request",
            401 => "Unauthorized",
            403 => "Forbidden",
            404 => "Not Found",
            _ => "Error"
        };

        var sb = new StringBuilder();
        sb.Append($"HTTP/1.1 {status} {reason}\r\n");
        sb.Append($"Content-Type: {contentType}\r\n");
        sb.Append($"Content-Length: {body.Length}\r\n");
        sb.Append("X-Content-Type-Options: nosniff\r\n");
        sb.Append("Connection: close\r\n");
        if (target.AllowedOrigin != null)
            sb.Append($"Access-Control-Allow-Origin: {target.AllowedOrigin}\r\nVary: Origin\r\n");
        if (extraHeaders != null)
            foreach (var h in extraHeaders) sb.Append(h).Append("\r\n");
        sb.Append("\r\n");

        byte[] headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
        await target.Stream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
        if (body.Length > 0)
            await target.Stream.WriteAsync(body, ct).ConfigureAwait(false);
        await target.Stream.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Where a response goes, and the origin of the other computer's page allowed to read it, if any.</summary>
    private sealed record ResponseTarget(Stream Stream, string? AllowedOrigin);

    private sealed record ParsedRequest(
        string Method,
        string Path,
        Dictionary<string, string> Query,
        Dictionary<string, string> Headers,
        byte[] Body);

    private static async Task<ParsedRequest?> ReadHttpRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var ms = new MemoryStream();
        int headerEnd = -1;

        while (ms.Length < 64 * 1024)
        {
            int read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read <= 0) return null;
            ms.Write(buffer, 0, read);
            byte[] data = ms.GetBuffer();
            int len = (int)ms.Length;
            headerEnd = IndexOfHeaderEnd(data, len);
            if (headerEnd >= 0) break;
        }
        if (headerEnd < 0) return null;

        byte[] raw = ms.ToArray();
        string headerText = Encoding.ASCII.GetString(raw, 0, headerEnd);
        string[] lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return null;

        string[] reqLine = lines[0].Split(' ');
        if (reqLine.Length < 2) return null;
        string method = reqLine[0].ToUpperInvariant();
        string target = reqLine[1];

        string path = target;
        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int qIdx = target.IndexOf('?');
        if (qIdx >= 0)
        {
            path = target[..qIdx];
            var parsed = HttpUtility.ParseQueryString(target[(qIdx + 1)..]);
            foreach (string? k in parsed.AllKeys)
                if (k != null) query[k] = parsed[k] ?? "";
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon <= 0) continue;
            string name = lines[i][..colon].Trim().ToLowerInvariant();
            string val = lines[i][(colon + 1)..].Trim();
            headers[name] = val;
        }

        byte[] body;
        int bodyOffset = headerEnd + 4;
        int alreadyHave = Math.Max(0, raw.Length - bodyOffset);
        bool isChunked = headers.TryGetValue("transfer-encoding", out string? te) &&
                         te.Contains("chunked", StringComparison.OrdinalIgnoreCase);

        if (isChunked)
        {
            body = await ReadChunkedBodyAsync(stream, raw, bodyOffset, alreadyHave, 256 * 1024, ct).ConfigureAwait(false);
        }
        else
        {
            int contentLength = 0;
            if (headers.TryGetValue("content-length", out string? clStr))
                int.TryParse(clStr, out contentLength);
            contentLength = Math.Clamp(contentLength, 0, 256 * 1024);

            body = new byte[contentLength];
            if (alreadyHave > 0)
                Array.Copy(raw, bodyOffset, body, 0, Math.Min(alreadyHave, contentLength));

            int remaining = contentLength - Math.Min(alreadyHave, contentLength);
            int pos = Math.Min(alreadyHave, contentLength);
            while (remaining > 0)
            {
                int r = await stream.ReadAsync(body.AsMemory(pos, remaining), ct).ConfigureAwait(false);
                if (r <= 0) break;
                pos += r;
                remaining -= r;
            }
        }

        return new ParsedRequest(method, path, query, headers, body);
    }

    private static async Task<byte[]> ReadChunkedBodyAsync(
        NetworkStream stream, byte[] initialRaw, int initialOffset, int initialLen, int maxBytes, CancellationToken ct)
    {
        var buf = new List<byte>(Math.Max(initialLen, 1024));
        for (int i = 0; i < initialLen; i++) buf.Add(initialRaw[initialOffset + i]);

        var readTmp = new byte[4096];
        async Task<bool> FillMoreAsync()
        {
            int r = await stream.ReadAsync(readTmp, ct).ConfigureAwait(false);
            if (r <= 0) return false;
            for (int i = 0; i < r; i++) buf.Add(readTmp[i]);
            return true;
        }

        using var outMs = new MemoryStream();
        int cursor = 0;
        while (outMs.Length <= maxBytes)
        {
            int lineEnd = -1;
            while (true)
            {
                for (int i = cursor; i <= buf.Count - 2; i++)
                {
                    if (buf[i] == '\r' && buf[i + 1] == '\n') { lineEnd = i; break; }
                }
                if (lineEnd >= 0) break;
                if (!await FillMoreAsync().ConfigureAwait(false)) return outMs.ToArray();
            }

            string sizeLine = Encoding.ASCII.GetString(buf.GetRange(cursor, lineEnd - cursor).ToArray());
            cursor = lineEnd + 2;
            int semi = sizeLine.IndexOf(';');
            if (semi >= 0) sizeLine = sizeLine[..semi];
            if (!int.TryParse(sizeLine.Trim(), System.Globalization.NumberStyles.HexNumber, null, out int chunkSize) || chunkSize <= 0)
                break;

            while (buf.Count - cursor < chunkSize + 2)
            {
                if (!await FillMoreAsync().ConfigureAwait(false)) break;
            }

            int take = Math.Min(chunkSize, Math.Max(0, buf.Count - cursor));
            int allowed = Math.Min(take, maxBytes - (int)outMs.Length);
            if (allowed > 0)
                outMs.Write(buf.GetRange(cursor, allowed).ToArray(), 0, allowed);
            cursor += take;
            if (cursor + 2 <= buf.Count && buf[cursor] == '\r' && buf[cursor + 1] == '\n')
                cursor += 2;
        }
        return outMs.ToArray();
    }

    private static int IndexOfHeaderEnd(byte[] data, int len)
    {
        for (int i = 0; i <= len - 4; i++)
        {
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                return i;
        }
        return -1;
    }

    private static byte[] LoadEmbeddedResource(string name)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(name);
        if (stream == null) return Encoding.UTF8.GetBytes($"/* Missing embedded resource: {name} */");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    public void Dispose() => Stop();

    private sealed class PairRequest { public string? Code { get; set; } public string? Label { get; set; } }
    private sealed class PwaTicketRequest { public string? Ticket { get; set; } }
}
