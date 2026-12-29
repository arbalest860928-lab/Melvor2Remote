using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

public class BbCodeTests
{
    [Theory]
    [InlineData("[img height=1.25em]res://Assets/Icons/Woodcutting.png[/img] 伐木等級35", "伐木等級35")]
    [InlineData("[img]res://Assets/Icons/Shop.png[/img]在商店購買[b]伐木 -> 鋼斧頭[/b]", "在商店購買伐木 -> 鋼斧頭")]
    [InlineData("[color=orange][b](ALPHA)[/b][/color] text", "(ALPHA) text")]
    [InlineData("0 / 2次", "0 / 2次")]
    [InlineData(null, "")]
    public void Strip_RemovesTagsAndImagePaths(string? input, string expected) =>
        Assert.Equal(expected, BbCode.Strip(input));
}
