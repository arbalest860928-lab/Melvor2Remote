namespace Melvor2Remote.Core;

/// <summary>
/// Decides which of several candidate pictures to show. The game points objects that have no artwork yet at a
/// grey placeholder. It loads like any other picture, so it has to be recognised by its path.
/// </summary>
public static class IconArtwork
{
    private const string Placeholder = "/missing_artwork.png";

    public static bool IsPlaceholder(string? resourcePath) =>
        resourcePath != null && resourcePath.EndsWith(Placeholder, StringComparison.Ordinal);

    /// <summary>
    /// Takes the resource path of each candidate in order of preference, null where there is no picture.
    /// Returns the index to show and the index to try if that one cannot be read, -1 for none.
    /// The placeholder is never chosen: it looks like a broken picture, an empty tile does not.
    /// </summary>
    public static (int Primary, int Secondary) Pick(IReadOnlyList<string?> paths)
    {
        int primary = -1, secondary = -1;
        for (int i = 0; i < paths.Count; i++)
        {
            if (paths[i] == null || IsPlaceholder(paths[i])) continue;
            if (primary < 0) primary = i;
            else if (secondary < 0) secondary = i;
        }
        return (primary, secondary);
    }

    /// <summary>
    /// Key for a stand-in picture. Phones cache icons for a day by key, so a stand-in must not reuse the key of
    /// the object it stands in for: the phone would keep showing the picture it already has.
    /// </summary>
    public static string StandInKey(string rawKey, string resourcePath) =>
        resourcePath.Length == 0 ? rawKey + "_alt" : "art_" + resourcePath.Replace("res://", "", StringComparison.Ordinal);
}
