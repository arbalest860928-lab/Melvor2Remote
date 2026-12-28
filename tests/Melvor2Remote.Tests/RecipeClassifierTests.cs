using Melvor2Remote.Core;
using Melvor2Remote.GameBridge;
using Xunit;

namespace Melvor2Remote.Tests;

public class RecipeClassifierTests
{
    [Fact]
    public void BuildDynamicTabs_FollowsOutputOnlyAndCombatEquipmentRules()
    {
        var metadata = new[]
        {
            new BankClassificationInput("ore_copper", "mining", "採礦", "ores", "礦石", false, null, null, false, null, false, null),
            new BankClassificationInput("sword_bronze", "smithing", "鍛造", "weapons", "武器", false, null, null, true, "主手", false, null),
            new BankClassificationInput("gem_sapphire", null, null, null, null, true, "mining", "採礦", false, null, false, null),
            new BankClassificationInput("loot_fang", null, null, null, null, false, null, null, false, null, true, null),
            new BankClassificationInput("tool_amulet", null, null, null, null, false, null, null, false, null, false, "工具與道具"),
            new BankClassificationInput("bar_empty", "smithing", "鍛造", "bars", "錠", false, null, null, false, null, false, null),
        };

        var index = RecipeClassifier.IndexFromMetadata(metadata, isChinese: true);
        var owned = new List<BankItemDto>
        {
            new() { ItemId = "ore_copper", Name = "銅礦", Quantity = 120 },
            new() { ItemId = "sword_bronze", Name = "青銅劍", Quantity = 1 },
            new() { ItemId = "gem_sapphire", Name = "藍寶石", Quantity = 3 },
            new() { ItemId = "loot_fang", Name = "狼牙", Quantity = 14 },
            new() { ItemId = "tool_amulet", Name = "神秘工具", Quantity = 1 },
            new() { ItemId = "bar_empty", Name = "青銅錠", Quantity = 0 }, // must be omitted
        };

        var icons = new Dictionary<string, string?>();
        var tabs = RecipeClassifier.BuildDynamicTabs(owned, index, icons, isChinese: true);

        // No "Ingredients" or "Quests" tabs allowed
        Assert.DoesNotContain(tabs, t => t.Name.Contains("原料") || t.Name.Contains("任務") || t.Id == "ingredients" || t.Id == "quests");

        // Ores only in Mining (not Smithing)
        var mining = Assert.Single(tabs, t => t.Id == "mining");
        var smithing = Assert.Single(tabs, t => t.Id == "smithing");
        Assert.Contains(mining.Subgroups.SelectMany(s => s.Items), i => i.ItemId == "ore_copper");
        Assert.DoesNotContain(smithing.Subgroups.SelectMany(s => s.Items), i => i.ItemId == "ore_copper");

        // Bonus drop goes under 其他產物 in its skill
        var bonusSub = Assert.Single(mining.Subgroups, s => s.Name == "其他產物");
        Assert.Contains(bonusSub.Items, i => i.ItemId == "gem_sapphire");

        // Empty subgroup (bar_empty qty=0) must vanish
        Assert.DoesNotContain(smithing.Subgroups, s => s.Id == "bars");

        // Equipment appears in BOTH Smithing and Combat -> slot
        var combat = Assert.Single(tabs, t => t.Id == RecipeClassifier.CombatTabId);
        Assert.Contains(smithing.Subgroups.SelectMany(s => s.Items), i => i.ItemId == "sword_bronze");
        Assert.Contains(combat.Subgroups.Where(s => s.Name == "主手").SelectMany(s => s.Items), i => i.ItemId == "sword_bronze");

        // Monster loot under Combat -> 戰利品
        Assert.Contains(combat.Subgroups.Where(s => s.Name == "戰利品").SelectMany(s => s.Items), i => i.ItemId == "loot_fang");

        // Misc under 其他
        var other = Assert.Single(tabs, t => t.Id == RecipeClassifier.OtherTabId);
        Assert.Contains(other.Subgroups.SelectMany(s => s.Items), i => i.ItemId == "tool_amulet");
    }

    [Fact]
    public void BuildDynamicTabs_RemovesEntireTabWhenLastItemSold()
    {
        var metadata = new[]
        {
            new BankClassificationInput("ore_iron", "mining", "採礦", "ores", "礦石", false, null, null, false, null, false, null),
        };
        var index = RecipeClassifier.IndexFromMetadata(metadata, isChinese: true);

        var before = RecipeClassifier.BuildDynamicTabs(
            new[] { new BankItemDto { ItemId = "ore_iron", Name = "鐵礦", Quantity = 1 } },
            index,
            new Dictionary<string, string?>(),
            isChinese: true);
        Assert.Single(before);

        var after = RecipeClassifier.BuildDynamicTabs(
            new[] { new BankItemDto { ItemId = "ore_iron", Name = "鐵礦", Quantity = 0 } },
            index,
            new Dictionary<string, string?>(),
            isChinese: true);
        Assert.Empty(after);
    }
}
