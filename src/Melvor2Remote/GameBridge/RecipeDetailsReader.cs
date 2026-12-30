using GamesByMalcs.Melvor2.Components.ArtisanAction;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Core;
using GamesByMalcs.Melvor2.Core.TickTimer;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Entities.Agility;
using GamesByMalcs.Melvor2.Entities.Astrology;
using GamesByMalcs.Melvor2.Entities.Cooking;
using GamesByMalcs.Melvor2.Entities.Firemaking;
using GamesByMalcs.Melvor2.Entities.Fishing;
using GamesByMalcs.Melvor2.Entities.Herblore;
using GamesByMalcs.Melvor2.Entities.Hunting;
using GamesByMalcs.Melvor2.Entities.Mining;
using GamesByMalcs.Melvor2.Entities.Thieving;
using GamesByMalcs.Melvor2.Entities.Woodcutting;
using Melvor2Remote.Core;

namespace Melvor2Remote.GameBridge;

/// <summary>
/// Reads the numbers behind a skill entry. The game keeps them up to date with the player's own bonuses, so this
/// only reads finished values. With <paramref name="rate"/> off the average is not worked out at all.
/// </summary>
internal static class RecipeDetailsReader
{
    private static readonly Dictionary<Item, double> TrapChancePerFail = new();

    public static RecipeDetailsDto Read(WoodcuttingTree t, bool rate, IconCache icons) => new()
    {
        SellPrice = SellPrice(t.Recipe.Product?.Item),
        SellIconUrl = SellIcon(t.Recipe.Product?.Item, icons),
        TreeHealth = t.Stats.MaxHealth.Value,
        Xp = Xp(t.Stats.Experience),
        IntervalSeconds = Seconds(t.Stats.Interval.Value),
        XpPerSecond = !rate ? null : XpRate.PerSecond(Xp(t.Stats.Experience), Ticked(t.Stats.Interval.Value) * XpRate.AverageTreeHits(
            t.Stats.MaxHealth.Value,
            WoodcuttingActionComponent.BaseWeakSpotDamage + (int)(WoodcuttingActionComponent.MaxHitpointsWeakSpotDamage * t.Stats.MaxHealth.Value),
            Chance(t.Stats.InstantCutChance.Total.Value), Chance(t.Stats.WeakSpotChance.Total.Value), Chance(t.Stats.DoubleDamageChance.Total.Value)))
    };

    public static RecipeDetailsDto Read(MiningRock r, bool rate, IconCache icons) => new()
    {
        SellPrice = SellPrice(r.Recipe.Product?.Item),
        SellIconUrl = SellIcon(r.Recipe.Product?.Item, icons),
        BreakChance = r.Stats.RockBreakChance.Value,
        Xp = Xp(r.Stats.Experience),
        IntervalSeconds = Seconds(r.Stats.Interval.Value),
        // Shattering a rock gives double experience.
        XpPerSecond = !rate ? null : XpRate.PerSecond(Xp(r.Stats.Experience) * (1 + Chance(r.Stats.ShatterChance.Total.Value)),
            Ticked(r.Stats.Interval.Value) * XpRate.AverageRockHits(r.Stats.RockBreakChance.Value, r.Stats.MinimumProspecting.Value))
    };

    public static RecipeDetailsDto Read(ActiveFishingRecipe f, bool rate, IconCache icons)
    {
        var (min, max) = f.Stats.Interval.Value;
        // With several fish there is no single price.
        Item? onlyFish = f.Recipe.RandomProducts.Items.Count() == 1 ? f.Recipe.RandomProducts.Items.First().Item : null;
        return new()
        {
            SellPrice = SellPrice(onlyFish),
            SellIconUrl = SellIcon(onlyFish, icons),
            Xp = Xp(f.Stats.Experience),
            IntervalSeconds = Seconds(min),
            MaxIntervalSeconds = Seconds(max),
            XpPerSecond = !rate ? null : XpRate.PerSecond(Xp(f.Stats.Experience), (min + max) / 2)
        };
    }

    public static RecipeDetailsDto Read(ActiveArtisanRecipe a, bool rate, IconCache icons) => new()
    {
        SellPrice = SellPrice(a.Recipe.Products.FirstOrDefault()?.Item),
        SellIconUrl = SellIcon(a.Recipe.Products.FirstOrDefault()?.Item, icons),
        Steps = a.Stats.Steps.Value,
        Xp = Xp(a.Stats.Experience),
        IntervalSeconds = Seconds(a.Stats.Interval.Value),
        XpPerSecond = !rate ? null : XpRate.PerSecond(Xp(a.Stats.Experience) * RewardModeXp(a),
            Ticked(a.Stats.Interval.Value) * XpRate.AverageActions(a.Stats.Steps.Value, Chance(a.Stats.SkipStepChance.Total.Value)))
    };

    public static RecipeDetailsDto Read(ActiveCookingRecipe c, bool rate, IconCache icons) => new()
    {
        SellPrice = SellPrice(c.Recipe.Products.FirstOrDefault()?.Item),
        SellIconUrl = SellIcon(c.Recipe.Products.FirstOrDefault()?.Item, icons),
        SuccessChance = c.Stats.SuccessChance.Value,
        Xp = Xp(c.Stats.Experience),
        IntervalSeconds = Seconds(c.Stats.Interval.Value),
        XpPerSecond = !rate ? null : XpRate.PerSecond(Xp(c.Stats.Experience) * c.Stats.SuccessChance.Value, Ticked(c.Stats.Interval.Value))
    };

    public static RecipeDetailsDto Read(ActiveFiremakingRecipe f, bool rate) => new()
    {
        Xp = Xp(f.Stats.Experience),
        IntervalSeconds = Seconds(f.Stats.Interval.Value),
        XpPerSecond = !rate ? null : XpRate.PerSecond(Xp(f.Stats.Experience), Ticked(f.Stats.Interval.Value))
    };

    public static RecipeDetailsDto Read(ActiveHerbloreRecipe h, bool rate, IconCache icons) => new()
    {
        SellPrice = SellPrice(h.Recipe.Products.FirstOrDefault()?.Item),
        SellIconUrl = SellIcon(h.Recipe.Products.FirstOrDefault()?.Item, icons),
        Xp = Xp(h.Stats.Experience),
        IntervalSeconds = Seconds(h.Stats.Interval.Value),
        BatchSize = h.MaxBottledCount,
        // Every bottle gives the experience, the three steps before are done once for all of them.
        XpPerSecond = !rate ? null : XpRate.PerSecond(Xp(h.Stats.Experience) * h.MaxBottledCount,
            Ticked(h.Stats.PreparingInterval.Value) + Ticked(h.Stats.HeatingInterval.Value) + Ticked(h.Stats.StirringInterval.Value)
            + Ticked(h.Stats.BottlingInterval.Value) * h.MaxBottledCount)
    };

    public static RecipeDetailsDto Read(ActiveThievingRecipe t, bool rate) => new()
    {
        SuccessChance = t.Stats.SuccessChance.Value,
        Stages = t.Stats.MaxStages.Value > 1 ? t.Stats.MaxStages.Value : null,
        Xp = Xp(t.Stats.Experience),
        IntervalSeconds = Seconds(t.Stats.Interval.Value),
        XpPerSecond = !rate ? null : XpRate.PerSecond(Xp(t.Stats.Experience), XpRate.AverageTheftMs(
            t.Stats.MaxStages.Value, Chance(t.Stats.SkipStageChance.Total.Value), t.Stats.SuccessChance.Value,
            Ticked(t.Stats.Interval.Value), Ticked(t.Stats.StunInterval.Value), Chance(t.Stats.StunAvoidanceChance.Total.Value)))
    };

    /// <summary>The chosen path is what the player would run. Without one, the course counts for its best path.</summary>
    public static RecipeDetailsDto Read(ActiveAgilityCourse c, bool rate)
    {
        var path = c.SelectedPath;
        return new()
        {
            Xp = path == null ? 0 : Xp(path.Stats.Experience),
            XpPerSecond = !rate ? null : path != null ? PathRate(path) : c.ActivePaths.Values.Select(PathRate).DefaultIfEmpty(0).Max()
        };
    }

    public static RecipeDetailsDto Read(ActiveAstrologyConstellation c, bool rate) => new()
    {
        Xp = Xp(c.Stats.Experience),
        IntervalSeconds = Seconds(c.Stats.Interval.Value),
        XpPerSecond = !rate ? null : XpRate.PerSecond(Xp(c.Stats.Experience), Ticked(c.Stats.Interval.Value))
    };

    public static RecipeDetailsDto Read(ActiveHuntingAnimal a, bool rate)
    {
        var s = a.Stats;
        double xp = Xp(s.Experience);
        return new()
        {
            SuccessChance = s.TrappingSuccessChance.Value,
            Xp = xp * 0.5, // The range the game itself shows.
            MaxXp = xp * 1.5,
            IntervalSeconds = Seconds(s.TrackingInterval.Value.Min),
            MaxIntervalSeconds = Seconds(s.TrackingInterval.Value.Max),
            TrapSeconds = Seconds(s.TrappingInterval.Value.Min),
            MaxTrapSeconds = Seconds(s.TrappingInterval.Value.Max),
            XpPerSecond = rate ? HuntRate(a) : null
        };
    }

    private static double HuntRate(ActiveHuntingAnimal a)
    {
        var s = a.Stats;
        var trap = a.TraplessEnabled ? null : a.SelectedTrap;
        double perFail = trap == null ? 0 : ChancePerFail(trap);
        // The chance already includes the escapes of the hunt going on, which do not carry over to the next one.
        double trapChance = s.TrappingSuccessChance.Value - perFail * a.TrapFailCount;
        var (min, max) = s.TrackingSteps.Value;
        if (!a.JournalEntry.IsDiscovered) min = max *= 4;
        // Size and weight are each rolled between 50% and 130% of the average, plus 1% per level of the animal.
        double averageSize = 0.9 + a.JournalEntry.Experience.Level / 100.0;
        return XpRate.PerSecond(Xp(s.Experience) * averageSize, XpRate.AverageHuntMs(
            Ticked(s.SurveyInterval.Value), s.TrackingSuccessChance.Value,
            min, max, Chance(s.SkipTrackingStepChance.Total.Value), (s.TrackingInterval.Value.Min + s.TrackingInterval.Value.Max) / 2,
            (s.TrappingInterval.Value.Min + s.TrappingInterval.Value.Max) / 2, trapChance, perFail,
            Chance(s.TrappingReattemptChance.Total.Value), s.TrackingSteps.Value.Min));
    }

    private static double ChancePerFail(Item trap)
    {
        if (TrapChancePerFail.TryGetValue(trap, out double chance)) return chance;
        if (trap.Capabilities.TryGet<HuntingTrapCapability>(out var capability) && capability.FailBonuses != null)
            chance = capability.FailBonuses.CreateModifiers(null).Component
                .Where(m => m.Stat.Name == nameof(HuntingActionStats.FlatTrappingSuccessChance)).Sum(m => m.Value);
        return TrapChancePerFail[trap] = chance;
    }

    private static double PathRate(ActiveAgilityCoursePath path) => XpRate.PerSecond(Xp(path.Stats.Experience), XpRate.AverageCourseMs(
        path.Obstacles.Select(o => new XpRate.Obstacle(Ticked(o.Stats.Interval.Value), o.GetSuccessChance(),
            Chance(o.Stats.SkipObstacleChance.Total.Value), Chance(o.Stats.RepeatFailedObstacleChance.Total.Value), o.ShortcutCreated)).ToList()));

    /// <summary>The Sacrificial Anvil sometimes gives extra experience. Only its first roll counts for that.</summary>
    private static double RewardModeXp(ActiveArtisanRecipe a) =>
        a.CurrentRewardMode is SacrificialAnvilRewardMode { TotalWeight: > 0 } anvil
            ? 1 + (anvil.BonusXpMultiplier - 1) * anvil.BonusXpWeight / anvil.TotalWeight
            : 1;

    private static double Xp(ExperienceStats stats) => stats.XpToAdd.Value;
    private static double Chance(double value) => Math.Clamp(value, 0, 1);
    private static double Seconds(double ms) => Math.Round(ms / 1000.0, 2);
    /// <summary>The game counts in ticks, so what an action really takes is rounded to them.</summary>
    private static double Ticked(double ms) => TickTimer.TicksToMS(Math.Max(1, TickTimer.MSToTicks(ms)));
    private static long? SellPrice(Item? item) => item?.SellsFor.Quantity;

    private static string? SellIcon(Item? item, IconCache icons) =>
        item?.SellsFor.Currency is { } currency ? icons.Register("cur_" + currency.Id, currency.Icon) : null;
}
