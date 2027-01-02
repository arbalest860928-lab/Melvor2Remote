namespace Melvor2Remote.Core;

/// <summary>
/// Which worn enclosures the phone offers to repair, and at what price. Repairs cost resources, so the phone
/// offers none before the moment a repair is worth most.
/// </summary>
public static class RepairPlanner
{
    /// <summary>
    /// The game's own line: below 50% an animal's comfort stops counting and it loses 40 of its 100 points of
    /// satisfaction at once. The smaller loss that starts below 75% is what <see cref="BestMaintenance"/> avoids.
    /// </summary>
    public const double CriticalMaintenance = 0.5;

    /// <summary>
    /// Wear takes 1% at a time. An animal's happiness, which scales its produce and XP, takes no harm from wear
    /// until the step from 76% to 75%, which costs 7.5 points at once. Of each build cost the game takes a
    /// thousandth, rounded down, per missing 1%, but at least one in total. So a cost under 1,000 is the same
    /// at any wear and a larger one the same per 1%: waiting until 76% gets the most out of a repair for free,
    /// while waiting longer saves at most one of each cost per repair and loses produce. Halfway to 77%, because the value is a
    /// running difference and never exactly 0.76.
    /// </summary>
    public const double BestMaintenance = 0.765;

    /// <summary>True from the last step before wear costs produce, and for as long as the repair is put off.</summary>
    public static bool IsWorthRepairing(double maintenance) => maintenance < BestMaintenance;

    public static bool IsCritical(double maintenance) => maintenance < CriticalMaintenance;

    /// <param name="enclosures">The enclosures to repair, with the id of the land each stands on.</param>
    /// <param name="costs">What each single repair takes; the same item may appear several times.</param>
    public static RepairPlanDto? Build(
        IReadOnlyList<(string LandId, RepairTargetDto Target)> enclosures, IEnumerable<IngredientCostDto> costs)
    {
        if (enclosures.Count == 0) return null;
        var totals = new List<IngredientCostDto>();
        foreach (var same in costs.GroupBy(c => (c.IsCurrency, c.Id)))
        {
            var first = same.First();
            long required = same.Sum(c => c.Required);
            totals.Add(new IngredientCostDto
            {
                Id = first.Id, Name = first.Name, IconUrl = first.IconUrl, IsCurrency = first.IsCurrency,
                Available = first.Available, Required = required, Insufficient = first.Available < required
            });
        }
        return new RepairPlanDto
        {
            // Names exactly what is confirmed, so a plan that changed since it was shown is not carried out.
            PlanId = string.Join(",", enclosures.Select(e => e.LandId)) + "=" + string.Join(",", totals.Select(c => $"{c.Id}:{c.Required}")),
            Enclosures = enclosures.Select(e => e.Target).ToList(),
            Costs = totals,
            CanAfford = totals.All(c => !c.Insufficient)
        };
    }
}
