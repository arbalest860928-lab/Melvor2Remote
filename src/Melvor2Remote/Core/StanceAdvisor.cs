namespace Melvor2Remote.Core;

/// <summary>
/// Compares the stances of one weapon against one enemy. Melee beats ranged beats magic beats melee is decided by the
/// weapon, so it is the same for all its stances. What differs is the chance to hit: every stance has its own
/// accuracy bonus, and every enemy evades each stance differently.
/// </summary>
public static class StanceAdvisor
{
    /// <summary>Differences below this do not show in the rounded number, so they are no advantage.</summary>
    private const double Tolerance = 0.0005;

    /// <summary>The game's own formula (v0.11.9).</summary>
    public static double HitChance(int accuracy, int evasion, double flatBonus)
    {
        accuracy = Math.Max(1, accuracy);
        evasion = Math.Max(1, evasion);
        double chance = accuracy >= evasion ? 1.0 - evasion / 2.0 / accuracy : accuracy / 2.0 / evasion;
        return Math.Clamp(chance + flatBonus, 0.0, 1.0);
    }

    /// <summary>The game's own formula (v0.11.9).</summary>
    public static int Accuracy(double effectiveLevel, double accuracyBonus, double percentBonus, int darknessPenalty)
    {
        int rating = (int)Math.Floor((effectiveLevel + 9.0) * (accuracyBonus + 64.0));
        return Math.Max((int)(Math.Floor(rating * (1.0 + percentBonus)) * (1.0 - 0.05 * Math.Clamp(darknessPenalty, 0, 20))), 1);
    }

    /// <summary>"best", "worst" or "" for each chance. All are "" when no stance is better than another.</summary>
    public static IReadOnlyList<string> Matchups(IReadOnlyList<double> chances)
    {
        if (chances.Count == 0) return Array.Empty<string>();
        double max = chances.Max(), min = chances.Min();
        if (max - min < Tolerance) return chances.Select(_ => "").ToList();
        return chances.Select(c => max - c < Tolerance ? "best" : c - min < Tolerance ? "worst" : "").ToList();
    }

    /// <summary>The stance to use. Keeps the current one when it is as good as the best, as a change also changes which skills gain XP.</summary>
    public static int Pick(IReadOnlyList<double> chances, int current)
    {
        if (chances.Count == 0) return current;
        double max = chances.Max();
        if (current >= 0 && current < chances.Count && max - chances[current] < Tolerance) return current;
        for (int i = 0; i < chances.Count; i++)
            if (chances[i] == max) return i;
        return current;
    }
}
