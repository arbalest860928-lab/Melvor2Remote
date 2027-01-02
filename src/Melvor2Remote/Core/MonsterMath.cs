namespace Melvor2Remote.Core;

/// <summary>
/// One kind of hit the player's attacks can land, rolled evenly between two numbers.
/// </summary>
/// <param name="PerTurn">How many of these an average turn has.</param>
/// <param name="LandChance">Chance that it hits.</param>
/// <param name="Multiplier">What percentages and resistance leave of it. Ward and armour come after that.</param>
public sealed record HitKind(double PerTurn, double LandChance, int Min, int Max, double Multiplier);

public sealed class FightPlan
{
    public required IReadOnlyList<HitKind> Hits { get; init; }
    /// <summary>Time before the first hit of a turn.</summary>
    public required double TurnMs { get; init; }
    /// <summary>Average time an attack adds between its own hits.</summary>
    public double ExtraMsPerTurn { get; init; }
    public double CritChance { get; init; }
    public double CritMultiplier { get; init; } = 1;
    /// <summary>Chance that the enemy takes no damage from a hit.</summary>
    public double NegationChance { get; init; }
    public required int Hp { get; init; }
    public int Ward { get; init; }
    public double WardPerHit { get; init; } = 1;
    public int Armour { get; init; }
}

/// <summary>What the enemy can do to the player, before ward and armour.</summary>
/// <param name="Hit">Its biggest hit without any effect.</param>
/// <param name="WorstHit">Its biggest hit with every effect it can apply.</param>
/// <param name="WorstTick">The biggest single tick of damage over time.</param>
/// <param name="HitsRightAfterEffect">True when an effect that raises its damage can come together with the hit.</param>
public readonly record struct EnemyDanger(int Hit, int WorstHit, int WorstTick, bool HitsRightAfterEffect);

/// <summary>Works out how fast an enemy dies and whether it can kill. Uses the game's rules (v0.11.9), but no game types.</summary>
public static class MonsterMath
{
    /// <summary>What every group contains.</summary>
    public static HashSet<T> InAll<T>(IEnumerable<IEnumerable<T>> groups)
    {
        HashSet<T>? common = null;
        foreach (var group in groups)
        {
            if (common == null) common = new(group);
            else common.IntersectWith(group);
        }
        return common ?? new();
    }

    private const int MaxRolls = 48;
    private const int MaxSteps = 1024;

    /// <summary>Average time from the start of the fight to the kill. Infinity when the enemy cannot be killed.</summary>
    public static double KillMs(FightPlan plan)
    {
        double perTurn = plan.Hits.Sum(h => h.PerTurn);
        if (perTurn <= 0 || plan.Hp <= 0) return double.PositiveInfinity;

        var rolls = new List<(double Raw, double Multiplier, double Weight)>();
        double crit = Math.Clamp(plan.CritChance, 0, 1);
        foreach (var hit in plan.Hits)
        {
            double chance = hit.PerTurn / perTurn * Math.Clamp(hit.LandChance, 0, 1) * (1 - Math.Clamp(plan.NegationChance, 0, 1));
            if (chance <= 0) continue;
            int min = Math.Min(hit.Min, hit.Max), count = Math.Min(hit.Max - min + 1, MaxRolls);
            for (int i = 0; i < count; i++)
            {
                int raw = count == 1 ? hit.Max : min + (int)Math.Round((double)(hit.Max - min) * i / (count - 1));
                if (raw <= 0) continue; // The game deals nothing at all then.
                if (crit < 1) rolls.Add((raw, hit.Multiplier, chance / count * (1 - crit)));
                if (crit > 0) rolls.Add(((int)(raw * plan.CritMultiplier), hit.Multiplier, chance / count * crit));
            }
        }
        double lands = rolls.Sum(r => r.Weight);
        if (lands <= 1e-9) return double.PositiveInfinity;

        List<(int Damage, double Weight)> Damages(double wardFactor, int armour) =>
            rolls.GroupBy(r => (int)Math.Max(r.Raw * r.Multiplier * wardFactor - armour, 1))
                .Select(g => (g.Key, g.Sum(r => r.Weight) / lands)).ToList();
        // A hit that still does as much as the armour after losing the armour breaks it.
        double BreakChance(double wardFactor) =>
            rolls.Where(r => Math.Max(r.Raw * r.Multiplier * wardFactor - plan.Armour, 1) >= plan.Armour).Sum(r => r.Weight) / lands;

        // While the enemy has ward or armour, follow the average hit by hit.
        double hits = 0, hp = plan.Hp, ward = Math.Max(0, plan.Ward), armoured = plan.Armour > 0 ? 1 : 0;
        while (hp > 0 && ward > 0)
        {
            double factor = 1 - ward / plan.Ward;
            hp -= armoured * Mean(Damages(factor, plan.Armour)) + (1 - armoured) * Mean(Damages(factor, 0));
            if (armoured > 0) armoured *= 1 - BreakChance(factor);
            ward -= Math.Max(1, plan.WardPerHit);
            hits++;
        }
        if (hp > 0 && armoured > 0)
        {
            double breaks = BreakChance(1), slow = Mean(Damages(1, plan.Armour)), fast = Mean(Damages(1, 0));
            for (int i = 0; i < 2000 && breaks > 0 && hp > 0 && armoured > 0.01; i++)
            {
                hp -= armoured * slow + (1 - armoured) * fast;
                armoured *= 1 - breaks;
                hits++;
            }
        }
        if (hp > 0) hits += HitsToKill((int)Math.Ceiling(hp), Damages(1, armoured > 0.5 ? plan.Armour : 0));

        double attempts = Math.Max(1, hits / lands);
        return plan.TurnMs + (attempts - 1) * (plan.TurnMs + plan.ExtraMsPerTurn) / perTurn;
    }

    /// <summary>Average number of hits that takes the health to 0. Damage beyond that is lost.</summary>
    private static double HitsToKill(int hp, List<(int Damage, double Weight)> damages)
    {
        double mean = Mean(damages);
        int max = damages.Max(d => d.Damage);
        if (hp > 8L * max)
        {
            double square = damages.Sum(d => (double)d.Damage * d.Damage * d.Weight);
            return (hp + (square / mean - 1) / 2) / mean;
        }

        int steps = Math.Min(hp, MaxSteps);
        double size = (double)hp / steps;
        var scaled = damages.GroupBy(d => Math.Clamp((int)Math.Round(d.Damage / size), 1, steps))
            .Select(g => (Damage: g.Key, Weight: g.Sum(d => d.Weight))).ToArray();
        var hits = new double[steps + 1];
        for (int h = 1; h <= steps; h++)
        {
            double sum = 1;
            foreach (var (damage, weight) in scaled)
                if (damage < h) sum += weight * hits[h - damage];
            hits[h] = sum;
        }
        return hits[steps];
    }

    private static double Mean(List<(int Damage, double Weight)> damages) => damages.Sum(d => d.Damage * d.Weight);

    public static double XpPerHour(double xpPerKill, double killMs, double spawnMs) =>
        double.IsFinite(killMs) && killMs + spawnMs > 0 ? xpPerKill / (killMs + spawnMs) * 3_600_000 : 0;

    /// <summary>
    /// The game eats right after every loss of health, once that leaves the health at the eating line or below. Health
    /// above the line so survives anything up to the line. This is the line of the game with the shop's upgrades. A
    /// custom line only counts when it is lower, and Optimal, which keeps its own line just above the enemy's hit,
    /// must also survive what it does not plan for.
    /// </summary>
    public static bool IsSafe(EnemyDanger danger, int maxHp, double gameLine, AutoEatMode mode, int customPercent)
    {
        if (mode == AutoEatMode.Custom) gameLine = Math.Min(gameLine, customPercent / 100.0);
        int line = (int)Math.Round(gameLine * maxHp);
        if (line <= 0 || line >= maxHp || danger.WorstHit > line || danger.WorstTick > line) return false;
        if (mode != AutoEatMode.Optimal) return true;
        int optimalLine = Math.Max(danger.Hit, (int)Math.Floor(maxHp * 0.05));
        return danger.WorstTick <= optimalLine && (!danger.HitsRightAfterEffect || danger.WorstHit <= optimalLine);
    }
}
