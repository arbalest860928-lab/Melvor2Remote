using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

public class FoodOrderTests
{
    private static readonly string Shrimp = "shrimp", Crab = "crab", Carrot = "carrot", Apple = "apple";

    private static FoodEntry<string> Food(string id, int healing, int quantity = 5, bool favourite = false, bool hidden = false) =>
        new(id, quantity, healing, id, favourite, hidden);

    private static string Order(FoodSort sort, params FoodEntry<string>[] foods) =>
        string.Join(" ", FoodOrder.InGameOrder(foods, sort, StringComparer.OrdinalIgnoreCase).Select(f => f.Item));

    [Fact]
    public void Order_FollowsTheGamesMenu_FavouritesFirst_HiddenLast()
    {
        var foods = new[] { Food(Shrimp, 30), Food(Crab, 150, hidden: true), Food(Carrot, 20, favourite: true), Food(Apple, 90) };
        Assert.Equal("carrot shrimp apple crab", Order(FoodSort.Bank, foods));
        Assert.Equal("carrot apple shrimp crab", Order(FoodSort.Alphabetical, foods));
        Assert.Equal("carrot apple shrimp crab", Order(FoodSort.Healing, foods));
        Assert.Equal("crab shrimp", Order(FoodSort.Healing, Food(Shrimp, 30), Food(Crab, 150)));
    }

    [Fact]
    public void Next_SkipsEmptyHiddenAndCurrent()
    {
        Assert.Equal(Carrot, FoodOrder.Next(new[] { Food(Shrimp, 30), Food(Crab, 150, quantity: 0), Food(Apple, 90, hidden: true), Food(Carrot, 20) }, Shrimp)?.Item);
        Assert.Null(FoodOrder.Next(new[] { Food(Shrimp, 30), Food(Apple, 90, hidden: true) }, Shrimp));
    }

    private static void InTempDir(Action<string> test)
    {
        string dir = Path.Combine(Path.GetTempPath(), "melvor2remote_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { test(dir); }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void OptimalFood_IsAFeature_AndComesBackWithTheLevel() => InTempDir(dir =>
    {
        Assert.True(ExtraContent.IsFeatureCommand(new CommandRequest { Action = "food_optimal", Flag = true }));
        Assert.False(ExtraContent.IsFeatureCommand(new CommandRequest { Action = "food_optimal" }));

        var config = new RemoteConfig(dir);
        Assert.False(config.Read(c => c.OptimalFood));
        config.Update(c => { c.ExtraContentLevel = ExtraContent.Features; c.OptimalFood = true; });
        Assert.Contains("已停用食物最佳化", ExtraContent.SetLevel(config, ExtraContent.Information, false, true).Message);
        Assert.False(new RemoteConfig(dir).Read(ExtraContent.ManagesFood));
        Assert.Contains("已恢復食物最佳化", ExtraContent.SetLevel(config, ExtraContent.Features, false, true).Message);
        Assert.True(new RemoteConfig(dir).Read(ExtraContent.ManagesFood));
    });

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void TwoOldSwitches_BecomeOne_AndDoNotTurnItOnAgain(bool next, bool stop, bool expected) => InTempDir(dir =>
    {
        string file = Path.Combine(dir, "remote-config.json");
        File.WriteAllText(file, $$"""{ "extraContentLevel": 2, "autoNextFood": {{(next ? "true" : "false")}}, "stopWithoutFood": {{(stop ? "true" : "false")}} }""");
        var config = new RemoteConfig(dir);
        Assert.Equal(expected, config.Read(c => c.OptimalFood));
        config.Update(c => c.OptimalFood = false);
        Assert.DoesNotContain("autoNextFood", File.ReadAllText(file));
        Assert.DoesNotContain("stopWithoutFood", File.ReadAllText(file));
        Assert.False(new RemoteConfig(dir).Read(c => c.OptimalFood));
    });

    [Fact]
    public void FoodStopAlert_OnlyExistsWithFeatures()
    {
        var snap = new RemoteSnapshot { Alerts = { new AlertDto { Id = "food_stop" } } };
        ExtraContent.Apply(snap, ExtraContent.Features);
        Assert.Single(snap.Alerts);
        ExtraContent.Apply(snap, ExtraContent.Information);
        Assert.Empty(snap.Alerts);
    }
}
