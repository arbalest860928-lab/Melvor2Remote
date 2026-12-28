using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Melvor2Remote.Core;

/// <summary>
/// Pure-C# background alert monitor and Discord Webhook sender.
/// Uses strict Discord host validation, edge-triggered deduplication, idle debouncing,
/// and per-alert cooldowns so closed mobile pages still receive timely push notifications
/// without spamming.
/// </summary>
public sealed class DiscordAlertNotifier
{
    public const long IdleDebounceMs = 6_000;
    public const long AlertCooldownMs = 60_000;

    private static readonly HashSet<string> AllowedHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "discord.com",
        "discordapp.com",
        "ptb.discord.com",
        "canary.discord.com"
    };

    private static readonly Regex WebhookPathRegex = new(
        @"^/api(/v\d+)?/webhooks/(\d+)/([A-Za-z0-9_\-]+)/?$",
        RegexOptions.Compiled);

    private static readonly HttpClient SharedHttp = new()
    {
        Timeout = TimeSpan.FromSeconds(8)
    };

    private readonly RemoteConfig _config;
    private readonly Func<Uri, string, CancellationToken, Task<(int StatusCode, string Body)>> _transport;
    private readonly Action<string> _log;

    private readonly object _lock = new();
    private string _trackedCharacter = "";
    private readonly HashSet<string> _activeAlertIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _lastSentByAlertId = new(StringComparer.Ordinal);
    private long? _idleFirstSeenMs;

    public DiscordAlertNotifier(
        RemoteConfig config,
        Func<Uri, string, CancellationToken, Task<(int StatusCode, string Body)>>? transport = null,
        Action<string>? log = null)
    {
        _config = config;
        _transport = transport ?? DefaultPostAsync;
        _log = log ?? (_ => { });
    }

    public static bool IsValidDiscordWebhookUrl(string? rawUrl, out Uri? normalizedUri)
    {
        normalizedUri = null;
        if (string.IsNullOrWhiteSpace(rawUrl)) return false;

        string trimmed = rawUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        if (!uri.IsDefaultPort) return false;
        if (!AllowedHosts.Contains(uri.Host)) return false;
        if (!WebhookPathRegex.IsMatch(uri.AbsolutePath)) return false;

        string cleanPath = uri.AbsolutePath.TrimEnd('/');
        normalizedUri = new Uri($"https://{uri.Host.ToLowerInvariant()}{cleanPath}", UriKind.Absolute);
        return true;
    }

    public static string MaskWebhookUrl(string? rawUrl)
    {
        if (!IsValidDiscordWebhookUrl(rawUrl, out Uri? uri) || uri == null) return "";
        var match = WebhookPathRegex.Match(uri.AbsolutePath);
        if (!match.Success) return "";
        string token = match.Groups[3].Value;
        string tail = token.Length >= 4 ? token[^4..] : token;
        return $"https://discord.com/api/webhooks/.../••••{tail}";
    }

    public static DiscordSettingsDto BuildSettingsDto(RemoteConfigData cfg)
    {
        bool hasValid = IsValidDiscordWebhookUrl(cfg.DiscordWebhookUrl, out _);
        return new DiscordSettingsDto
        {
            Enabled = hasValid && cfg.DiscordEnabled,
            HasWebhook = hasValid,
            MaskedWebhook = hasValid ? MaskWebhookUrl(cfg.DiscordWebhookUrl) : "",
            NotifyCombat = cfg.DiscordNotifyCombat,
            NotifyIdle = cfg.DiscordNotifyIdle,
            NotifyBankFull = cfg.DiscordNotifyBankFull,
            NotifyFarming = cfg.DiscordNotifyFarming
        };
    }

    public void ResetState()
    {
        lock (_lock)
        {
            _trackedCharacter = "";
            _activeAlertIds.Clear();
            _lastSentByAlertId.Clear();
            _idleFirstSeenMs = null;
        }
    }

    /// <summary>
    /// Evaluates current alerts and dispatches newly triggered Discord notifications asynchronously.
    /// Returns the list of alert IDs queued for delivery (useful for deterministic unit testing).
    /// </summary>
    public List<string> EvaluateAndEnqueue(
        string characterName,
        IReadOnlyList<AlertDto> currentAlerts,
        RemoteConfigData cfg,
        long nowUnixMs)
    {
        var queued = new List<string>();
        var toSend = new List<(Uri Webhook, string Payload, string AlertId)>();

        bool hasValidUrl = IsValidDiscordWebhookUrl(cfg.DiscordWebhookUrl, out Uri? webhookUri);
        var presentIds = new HashSet<string>(currentAlerts.Select(a => a.Id), StringComparer.Ordinal);

        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(characterName))
            {
                _trackedCharacter = "";
                _activeAlertIds.Clear();
                _idleFirstSeenMs = null;
                return queued;
            }

            if (!string.Equals(_trackedCharacter, characterName, StringComparison.Ordinal))
            {
                _trackedCharacter = characterName;
                _activeAlertIds.Clear();
                _lastSentByAlertId.Clear();
                _idleFirstSeenMs = null;
            }

            bool idlePresent = presentIds.Contains("idle");
            bool idleMatured = false;
            if (idlePresent)
            {
                if (_idleFirstSeenMs == null) _idleFirstSeenMs = nowUnixMs;
                idleMatured = (nowUnixMs - _idleFirstSeenMs.Value) >= IdleDebounceMs;
            }
            else
            {
                _idleFirstSeenMs = null;
                _activeAlertIds.Remove("idle");
            }

            // Re-arm resolved alerts so future occurrences notify again.
            _activeAlertIds.RemoveWhere(id => id != "idle" && !presentIds.Contains(id));

            if (!cfg.DiscordEnabled || !hasValidUrl || webhookUri == null)
                return queued;

            foreach (var alert in currentAlerts)
            {
                if (string.IsNullOrWhiteSpace(alert.Id)) continue;
                if (!IsCategoryEnabled(alert.Id, cfg)) continue;
                if (alert.Id == "idle" && !idleMatured) continue;
                if (_activeAlertIds.Contains(alert.Id)) continue;

                _activeAlertIds.Add(alert.Id);

                if (_lastSentByAlertId.TryGetValue(alert.Id, out long lastMs) && (nowUnixMs - lastMs) < AlertCooldownMs)
                    continue;

                _lastSentByAlertId[alert.Id] = nowUnixMs;
                string payload = BuildAlertPayload(characterName, alert);
                toSend.Add((webhookUri, payload, alert.Id));
                queued.Add(alert.Id);
            }
        }

        foreach (var item in toSend)
        {
            _ = DispatchSafeAsync(item.Webhook, item.Payload, item.AlertId);
        }

        return queued;
    }

    public async Task<CommandResult> SendTestAsync(
        string? overrideUrl,
        string characterName,
        bool zh,
        CancellationToken ct = default)
    {
        string rawUrl = !string.IsNullOrWhiteSpace(overrideUrl)
            ? overrideUrl
            : _config.Snapshot().DiscordWebhookUrl;

        if (!IsValidDiscordWebhookUrl(rawUrl, out Uri? uri) || uri == null)
        {
            return CommandResult.Fail(zh
                ? "請輸入有效的 Discord Webhook 網址（需為 https://discord.com/api/webhooks/...）"
                : "Please enter a valid Discord Webhook URL (https://discord.com/api/webhooks/...).");
        }

        string charLabel = string.IsNullOrWhiteSpace(characterName) ? "Melvor2" : characterName.Trim();
        string title = zh ? "Melvor2Remote 通知測試" : "Melvor2Remote Test Notification";
        string detail = zh
            ? "Discord 背景推播通知已連線成功！之後關掉手機頁面也會收到提醒。"
            : "Discord background alerts are connected! You will receive alerts even when the phone page is closed.";

        var payloadObj = new
        {
            username = "Melvor2Remote",
            content = $"✅ **[{charLabel}] {title}** — {detail}",
            embeds = new[]
            {
                new
                {
                    title,
                    description = detail,
                    color = 0x4ADE80,
                    footer = new { text = $"Melvor2Remote · {charLabel}" }
                }
            }
        };
        string json = JsonSerializer.Serialize(payloadObj);

        try
        {
            var (status, _) = await _transport(uri, json, ct).ConfigureAwait(false);
            if (status is >= 200 and < 300)
            {
                return CommandResult.Success(zh ? "已發送 Discord 測試通知" : "Discord test notification sent!");
            }
            return CommandResult.Fail(zh
                ? $"Discord 回應錯誤（HTTP {status}），請檢查 Webhook 是否有效"
                : $"Discord returned HTTP {status}. Please check your webhook URL.");
        }
        catch (Exception ex)
        {
            return CommandResult.Fail(zh
                ? $"發送測試通知失敗：{ex.Message}"
                : $"Failed to send test notification: {ex.Message}");
        }
    }

    private static bool IsCategoryEnabled(string alertId, RemoteConfigData cfg) => alertId switch
    {
        "no_food" or "low_food" or "oneshot" => cfg.DiscordNotifyCombat,
        "idle" => cfg.DiscordNotifyIdle,
        "bank_full" => cfg.DiscordNotifyBankFull,
        "crops_ready" => cfg.DiscordNotifyFarming,
        _ => true
    };

    private static string BuildAlertPayload(string characterName, AlertDto alert)
    {
        string emoji = alert.Id == "crops_ready"
            ? "🌾"
            : alert.Severity == "danger"
                ? "🚨"
                : alert.Severity == "warn"
                    ? "⚠️"
                    : "ℹ️";

        int color = alert.Severity == "danger"
            ? 0xF87171
            : alert.Severity == "warn"
                ? 0xE2B24A
                : 0x4ADE80;

        string content = string.IsNullOrWhiteSpace(alert.Detail)
            ? $"{emoji} **[{characterName}] {alert.Title}**"
            : $"{emoji} **[{characterName}] {alert.Title}** — {alert.Detail}";

        var payload = new
        {
            username = "Melvor2Remote",
            content,
            embeds = new[]
            {
                new
                {
                    title = alert.Title,
                    description = alert.Detail,
                    color,
                    footer = new { text = $"Melvor2Remote · {characterName}" }
                }
            }
        };
        return JsonSerializer.Serialize(payload);
    }

    private async Task DispatchSafeAsync(Uri webhookUri, string payloadJson, string alertId)
    {
        try
        {
            var (status, _) = await _transport(webhookUri, payloadJson, CancellationToken.None).ConfigureAwait(false);
            if (status is < 200 or >= 300)
                _log($"Discord webhook returned HTTP {status} for alert '{alertId}'.");
        }
        catch (Exception ex)
        {
            _log($"Discord webhook error for alert '{alertId}': {ex.Message}");
        }
    }

    private static async Task<(int StatusCode, string Body)> DefaultPostAsync(Uri uri, string json, CancellationToken ct)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await SharedHttp.PostAsync(uri, content, ct).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ((int)response.StatusCode, body);
    }
}
