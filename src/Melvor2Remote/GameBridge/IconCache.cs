using System.Collections.Concurrent;
using System.Security.Cryptography;
using Godot;
using Melvor2Remote.Core;

namespace Melvor2Remote.GameBridge;

/// <summary>
/// Converts Godot Texture2D icons into cached PNG buffers on the main thread
/// so HTTP server threads can serve them instantly with ETag caching.
/// </summary>
public sealed class IconCache
{
    private sealed record CachedIcon(byte[] Bytes, string ContentType, string ETag);

    private readonly ConcurrentDictionary<string, CachedIcon> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (Texture2D Primary, Texture2D? Fallback)> _pendingTextures = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, byte> _reported = new(StringComparer.Ordinal);
    private readonly Action<string> _log;

    public IconCache(Action<string>? log = null) => _log = log ?? (_ => { });

    /// <summary>Logs why an icon is unavailable, once per icon, so a blank icon can be traced.</summary>
    public void ReportOnce(string rawKey, string reason)
    {
        if (_reported.TryAdd(rawKey, 0)) _log($"Icon unavailable: {rawKey} ({reason})");
    }

    /// <summary>
    /// Returns the URL of the first candidate with real artwork, null if none, trying <paramref name="texture"/> first.
    /// Pass fallbacks for anything the game may not have drawn yet, and only ones the player may already see.
    /// </summary>
    public string? Register(string rawKey, Texture2D? texture, params Texture2D?[] fallbacks)
    {
        if (string.IsNullOrEmpty(rawKey)) return null;
        Texture2D?[] candidates = [texture, .. fallbacks];
        string?[] paths = Array.ConvertAll(candidates, t => t?.ResourcePath);
        var (primary, secondary) = IconArtwork.Pick(paths);
        if (primary < 0) return null;

        string safeKey = SanitizeKey(primary == 0 ? rawKey : IconArtwork.StandInKey(rawKey, paths[primary]!));
        _pendingTextures[safeKey] = (candidates[primary]!, secondary < 0 ? null : candidates[secondary]);
        return $"/api/icon/{Uri.EscapeDataString(safeKey)}";
    }

    public static bool HasArtwork(Texture2D? icon) => icon != null && !IconArtwork.IsPlaceholder(icon.ResourcePath);

    public (byte[] Bytes, string ContentType, string ETag)? GetCached(string key)
    {
        if (_cache.TryGetValue(key, out var hit))
            return (hit.Bytes, hit.ContentType, hit.ETag);
        return null;
    }

    public bool TryMaterializeOnMainThread(string key)
    {
        if (_cache.ContainsKey(key)) return true;
        if (!_pendingTextures.TryGetValue(key, out var entry)) return false;

        byte[]? png = TryExtractPng(entry.Primary) ?? TryExtractPng(entry.Fallback);
        if (png == null || png.Length == 0)
        {
            ReportOnce(key, $"primary: {Describe(entry.Primary)}; fallback: {Describe(entry.Fallback)}");
            return false;
        }

        string etag = $"\"{Convert.ToHexString(SHA1.HashData(png)).ToLowerInvariant()}\"";
        _cache[key] = new CachedIcon(png, "image/png", etag);
        return true;
    }

    private static string Describe(Texture2D? tex)
    {
        if (tex == null) return "none";
        try
        {
            if (!GodotObject.IsInstanceValid(tex)) return "freed";
            using Image? img = tex.GetImage();
            string format = img == null ? "no image" : img.IsEmpty() ? "empty image" : img.GetFormat().ToString();
            return $"{tex.GetClass()} '{tex.ResourcePath}' {tex.GetWidth()}x{tex.GetHeight()} {format}";
        }
        catch (Exception ex)
        {
            return $"{tex.GetType().Name}: {ex.Message}";
        }
    }

    private static byte[]? TryExtractPng(Texture2D? tex)
    {
        if (tex == null || !GodotObject.IsInstanceValid(tex)) return null;

        try
        {
            if (tex is AtlasTexture at && at.Atlas != null && GodotObject.IsInstanceValid(at.Atlas))
            {
                using Image? atlasImg = at.Atlas.GetImage();
                if (atlasImg != null && !atlasImg.IsEmpty())
                {
                    if (atlasImg.IsCompressed()) atlasImg.Decompress();
                    int rx = (int)at.Region.Position.X;
                    int ry = (int)at.Region.Position.Y;
                    int rw = (int)at.Region.Size.X;
                    int rh = (int)at.Region.Size.Y;
                    if (rw > 0 && rh > 0)
                    {
                        using Image sub = atlasImg.GetRegion(new Rect2I(rx, ry, rw, rh));
                        if (!sub.IsEmpty())
                        {
                            byte[] subPng = sub.SavePngToBuffer();
                            if (subPng.Length > 0) return subPng;
                        }
                    }
                }
            }

            using Image? img = tex.GetImage();
            if (img == null || img.IsEmpty()) return null;
            if (img.IsCompressed()) img.Decompress();
            byte[] png = img.SavePngToBuffer();
            return png.Length > 0 ? png : null;
        }
        catch
        {
            return null;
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
