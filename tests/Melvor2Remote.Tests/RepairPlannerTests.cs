using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

public class RepairPlannerTests
{
    private static (string, RepairTargetDto) Coop(string land) => (land, new RepairTargetDto { Name = "Coop", Maintenance = 0.4 });
    private static IngredientCostDto Wood(long required, long available) => new() { Id = "wood", Required = required, Available = available };

    [Theory]
    [InlineData(0.75, false)]
    [InlineData(0.5, false)]
    [InlineData(0.49, true)]
    [InlineData(0.0, true)]
    public void OnlyBelowHalfIsCritical(double maintenance, bool critical) =>
        Assert.Equal(critical, RepairPlanner.IsCritical(maintenance));

    [Fact]
    public void BestMomentIsTheLastWearStepBeforeAnimalsLoseHappiness()
    {
        // Wears down the way the game does, so rounding errors add up as they do there.
        double maintenance = 1, before;
        do
        {
            before = maintenance;
            maintenance -= 0.01;
            if (maintenance >= 0.75 && maintenance - 0.01 >= 0.75) Assert.False(RepairPlanner.IsWorthRepairing(maintenance));
        } while (maintenance >= 0.75);
        Assert.Equal(0.76, before, 6);
        Assert.True(RepairPlanner.IsWorthRepairing(before));
        Assert.True(RepairPlanner.IsWorthRepairing(maintenance));
    }

    [Fact]
    public void NoPlanWithoutEnclosures() =>
        Assert.Null(RepairPlanner.Build(Array.Empty<(string, RepairTargetDto)>(), Array.Empty<IngredientCostDto>()));

    [Fact]
    public void AddsUpCosts_SoTwoRepairsThatOnlyFitOneByOneAreNotAffordable()
    {
        var plan = RepairPlanner.Build(new[] { Coop("a"), Coop("b") }, new[] { Wood(60, 100), Wood(60, 100) })!;
        var cost = Assert.Single(plan.Costs);
        Assert.Equal(120, cost.Required);
        Assert.True(cost.Insufficient);
        Assert.False(plan.CanAfford);
    }

    [Fact]
    public void PlanIdChangesWithEnclosuresAndCosts_ButNotWithStock()
    {
        string id = RepairPlanner.Build(new[] { Coop("a") }, new[] { Wood(60, 100) })!.PlanId;
        Assert.Equal(id, RepairPlanner.Build(new[] { Coop("a") }, new[] { Wood(60, 90) })!.PlanId);
        Assert.NotEqual(id, RepairPlanner.Build(new[] { Coop("a") }, new[] { Wood(61, 100) })!.PlanId);
        Assert.NotEqual(id, RepairPlanner.Build(new[] { Coop("b") }, new[] { Wood(60, 100) })!.PlanId);
    }
}
