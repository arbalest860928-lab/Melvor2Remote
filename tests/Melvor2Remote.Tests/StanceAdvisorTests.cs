using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

public class StanceAdvisorTests
{
    [Theory]
    [InlineData(1000, 1000, 0, 0.5)]
    [InlineData(2000, 1000, 0, 0.75)]
    [InlineData(500, 1000, 0, 0.25)]
    [InlineData(2000, 1000, 0.1, 0.85)]
    [InlineData(2000, 1000, 0.5, 1.0)]
    public void HitChance_FollowsTheGame(int accuracy, int evasion, double flat, double expected) =>
        Assert.Equal(expected, StanceAdvisor.HitChance(accuracy, evasion, flat), 6);

    [Fact]
    public void Accuracy_FollowsTheGame()
    {
        Assert.Equal(5000, StanceAdvisor.Accuracy(41, 36, 0, 0));
        Assert.Equal(5500, StanceAdvisor.Accuracy(41, 36, 0.1, 0));
        Assert.Equal(4500, StanceAdvisor.Accuracy(41, 36, 0, 2));
        Assert.Equal(1, StanceAdvisor.Accuracy(41, 36, 0, 99));
    }

    [Fact]
    public void Matchups_MarkBestAndWorst_OnlyWhenTheyDiffer()
    {
        Assert.Equal(new[] { "worst", "best", "" }, StanceAdvisor.Matchups(new[] { 0.4, 0.8, 0.6 }));
        Assert.Equal(new[] { "best", "best", "worst" }, StanceAdvisor.Matchups(new[] { 0.8, 0.8, 0.6 }));
        Assert.Equal(new[] { "", "" }, StanceAdvisor.Matchups(new[] { 0.8, 0.8001 }));
        Assert.Equal(new[] { "" }, StanceAdvisor.Matchups(new[] { 0.8 }));
        Assert.Empty(StanceAdvisor.Matchups(Array.Empty<double>()));
    }

    [Fact]
    public void Pick_TakesTheBest_ButKeepsAnEqualCurrentStance()
    {
        Assert.Equal(1, StanceAdvisor.Pick(new[] { 0.4, 0.8, 0.6 }, 0));
        Assert.Equal(2, StanceAdvisor.Pick(new[] { 0.8, 0.6, 0.8 }, 2));
        Assert.Equal(0, StanceAdvisor.Pick(new[] { 0.8, 0.6 }, -1));
    }

    [Fact]
    public void AutomaticStance_IsAFeature_AndComesBackWithTheLevel()
    {
        Assert.True(ExtraContent.IsFeatureCommand(new CommandRequest { Action = "stance_mode", StanceMode = "optimal" }));
        Assert.False(ExtraContent.IsFeatureCommand(new CommandRequest { Action = "stance_mode", StanceMode = "manual" }));

        string dir = Path.Combine(Path.GetTempPath(), "melvor2remote_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var config = new RemoteConfig(dir);
            config.Update(c => { c.ExtraContentLevel = ExtraContent.Features; c.AutoStance = true; });
            Assert.True(ExtraContent.PicksStance(config.Snapshot()));
            Assert.Contains("已停用自動選擇姿態", ExtraContent.SetLevel(config, ExtraContent.Information, false, true).Message);
            Assert.False(ExtraContent.PicksStance(new RemoteConfig(dir).Snapshot()));
            Assert.Contains("已恢復自動選擇姿態", ExtraContent.SetLevel(config, ExtraContent.Features, false, true).Message);
            Assert.True(ExtraContent.PicksStance(new RemoteConfig(dir).Snapshot()));
        }
        finally { Directory.Delete(dir, true); }
    }
}
