using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

public class FeedSupplyTests
{
    [Fact]
    public void ScarcestFeedDecidesHowLongItLasts() =>
        Assert.Equal((600 + 3 * 3600, false), FeedSupply.Compute(new[] { (1000L, 10L), (35L, 10L) }, 600, 3600));

    [Fact]
    public void ReportsShortageWhenNextMealCannotBeServed() =>
        Assert.Equal((600, true), FeedSupply.Compute(new[] { (9L, 10L) }, 600, 3600));

    [Fact]
    public void IsNullWhenNothingIsEaten() =>
        Assert.Null(FeedSupply.Compute(Array.Empty<(long, long)>(), 600, 3600));
}
