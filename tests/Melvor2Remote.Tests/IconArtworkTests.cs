using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

public class IconArtworkTests
{
    private const string Grey = "res://Assets/Icons/missing_artwork.png";
    private const string Shrimp = "res://Assets/Items/Shrimp.png";
    private const string Location = "res://Assets/Skills/Fishing/Locations/ShallowShores_hover.png";

    [Fact]
    public void Own_artwork_wins_and_the_next_real_picture_is_the_backup() =>
        Assert.Equal((0, 2), IconArtwork.Pick([Shrimp, Grey, Location]));

    [Fact]
    public void Placeholder_gives_way_to_the_first_real_picture() =>
        Assert.Equal((2, 3), IconArtwork.Pick([Grey, null, Shrimp, Location]));

    [Fact]
    public void Placeholder_is_never_shown() =>
        Assert.Equal((-1, -1), IconArtwork.Pick([Grey, null]));

    [Fact]
    public void No_pictures_gives_none() =>
        Assert.Equal((-1, -1), IconArtwork.Pick([null, null]));

    [Fact]
    public void Runtime_textures_without_a_path_count_as_artwork() =>
        Assert.Equal((1, -1), IconArtwork.Pick([Grey, ""]));

    [Fact]
    public void Stand_in_key_differs_from_the_object_key_and_follows_the_picture()
    {
        Assert.Equal("art_Assets/Items/Shrimp.png", IconArtwork.StandInKey("rec_Spot", Shrimp));
        Assert.NotEqual(IconArtwork.StandInKey("rec_Spot", Shrimp), IconArtwork.StandInKey("rec_Spot", Location));
        Assert.Equal("rec_Spot_alt", IconArtwork.StandInKey("rec_Spot", ""));
    }
}
