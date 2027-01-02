using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

public class ThievingLootTests
{
    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(1, 99, 1)]
    [InlineData(1, 100, 2)]
    [InlineData(3, 50, 4)]
    public void WithFortune_RoundsDownLikeTheGame(int quantity, double fortune, int expected) =>
        Assert.Equal(expected, LootTableDto.WithFortune(quantity, fortune));
}
