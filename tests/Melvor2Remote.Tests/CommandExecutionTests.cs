using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

public class CommandExecutionTests
{
    [Fact]
    public void Dispatcher_TimedOutJobNeverRunsLater()
    {
        var dispatcher = new MainThreadDispatcher();
        int bought = 0;

        Assert.Throws<TimeoutException>(() => dispatcher.Invoke(() => ++bought, timeoutMs: 30));
        dispatcher.Drain();

        Assert.Equal(0, bought);
    }

    [Fact]
    public async Task Dispatcher_JobAlreadyRunningAtTimeoutReturnsItsRealResult()
    {
        var dispatcher = new MainThreadDispatcher();
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();

        var caller = Task.Run(() => dispatcher.Invoke(() => { started.Set(); release.Wait(); return 7; }, timeoutMs: 200));
        var mainThread = Task.Run(() => { while (!started.IsSet) dispatcher.Drain(); });
        Assert.True(started.Wait(5_000));
        await Task.Delay(400);
        Assert.False(caller.IsCompleted);
        release.Set();

        Assert.Equal(7, await caller);
        await mainThread;
    }

    [Fact]
    public async Task Dispatcher_JobExceptionReachesCallerUnwrapped()
    {
        var dispatcher = new MainThreadDispatcher();
        var caller = Task.Run(() => dispatcher.Invoke<int>(() => throw new InvalidOperationException("boom")));
        while (!caller.IsCompleted) dispatcher.Drain();
        Assert.Equal("boom", (await Assert.ThrowsAsync<InvalidOperationException>(() => caller)).Message);
    }

    [Fact]
    public async Task Dispatcher_CommandRunsBeforeQueuedReadsAndIcons_AndIconsAreSpreadOverFrames()
    {
        var dispatcher = new MainThreadDispatcher();
        var order = new List<string>();
        Task Queue(string name, JobPriority priority, int costMs) => Task.Run(() => dispatcher.Invoke(() =>
        {
            Thread.Sleep(costMs);
            lock (order) order.Add(name);
            return 0;
        }, priority: priority));

        var jobs = Enumerable.Range(0, 5).Select(_ => Queue("icon", JobPriority.Background, 20)).ToList();
        await Task.Delay(100);
        jobs.Add(Queue("state", JobPriority.State, 0));
        await Task.Delay(100);
        jobs.Add(Queue("command", JobPriority.Command, 0));
        await Task.Delay(100);

        dispatcher.Drain();
        Assert.Equal(["command", "state", "icon"], order);

        for (int i = 0; i < 4; i++) dispatcher.Drain();
        await Task.WhenAll(jobs).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(7, order.Count);
    }

    [Fact]
    public async Task Deduplicator_ConcurrentSameIdSharesOneRun()
    {
        var dedup = new CommandDeduplicator();
        int runs = 0;
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
            dedup.Execute("id", () => { Thread.Sleep(50); return CommandResult.Success($"{Interlocked.Increment(ref runs)}"); }))));

        Assert.Equal(1, runs);
        Assert.All(results, r => Assert.Equal("1", r.Message));
    }

    [Fact]
    public void Deduplicator_CancelledCommandMayBeRetried_UnknownOutcomeMayNot()
    {
        var dedup = new CommandDeduplicator();
        Assert.Throws<TimeoutException>(() => dedup.Execute("a", () => throw new TimeoutException()));
        Assert.True(dedup.Execute("a", () => CommandResult.Success()).Ok);

        Assert.False(dedup.Execute("b", () => throw new CommandOutcomeUnknownException("busy")).Ok);
        Assert.False(dedup.Execute("b", () => CommandResult.Success()).Ok);
    }

    [Fact]
    public void Deduplicator_MissingIdAlwaysRuns_AndOldIdsExpire()
    {
        long now = 0;
        var dedup = new CommandDeduplicator(() => now);
        int runs = 0;
        CommandResult Run() { runs++; return CommandResult.Success(); }

        dedup.Execute(null, Run);
        dedup.Execute(null, Run);
        Assert.Equal(2, runs);

        dedup.Execute("x", Run);
        now = CommandDeduplicator.RetentionMs + 1;
        dedup.Execute("y", Run);
        Assert.False(dedup.TryGetCompleted("x", out _));
    }
}
