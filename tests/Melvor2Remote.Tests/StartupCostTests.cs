using System.Diagnostics;
using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

public class StartupCostTests
{
    private static long At(double seconds) => (long)((seconds + 1) * Stopwatch.Frequency);

    [Fact]
    public void ReportsOnceAfterTheSaveHasBeenOpenLongEnough()
    {
        var lines = new List<string>();
        var cost = new StartupCost(lines.Add, inGameSeconds: 30);
        cost.AddLoad(5);
        cost.AddFrame(2, inGame: false, At(0));
        cost.AddFrame(3, inGame: false, At(500)); // Waiting in the menu does not start the clock.
        cost.AddFrame(40, inGame: true, At(501));
        cost.AddFrame(1, inGame: true, At(530));
        Assert.Empty(lines);

        cost.AddFrame(1, inGame: true, At(531));
        cost.AddFrame(1, inGame: true, At(600));

        Assert.True(cost.Done);
        Assert.Equal("Startup cost on the game's main thread: load 5 ms, menus 5 ms, first 30 s in game 42 ms (longest frame 40 ms).", Assert.Single(lines));
    }
}
