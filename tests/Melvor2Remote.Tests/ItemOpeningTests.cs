using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

public class ItemOpeningTests
{
    [Fact]
    public void OpensEverythingInBatches()
    {
        var batches = new List<int>();
        var outcome = ItemOpening.Run(601, n => { batches.Add(n); return (n, false); }, () => false);
        Assert.Equal(new(601, false), outcome);
        Assert.Equal([250, 250, 101], batches);
    }

    [Fact]
    public void StopsWhenTheBankIsFullAndCountsOnlyWhatWasOpened()
    {
        int calls = 0;
        var outcome = ItemOpening.Run(1000, n => ++calls == 1 ? (n, false) : (7, true), () => false);
        Assert.Equal(new(257, true), outcome);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void StopsWhenOutOfTimeOrWhenTheGameOpensNothing()
    {
        Assert.Equal(new(250, false), ItemOpening.Run(100_000, n => (n, false), () => true));
        Assert.Equal(new(0, false), ItemOpening.Run(10, _ => (0, false), () => false));
        Assert.Equal(new(0, true), ItemOpening.Run(10, _ => (0, true), () => false));
    }
}
