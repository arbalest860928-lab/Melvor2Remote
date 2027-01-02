using GamesByMalcs.Melvor2.Components.Actions;
using GamesByMalcs.Melvor2.Components.Characters;
using GamesByMalcs.Melvor2.Components.CombatFood;
using GamesByMalcs.Melvor2.Core;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Localization;
using Melvor2Remote.Core;

namespace Melvor2Remote.GameBridge;

/// <summary>
/// What the mod does once the chosen food has run out: take the next one, or stop the action before it kills the player.
/// Runs from the action's own tick, which the game also raises while it catches up on offline time. At that point no
/// hit or meal is half done, so changing the food or stopping is as safe as doing it by hand.
/// </summary>
public static class FoodGuard
{
    public enum Outcome { Nothing, Switched, Stopped }

    private const int MaxEatsAtOnce = 16;

    public static bool HasFood(FoodComponent food) =>
        food.SelectedFood != null && food.Inventory.GetQuantity(food.SelectedFood.Item) > 0;

    /// <param name="eatingLineHp">Only read when it is needed.</param>
    public static Outcome Tick(FoodComponent food, ActionComponent action, ICharacterHealth health, bool switchFood, bool stopWithoutFood, Func<int> eatingLineHp)
    {
        if (HasFood(food) || health.Current <= 0) return Outcome.Nothing;

        // Without any choice made by the player there is nothing to continue.
        if (switchFood && food.SelectedFood != null && FindNext(food) is { } next)
        {
            food.SelectFood(next);
            // The game only eats on the next hit, and the last of the old food may have been too little.
            int line = eatingLineHp();
            for (int i = 0; i < MaxEatsAtOnce && health.Current <= line && !health.IsFull && HasFood(food); i++) food.ManualEat();
            return Outcome.Switched;
        }

        if (!stopWithoutFood || health.Current > eatingLineHp()) return Outcome.Nothing;
        action.QueueOrTryStop();
        return Outcome.Stopped;
    }

    public static Item? FindNext(FoodComponent food) => FoodOrder.Next(ListFoods(food), food.SelectedFood?.Item)?.Item;

    /// <summary>All food in the bank, as the game's food menu lists it for this owner.</summary>
    public static List<FoodEntry<Item>> ListFoods(FoodComponent food)
    {
        var sort = food.ItemSortOrder switch
        {
            FoodSortOrder.Alphabetical => FoodSort.Alphabetical,
            FoodSortOrder.Healing => FoodSort.Healing,
            _ => FoodSort.Bank
        };
        var foods = new List<FoodEntry<Item>>();
        foreach (var stack in food.Inventory.Stacks)
        {
            if (stack.Quantity <= 0 || stack.Item == null || !stack.Item.Capabilities.TryGet<FoodCapability>(out var capability)) continue;
            foods.Add(new FoodEntry<Item>(stack.Item, stack.Quantity, capability.BaseHealing,
                sort == FoodSort.Alphabetical ? stack.Item.DisplayName.GetPluralText(1) : "",
                food.IsItemFavourited(stack.Item), food.IsItemHidden(stack.Item)));
        }
        return FoodOrder.InGameOrder(foods, sort, sort == FoodSort.Alphabetical ? StringComparer.Create(Locale.Current, true) : StringComparer.Ordinal);
    }
}
