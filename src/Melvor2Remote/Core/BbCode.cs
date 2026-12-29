using System.Text.RegularExpressions;

namespace Melvor2Remote.Core;

/// <summary>Turns the game's BBCode text into plain text.</summary>
public static class BbCode
{
    // The text between [img] and [/img] is a resource path, not something to read.
    private static readonly Regex Images = new(@"\[img[^\]]*\].*?\[/img\]", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);
    private static readonly Regex Tags = new(@"\[/?[a-zA-Z0-9_=#""'., ]+\]", RegexOptions.Compiled);

    public static string Strip(string? s) =>
        string.IsNullOrEmpty(s) ? "" : Tags.Replace(Images.Replace(s, ""), "").Trim();
}
