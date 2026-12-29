using System.Globalization;
using System.Text.RegularExpressions;

namespace Melvor2Remote.Core;

/// <summary>Numbers for the phone, with the same K, M, B and T in every language. app.js has the same rule in fmt.</summary>
public static class ShortNumber
{
    // The game writes shortened numbers in its own language ("89千", "2.14十億").
    // A word that merely starts with the same character ("5千克", "3千年") is left alone.
    private static readonly Regex GameUnits = new(@"(?<=\d) ?(百萬|百万|十億|十亿|万亿|兆|千)(?![克米瓦卡赫年位])", RegexOptions.Compiled);

    /// <summary>In full below one million, then cut (not rounded) to two decimals so it never shows more than there is.</summary>
    public static string Format(long n)
    {
        var (size, unit) = n switch
        {
            >= 1_000_000_000_000 => (1_000_000_000_000, "T"),
            >= 1_000_000_000 => (1_000_000_000, "B"),
            >= 1_000_000 => (1_000_000, "M"),
            _ => (0L, "")
        };
        return size == 0
            ? n.ToString("N0", CultureInfo.InvariantCulture)
            : (n / (size / 100) / 100m).ToString("#,0.##", CultureInfo.InvariantCulture) + unit;
    }

    /// <summary>Replaces the units in a text the game has already formatted.</summary>
    public static string UseCommonUnits(string text) => GameUnits.Replace(text, m => m.Groups[1].Value switch
    {
        "千" => "K",
        "百萬" or "百万" => "M",
        "十億" or "十亿" => "B",
        _ => "T"
    });
}
