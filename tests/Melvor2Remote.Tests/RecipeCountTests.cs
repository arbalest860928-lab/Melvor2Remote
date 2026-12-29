using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

public class RecipeCountTests
{
    [Theory]
    [InlineData(20, 15, 300L)]
    [InlineData(0, 15, 0L)]
    [InlineData(int.MaxValue, 15, 32_212_254_705L)]
    public void CraftableItems_CountsItemsNotTimesWithoutOverflow(int times, int output, long expected) =>
        Assert.Equal(expected, new RecipeCountInfoDto { CraftableTimes = times, OutputQuantity = output }.CraftableItems);

    [Fact]
    public void CraftableItems_IsUnknownWhenTimesAre() =>
        Assert.Null(new RecipeCountInfoDto { OutputQuantity = 2 }.CraftableItems);
}
