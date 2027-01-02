namespace Melvor2Remote.Core;

/// <summary>
/// How much of this mod's own content the player wants on top of what the game itself shows.
/// 0: only the game's content. 1: also the mod's information. 2: also the mod's features, which can affect gameplay.
/// </summary>
public static class ExtraContent
{
    public const int GameOnly = 0;
    public const int Information = 1;
    public const int Features = 2;

    /// <summary>Level of a new installation.</summary>
    public const int DefaultLevel = GameOnly;

    /// <summary>
    /// Settings saved by a version without levels had everything switched on. Keep it that way, so an update
    /// never takes away a feature in use, such as an eating strategy the character relies on.
    /// </summary>
    public const int LevelBeforeLevelsExisted = Features;

    private static readonly HashSet<string> InformationAlerts = new(StringComparer.Ordinal) { "no_food", "low_food", "oneshot", "idle" };

    public static bool IsValid(int level) => level is >= GameOnly and <= Features;

    /// <summary>True for commands that do something the game itself does not offer.</summary>
    public static bool IsFeatureCommand(CommandRequest req) => req.Action switch
    {
        "farm_harvest_all" or "farm_water_all" or "ranch_repair_critical" or "equip_required" => true,
        "eat_mode" => !string.Equals(req.EatMode ?? "default", "default", StringComparison.OrdinalIgnoreCase),
        "stance_mode" => string.Equals(req.StanceMode, "optimal", StringComparison.OrdinalIgnoreCase),
        "food_auto_next" or "food_auto_stop" => req.Flag,
        _ => false
    };

    /// <summary>True while the mod itself picks the stance.</summary>
    public static bool PicksStance(RemoteConfigData config) => config.AutoStance && config.ExtraContentLevel >= Features;

    /// <summary>True while the mod takes the next food when the chosen one runs out.</summary>
    public static bool SwitchesFood(RemoteConfigData config) => config.AutoNextFood && config.ExtraContentLevel >= Features;

    /// <summary>True while the mod stops what costs health when no food is left.</summary>
    public static bool StopsWithoutFood(RemoteConfigData config) => config.StopWithoutFood && config.ExtraContentLevel >= Features;

    /// <summary>True when going to this level switches off an eating strategy that is in use.</summary>
    public static bool StopsEatingStrategy(RemoteConfigData config, int level) =>
        level < Features && config.AutoEatMode != "default";

    /// <summary>
    /// Changes the level. Below <see cref="Features"/> the config itself puts eating back to the game's rules, and
    /// brings the strategy back on return. That changes how the character eats, so the message says so.
    /// Refuses when that would switch off a strategy in use and the player has not confirmed it.
    /// </summary>
    public static CommandResult SetLevel(RemoteConfig config, int level, bool confirmed, bool zh)
    {
        if (!IsValid(level)) return CommandResult.Fail("Invalid level.");
        if (!confirmed && StopsEatingStrategy(config.Snapshot(), level))
            return CommandResult.Fail(zh ? "進食策略使用中，請確認後再切換" : "An eating strategy is in use. Please confirm first.");
        var old = config.Snapshot();
        config.Update(c => c.ExtraContentLevel = level);
        var now = config.Snapshot();
        string restored = level < Features || now.AutoEatMode == old.AutoEatMode ? "" : now.AutoEatMode == "custom"
            ? (zh ? $"，已恢復進食策略：自訂百分比 {now.CustomAutoEatPercent}%" : $". Eating strategy restored: Custom {now.CustomAutoEatPercent}%")
            : (zh ? "，已恢復進食策略：最佳化" : ". Eating strategy restored: Optimal");
        foreach (var (isOn, zhName, enName) in new (Func<RemoteConfigData, bool>, string, string)[]
        {
            (PicksStance, "自動選擇姿態", "Automatic stance"),
            (SwitchesFood, "自動換下一項食物", "Automatic next food"),
            (StopsWithoutFood, "食物耗盡時停止", "Stopping without food")
        })
        {
            if (isOn(now) == isOn(old)) continue;
            restored += isOn(old) ? (zh ? $"，已停用{zhName}" : $". {enName} is off") : (zh ? $"，已恢復{zhName}" : $". {enName} is on again");
        }
        return CommandResult.Success((zh ? $"模組額外內容：Lv.{level}" : $"Extra mod content: Lv.{level}") + restored);
    }

    /// <summary>Takes out what the level leaves out, so no page has to know which part is the mod's own.</summary>
    public static void Apply(RemoteSnapshot snap, int level)
    {
        snap.ExtraContentLevel = level;
        if (level < Features)
        {
            foreach (var alert in snap.Alerts.Where(a => a.ActionCommand == "farm_harvest_all"))
            {
                alert.ActionCommand = "";
                alert.Detail = "";
            }
            snap.RanchingSummary.CriticalRepair = null;
            snap.Alerts.RemoveAll(a => a.Id == "food_stop");
            snap.RanchingSummary.Issues.RemoveAll(i => i.Kind == "repair_best");
        }
        if (level >= Information) return;

        snap.Alerts.RemoveAll(a => InformationAlerts.Contains(a.Id));
        snap.RanchingSummary.FeedSeconds = null;
        snap.RanchingSummary.IsFeedShort = false;
        snap.Gains = new GainsSnapshotDto { WindowMinutes = snap.Gains.WindowMinutes };
        if (snap.Combat is { } combat)
        {
            // The game's own marker leaves critical hits out.
            combat.EnemyMaxHitInclCrit = combat.EnemyMaxHit;
            combat.IsAutoEatRisky = false;
            combat.CanBeOneShot = false;
            combat.MonsterAdvice = "";
            foreach (var enemy in combat.AreaCategories.SelectMany(c => c.Areas).SelectMany(a => a.Enemies)) enemy.BestFor.Clear();
            foreach (var stance in combat.Stances)
            {
                stance.HitChance = null;
                stance.Matchup = "";
            }
        }
        foreach (var activity in snap.ActiveActivities)
            if (activity.ItemInfo != null) activity.ItemInfo.CraftableTimes = null;
    }
}
