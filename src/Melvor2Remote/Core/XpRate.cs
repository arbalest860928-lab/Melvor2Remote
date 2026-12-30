namespace Melvor2Remote.Core;

/// <summary>
/// The average time each skill needs until it gives experience, worked out from the odds the game rolls with.
/// Pure math, so it can be tested without the game. Milliseconds in, experience per second out.
/// </summary>
public static class XpRate
{
    /// <summary>One obstacle of an agility path. A shortcut takes no time and never fails.</summary>
    public readonly record struct Obstacle(double Ms, double SuccessChance, double SkipChance, double RepeatChance, bool IsShortcut);

    public static double PerSecond(double xp, double averageMs) =>
        xp > 0 && averageMs > 0 && double.IsFinite(averageMs) ? xp / (averageMs / 1000.0) : 0;

    /// <summary>Average actions for a number of steps when each action has a chance to do two at once.</summary>
    public static double AverageActions(int steps, double doubleStepChance)
    {
        double twoBack = 0, oneBack = 0;
        for (int i = 1; i <= steps; i++)
            (twoBack, oneBack) = (oneBack, 1 + doubleStepChance * twoBack + (1 - doubleStepChance) * oneBack);
        return oneBack;
    }

    /// <summary>Average hits to cut a tree. Weak spots, double damage and instant cuts only roll above 1 health.</summary>
    public static double AverageTreeHits(int maxHealth, int weakSpotDamage, double instantChance, double weakSpotChance, double doubleChance)
    {
        if (maxHealth <= 0) return 1;
        var hits = new double[maxHealth + 1];
        double After(int health, int damage) => hits[Math.Max(0, health - damage)];
        hits[1] = 1;
        for (int h = 2; h <= maxHealth; h++)
        {
            double normal = (1 - doubleChance) * After(h, 1) + doubleChance * After(h, 2);
            double weak = (1 - doubleChance) * After(h, weakSpotDamage) + doubleChance * After(h, weakSpotDamage * 2);
            hits[h] = 1 + (1 - instantChance) * ((1 - weakSpotChance) * normal + weakSpotChance * weak);
        }
        return hits[maxHealth];
    }

    /// <summary>Average hits to break a rock. A hit that does not break it fills the bar by the same chance, and a full bar breaks it.</summary>
    public static double AverageRockHits(double breakChance, double barStart)
    {
        if (breakChance <= 0) return double.PositiveInfinity;
        double hits = 0, stillWhole = 1;
        for (double bar = barStart; ;)
        {
            hits += stillWhole;
            stillWhole *= 1 - breakChance;
            bar += breakChance;
            if (bar >= 0.9999 || stillWhole < 1e-9) return hits;
        }
    }

    /// <summary>Average time of a theft. A failed try costs its time, and the stun when that is not avoided.</summary>
    public static double AverageTheftMs(int stages, double skipStageChance, double successChance, double intervalMs, double stunMs, double avoidStunChance)
    {
        if (successChance <= 0) return double.PositiveInfinity;
        double failsPerSuccess = (1 - successChance) / successChance;
        return AverageActions(stages, skipStageChance) * (intervalMs + failsPerSuccess * (intervalMs + (1 - avoidStunChance) * stunMs));
    }

    /// <summary>Average time to finish an agility path. A fail starts the path over, unless the obstacle may be tried again.</summary>
    public static double AverageCourseMs(IReadOnlyList<Obstacle> path)
    {
        // Time left at obstacle i is own + restart × (time left at the first obstacle), worked out from the last one back.
        (double Own, double Restart) next = (0, 0), afterNext = (0, 0);
        for (int i = path.Count - 1; i >= 0; i--)
        {
            double skipNext = i + 1 < path.Count ? path[i + 1].SkipChance : 0;
            (double Own, double Restart) passed = (skipNext * afterNext.Own + (1 - skipNext) * next.Own, skipNext * afterNext.Restart + (1 - skipNext) * next.Restart);
            var o = path[i];
            var here = passed;
            if (!o.IsShortcut)
            {
                double fail = 1 - o.SuccessChance;
                double leaves = 1 - fail * o.RepeatChance;
                if (leaves <= 0) return double.PositiveInfinity;
                here = ((o.Ms + o.SuccessChance * passed.Own) / leaves, (o.SuccessChance * passed.Restart + fail * (1 - o.RepeatChance)) / leaves);
            }
            (next, afterNext) = (here, next);
        }
        return next.Restart >= 1 - 1e-12 ? double.PositiveInfinity : next.Own / (1 - next.Restart);
    }

    /// <summary>
    /// Average time of a hunt: survey until tracks are found (the third try always finds them), follow them, and
    /// set the trap. After an escape the trap is tried again at once or after some more tracking, with better odds.
    /// </summary>
    public static double AverageHuntMs(
        double surveyMs, double findTracksChance,
        int minSteps, int maxSteps, double skipStepChance, double trackMs,
        double trapMs, double trapChance, double trapChancePerFail, double retryAtOnceChance, int stepsAfterFail)
    {
        double noTracks = 1 - findTracksChance;
        double survey = (1 + noTracks + noTracks * noTracks) * surveyMs;
        double steps = 0;
        for (int n = minSteps; n <= maxSteps; n++) steps += AverageActions(n, skipStepChance);
        steps /= Math.Max(1, maxSteps - minSteps + 1);

        double retry = (1 - retryAtOnceChance) * AverageActions(stepsAfterFail, skipStepChance) * trackMs + trapMs;
        double retries = 0, notCaught = 1;
        for (int fails = 0; notCaught > 1e-6; fails++)
        {
            double chance = Math.Clamp(trapChance + fails * trapChancePerFail, 0, 1);
            if (chance <= 0 && trapChancePerFail <= 0) return double.PositiveInfinity;
            notCaught *= 1 - chance;
            retries += notCaught;
            if (fails > 10_000) return double.PositiveInfinity;
        }
        return survey + steps * trackMs + trapMs + retries * retry;
    }

    /// <summary>
    /// Marks the entry with the most experience per second that the player can start right now, and its category so it
    /// can be found. Marks nothing when there is none.
    /// </summary>
    public static void MarkBest(SkillListEntryDto skill)
    {
        var candidates = skill.Categories
            .SelectMany(c => c.Subcategories.SelectMany(s => s.Recipes), (Category, Recipe) => (Category, Recipe))
            .Where(x => !x.Recipe.IsLocked && x.Recipe.CanStart && x.Recipe.Details?.XpPerSecond > 0)
            .OrderByDescending(x => x.Recipe.Details!.XpPerSecond);
        foreach (var (category, recipe) in candidates)
        {
            // The game's own check costs more, so it runs from the best one down and nearly always stops at the first.
            if (recipe.GameCanStart?.Invoke() == false) continue;
            recipe.IsBestXp = true;
            category.HasBestXp = true;
            return;
        }
    }
}
