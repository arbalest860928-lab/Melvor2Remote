using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

public class ShortNumberTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(999_999, "999,999")]
    [InlineData(1_000_000, "1M")]
    [InlineData(1_999_999, "1.99M")]
    [InlineData(999_999_999, "999.99M")]
    [InlineData(int.MaxValue, "2.14B")]
    [InlineData(999_999_999_999, "999.99B")]
    [InlineData(long.MaxValue, "9,223,372.03T")]
    public void Format_ShortensFromOneMillionAndNeverRoundsUp(long n, string expected) =>
        Assert.Equal(expected, ShortNumber.Format(n));

    [Theory]
    [InlineData("出售89千個物品", "出售89K個物品")]
    [InlineData("1.5百萬 / 2.14十億", "1.5M / 2.14B")]
    [InlineData("3兆、4万亿", "3T、4T")]
    [InlineData("89K", "89K")]
    [InlineData("一千個、5千克、數百萬", "一千個、5千克、數百萬")]
    public void UseCommonUnits_ChangesOnlyShortenedNumbers(string text, string expected) =>
        Assert.Equal(expected, ShortNumber.UseCommonUnits(text));
}
