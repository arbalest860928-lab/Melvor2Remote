using System.Collections.Concurrent;
using System.Security.Cryptography;
using Godot;

namespace Melvor2Remote.GameBridge;

/// <summary>
/// Converts Godot Texture2D icons into cached PNG buffers on the main thread
/// so HTTP server threads can serve them instantly with ETag caching.
/// </summary>
public sealed class IconCache
{
    private sealed record CachedIcon(byte[] Bytes, string ContentType, string ETag);

    private readonly ConcurrentDictionary<string, CachedIcon> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Texture2D> _pendingTextures = new(StringComparer.Ordinal);

    public string? Register(string rawKey, Texture2D? texture)
    {
        if (texture == null || string.IsNullOrEmpty(rawKey)) return null;
        string safeKey = SanitizeKey(rawKey);
        _pendingTextures.TryAdd(safeKey, texture);
        return $"/api/icon/{Uri.EscapeDataString(safeKey)}";
    }

    public (byte[] Bytes, string ContentType, string ETag)? GetCached(string key)
    {
        if (_cache.TryGetValue(key, out var hit))
            return (hit.Bytes, hit.ContentType, hit.ETag);
        return null;
    }

    public bool TryMaterializeOnMainThread(string key)
    {
        if (_cache.ContainsKey(key)) return true;
        if (!_pendingTextures.TryGetValue(key, out var tex)) return false;

        try
        {
            if (!GodotObject.IsInstanceValid(tex)) return false;
            using Image? img = tex.GetImage();
            if (img == null || img.IsEmpty()) return false;
            byte[] png = img.SavePngToBuffer();
            if (png.Length == 0) return false;
            string etag = $"\"{Convert.ToHexString(SHA1.HashData(png)).ToLowerInvariant()}\"";
            _cache[key] = new CachedIcon(png, "image/png", etag);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string SanitizeKey(string rawKey)
    {
        char[] chars = rawKey.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            if (!char.IsLetterOrDigit(c) && c != '_' && c != '-' && c != '.')
                chars[i] = '_';
        }
        return new string(chars);
    }
}
