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

    [Fact]
    public void FoodSwitches_AreFeatures_AndComeBackWithTheLevel()
    {
        foreach (string action in new[] { "food_auto_next", "food_auto_stop" })
        {
            Assert.True(ExtraContent.IsFeatureCommand(new CommandRequest { Action = action, Flag = true }));
            Assert.False(ExtraContent.IsFeatureCommand(new CommandRequest { Action = action }));
        }

        string dir = Path.Combine(Path.GetTempPath(), "melvor2remote_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var config = new RemoteConfig(dir);
            Assert.False(config.Read(c => c.AutoNextFood || c.StopWithoutFood));
            config.Update(c => { c.ExtraContentLevel = ExtraContent.Features; c.AutoNextFood = true; c.StopWithoutFood = true; });
            string? off = ExtraContent.SetLevel(config, ExtraContent.Information, false, true).Message;
            Assert.Contains("已停用自動換下一項食物", off);
            Assert.Contains("已停用食物耗盡時停止", off);
            var saved = new RemoteConfig(dir);
            Assert.False(saved.Read(ExtraContent.SwitchesFood) || saved.Read(ExtraContent.StopsWithoutFood));
            Assert.Contains("已恢復食物耗盡時停止", ExtraContent.SetLevel(config, ExtraContent.Features, false, true).Message);
            saved = new RemoteConfig(dir);
            Assert.True(saved.Read(ExtraContent.SwitchesFood) && saved.Read(ExtraContent.StopsWithoutFood));
        }
        finally { Directory.Delete(dir, true); }
    }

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
