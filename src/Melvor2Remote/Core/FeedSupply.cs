namespace Melvor2Remote.Core;

/// <summary>Works out how long the feed in the bank lasts for all ranching animals together.</summary>
public static class FeedSupply
{
    /// <param name="perMeal">For each feed item: how many are in the bank and how many one meal of all animals takes.</param>
    /// <returns>
    /// Seconds until a meal cannot be served in full, and whether that is already the next meal.
    /// Null when no animal eats anything (grazing animals, or no animals at all).
    /// </returns>
    public static (double Seconds, bool NextMealShort)? Compute(
        IEnumerable<(long Owned, long Needed)> perMeal, double secondsToNextMeal, double mealIntervalSeconds)
    {
        long meals = long.MaxValue;
        foreach (var (owned, needed) in perMeal)
        {
            if (needed > 0) meals = Math.Min(meals, Math.Max(0, owned) / needed);
        }
        if (meals == long.MaxValue) return null;
        return (Math.Max(0, secondsToNextMeal) + meals * Math.Max(0, mealIntervalSeconds), meals == 0);
    }
}
