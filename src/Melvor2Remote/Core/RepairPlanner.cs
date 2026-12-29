namespace Melvor2Remote.Core;

/// <summary>
/// Which worn enclosures the phone offers to repair, and at what price. Repairs cost resources, so the phone
/// only offers those in a critical state; everything else is left for the game itself.
/// </summary>
public static class RepairPlanner
{
    /// <summary>
    /// The game's own line: below 50% an animal's comfort stops counting and it loses 40 of its 100 points of
    /// satisfaction at once. Above it, wear costs little and can wait.
    /// </summary>
    public const double CriticalMaintenance = 0.5;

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
