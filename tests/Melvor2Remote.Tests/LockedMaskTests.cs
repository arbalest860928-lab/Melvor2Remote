using System.Text.Json;
using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

public class LockedMaskTests
{
    private static SkillRecipeDto Maple() => new()
    {
        Id = "r",
        CategoryId = "trees",
        Name = "Maple Tree",
        IconUrl = "/api/icon/r",
        IsLocked = true,
        BlockedReason = "Maple needs more",
        IntervalSeconds = 3,
        UnlockConditions = new() { "Woodcutting level 35" },
        ItemInfo = new RecipeCountInfoDto { Ingredients = new() { new IngredientCostDto { Name = "Maple seed" } } },
        Fishing = new FishingSpotDto { Fish = new() { new ItemChanceDto { Name = "Maple fish" } } },
        Trap = new HuntingTrapDto { OptionIds = new() { "Maple trap" } }
    };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MaskedRecipeSendsNothingButShapeAndRequirements(bool keepShape)
    {
        var r = LockedMask.Apply(Maple(), "Locked", keepShape);
        Assert.Equal("Locked", r.Name);
        Assert.Equal(keepShape ? "/api/icon/r" : null, r.IconUrl);
        Assert.Equal(keepShape, r.IsSilhouette);
        Assert.Equal("Woodcutting level 35", Assert.Single(r.UnlockConditions));
        Assert.True(r.IsMasked && r.IsLocked && !r.CanStart);
        Assert.DoesNotContain("Maple", JsonSerializer.Serialize(r));
    }

    [Fact]
    public void MaskedBuffAndEnemyDropTheirDetails()
    {
        var b = LockedMask.Apply(new BuffEntryDto { Name = "Secret", IconUrl = "/i", Effects = new() { "Secret +5" }, CostText = "Secret", UnlockConditions = new() { "Level 40" } }, zh: true);
        Assert.Equal("鎖定", b.Name);
        Assert.Equal("Level 40", Assert.Single(b.UnlockConditions));
        Assert.DoesNotContain("Secret", JsonSerializer.Serialize(b));

        var e = LockedMask.Apply(new CombatEnemyDto { Name = "Secret", IconUrl = "/i", CombatLevel = 68, MaxHp = 650 }, zh: false);
        Assert.Equal("Locked", e.Name);
        Assert.Null(e.IconUrl);
        Assert.Equal(0, e.CombatLevel);
        Assert.Equal(0, e.MaxHp);
    }
}
