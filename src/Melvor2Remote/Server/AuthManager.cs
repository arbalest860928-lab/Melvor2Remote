using System.Security.Cryptography;
using System.Text;
using Melvor2Remote.Core;

namespace Melvor2Remote.Server;

/// <summary>
/// Manages one-time 6-character pairing codes, short-lived single-use iOS PWA bootstrap tickets,
/// and SHA-256 hashed Bearer device tokens. Never writes plaintext device tokens to disk.
/// </summary>
public sealed class AuthManager
{
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private readonly RemoteConfig _config;
    private readonly object _lock = new();
    private readonly HashSet<string> _activeTokenHashes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _pwaTickets = new(StringComparer.Ordinal);
    private string _currentPairingCode = "";
    private readonly Func<long> _clockMs;

    public AuthManager(RemoteConfig config, Func<long>? clockMs = null)
    {
        _config = config;
        _clockMs = clockMs ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        var snap = _config.Snapshot();
        if (snap.KeepPairedAndControlsOnRestart)
        {
            foreach (var d in snap.PairedDevices)
                if (!string.IsNullOrWhiteSpace(d.TokenHash))
                    _activeTokenHashes.Add(d.TokenHash);
        }
        RotatePairingCodeLocked();
    }

    public string CurrentPairingCode
    {
        get { lock (_lock) return _currentPairingCode; }
    }

    public int PairedDeviceCount
    {
        get { lock (_lock) return _activeTokenHashes.Count; }
    }

    public string RotatePairingCode()
    {
        lock (_lock) return RotatePairingCodeLocked();
    }

    public string? ExchangePairingCode(string? rawCode, string deviceLabel = "Phone")
    {
        if (string.IsNullOrWhiteSpace(rawCode)) return null;
        string normalized = rawCode.Trim().ToUpperInvariant();

        lock (_lock)
        {
            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(normalized),
                    Encoding.UTF8.GetBytes(_currentPairingCode)))
            {
                return null;
            }

            RotatePairingCodeLocked();
            return IssueDeviceTokenLocked(deviceLabel);
        }
    }

    public string CreatePwaInstallTicket(int ttlSeconds = 300)
    {
        string ticket = GenerateHexToken(16);
        long expiresAt = _clockMs() + ttlSeconds * 1000L;
        lock (_lock)
        {
            PruneTicketsLocked();
            _pwaTickets[ticket] = expiresAt;
        }
        return ticket;
    }

    public bool IsValidPwaTicket(string? ticket)
    {
        if (string.IsNullOrWhiteSpace(ticket)) return false;
        lock (_lock)
        {
            PruneTicketsLocked();
            return _pwaTickets.ContainsKey(ticket);
        }
    }

    public string? ExchangePwaTicket(string? ticket, string deviceLabel = "Home Screen App")
    {
        if (string.IsNullOrWhiteSpace(ticket)) return null;
        lock (_lock)
        {
            PruneTicketsLocked();
            if (!_pwaTickets.Remove(ticket)) return null;
            return IssueDeviceTokenLocked(deviceLabel);
        }
    }

    public bool ValidateBearerToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;
        string hash = HashToken(token.Trim());
        lock (_lock) return _activeTokenHashes.Contains(hash);
    }

    public void SignOutAllDevices()
    {
        lock (_lock)
        {
            _activeTokenHashes.Clear();
            _pwaTickets.Clear();
            RotatePairingCodeLocked();
        }
        _config.Update(c => c.PairedDevices.Clear());
    }

    public void PersistCurrentTokensIfEnabled()
    {
        lock (_lock)
        {
            if (!_config.Snapshot().KeepPairedAndControlsOnRestart) return;
            long now = _clockMs();
            var list = _activeTokenHashes.Select(h => new PairedDeviceEntry
            {
                TokenHash = h,
                Label = "Paired Device",
                PairedAtUnixMs = now
            }).ToList();
            _config.Update(c => c.PairedDevices = list);
        }
    }

    public static string HashToken(string token)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private string IssueDeviceTokenLocked(string label)
    {
        string token = GenerateHexToken(32);
        string hash = HashToken(token);
        _activeTokenHashes.Add(hash);

        long now = _clockMs();
        _config.Update(c =>
        {
            if (!c.KeepPairedAndControlsOnRestart) return;
            if (!c.PairedDevices.Any(d => string.Equals(d.TokenHash, hash, StringComparison.OrdinalIgnoreCase)))
            {
                c.PairedDevices.Add(new PairedDeviceEntry
                {
                    TokenHash = hash,
                    Label = label,
                    PairedAtUnixMs = now
                });
            }
        });
        return token;
    }

    private string RotatePairingCodeLocked()
    {
        Span<byte> buf = stackalloc byte[6];
        RandomNumberGenerator.Fill(buf);
        char[] chars = new char[6];
        for (int i = 0; i < 6; i++)
            chars[i] = CodeAlphabet[buf[i] % CodeAlphabet.Length];
        _currentPairingCode = new string(chars);
        return _currentPairingCode;
    }

    private void PruneTicketsLocked()
    {
        long now = _clockMs();
        var expired = _pwaTickets.Where(kv => kv.Value < now).Select(kv => kv.Key).ToList();
        foreach (var k in expired) _pwaTickets.Remove(k);
    }

    private static string GenerateHexToken(int bytes)
    {
        byte[] buf = new byte[bytes];
        RandomNumberGenerator.Fill(buf);
        return Convert.ToHexString(buf).ToLowerInvariant();
    }
}
