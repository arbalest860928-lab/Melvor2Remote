namespace Melvor2Remote.Core;

public sealed record FoodEntry<T>(T Item, int Quantity, int BaseHealing, string Name, bool IsFavourite, bool IsHidden);

public enum FoodSort { Bank, Alphabetical, Healing }

/// <summary>The game's own food list, so "the next food" is one the player can see and arrange there.</summary>
public static class FoodOrder
{
    /// <summary>
    /// Favourites first, then the order chosen in the game's food menu. Hidden food goes last: the game leaves it out
    /// of its list.
    /// </summary>
    public static List<FoodEntry<T>> InGameOrder<T>(IEnumerable<FoodEntry<T>> foods, FoodSort sort, StringComparer names)
    {
        var groups = foods.OrderBy(f => f.IsHidden).ThenByDescending(f => f.IsFavourite);
        return (sort switch
        {
            FoodSort.Alphabetical => groups.ThenBy(f => f.Name, names),
            FoodSort.Healing => groups.ThenByDescending(f => f.BaseHealing),
            _ => groups
        }).ToList();
    }

    /// <summary>The topmost food that is left. Hidden food is never chosen for the player.</summary>
    public static FoodEntry<T>? Next<T>(IEnumerable<FoodEntry<T>> inGameOrder, T? current) where T : class =>
        inGameOrder.FirstOrDefault(f => f.Quantity > 0 && !f.IsHidden && !ReferenceEquals(f.Item, current));
}
