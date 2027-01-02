using System.Text.Json;
using System.Text.Json.Serialization;

namespace Melvor2Remote.Core;

public static class RemoteJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    public static readonly JsonSerializerOptions IndentedOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };
}

public enum AutoEatMode
{
    Default = 0,
    Optimal = 1,
    Custom = 2
}

public sealed record IconRef(string Key, string Url);

public sealed class CommandResult
{
    public bool Ok { get; set; }
    public string? Message { get; set; }
    public string? Error { get; set; }
    public object? Data { get; set; }

    public static CommandResult Success(string? message = null, object? data = null) =>
        new() { Ok = true, Message = message, Data = data };

    public static CommandResult Fail(string error) =>
        new() { Ok = false, Error = error };
}

public sealed class CommandRequest
{
    /// <summary>Unique per user action. Repeating it returns the first result instead of executing again.</summary>
    public string? RequestId { get; set; }
    public string? CharacterName { get; set; }
    public long? ClientTimestampMs { get; set; }
    public string? Action { get; set; }
    public string? SkillId { get; set; }
    public string? CategoryId { get; set; }
    public string? RecipeId { get; set; }
    public string? AreaId { get; set; }
    public string? EnemyId { get; set; }
    public string? DungeonId { get; set; }
    public string? StanceId { get; set; }
    public string? SlotId { get; set; }
    public string? ItemId { get; set; }
    public string? LoadoutId { get; set; }
    public string? MasterId { get; set; }
    public string? PlotId { get; set; }
    public string? PlanId { get; set; } // The repair plan the player saw and confirmed.
    public string? CompostId { get; set; }
    public string? PurchaseId { get; set; }
    public string? QuestId { get; set; }
    public string? TaskId { get; set; }
    public string? BuffType { get; set; }
    public string? BuffId { get; set; }
    public int Quantity { get; set; }
    public bool Flag { get; set; }
    public string? EatMode { get; set; }
    public string? StanceMode { get; set; } // manual | optimal
    public int CustomPercent { get; set; } = 25;
    public int WindowMinutes { get; set; } = 60;
    public int Level { get; set; } = -1; // For "extra_level".
    public string? WebhookUrl { get; set; }
    public bool ClearWebhook { get; set; }
    public bool NotifyCombat { get; set; } = true;
    public bool NotifyIdle { get; set; } = true;
    public bool NotifyBankFull { get; set; } = true;
    public bool NotifyFarming { get; set; } = true;
}

public sealed class DiscordSettingsDto
{
    public bool Enabled { get; set; }
    public bool HasWebhook { get; set; }
    public string MaskedWebhook { get; set; } = "";
    public bool NotifyCombat { get; set; } = true;
    public bool NotifyIdle { get; set; } = true;
    public bool NotifyBankFull { get; set; } = true;
    public bool NotifyFarming { get; set; } = true;
}

public sealed class RemoteSnapshot
{
    public bool HasActiveCharacter { get; set; }
    public bool IsComputingOffline { get; set; }
    public string Locale { get; set; } = "en";
    public string CharacterName { get; set; } = "";
    public bool AllowControls { get; set; }
    public string ServerVersion { get; set; } = ModVersion.Current;
    public string ComputerName { get; set; } = "";
    public string PageId { get; set; } = "";
    public long ServerTimeMs { get; set; }
    public List<AlertDto> Alerts { get; set; } = new();
    public List<ActiveActivityDto> ActiveActivities { get; set; } = new();
    public CombatSnapshotDto? Combat { get; set; }
    public BankSummaryDto BankSummary { get; set; } = new();
    public FarmingSummaryDto FarmingSummary { get; set; } = new();
    public RanchingSummaryDto RanchingSummary { get; set; } = new();
    public GainsSnapshotDto Gains { get; set; } = new();
    /// <summary>The game's own tracker of what the active action brings in. Only sent when the mod's gains are off.</summary>
    public TrackerDto? Tracker { get; set; }
    public int ExtraContentLevel { get; set; }
    public DiscordSettingsDto Discord { get; set; } = new();
}

public sealed class AlertDto
{
    public string Id { get; set; } = "";
    public string Severity { get; set; } = "warn"; // info | warn | danger
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string ActionTab { get; set; } = "";
    public string ActionCommand { get; set; } = "";
    /// <summary>A web page to open, instead of a tab.</summary>
    public string Url { get; set; } = "";
}

public sealed class ActiveActivityDto
{
    public string Kind { get; set; } = "skill"; // combat | skill
    public string EntityId { get; set; } = "";
    public string EntityName { get; set; } = "";
    public string TargetId { get; set; } = "";
    public string TargetName { get; set; } = "";
    public string? IconUrl { get; set; }
    public bool IsSilhouette { get; set; } // Show the icon as a black shape.
    public int Level { get; set; }
    public int LevelCap { get; set; } = 99;
    public double LevelProgress { get; set; } // 0..1
    public long XpToNext { get; set; }
    public bool IsAtLevelCap { get; set; }
    /// <summary>All experience so far, and the total that the next level takes, as the game shows them.</summary>
    public long Xp { get; set; }
    public long NextLevelXp { get; set; }
    public double Progress { get; set; } // 0..1
    public double RemainingSeconds { get; set; }
    public double IntervalSeconds { get; set; }
    public RecipeCountInfoDto? ItemInfo { get; set; }
}

public sealed class RecipeCountInfoDto
{
    public long Owned { get; set; }
    public int? CraftableTimes { get; set; }
    public int OutputQuantity { get; set; } = 1;
    /// <summary>Items the materials are enough for. Long: a full stack times the output does not fit in an int.</summary>
    public long? CraftableItems => CraftableTimes is int times ? (long)times * OutputQuantity : null;
    public bool MissingGoldOnly { get; set; }
    public string? EquippedSupplyLabel { get; set; }
    public int? EquippedSupplyCount { get; set; }
    public List<IngredientCostDto> Ingredients { get; set; } = new();
}

public sealed class IngredientCostDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public long Required { get; set; }
    public long Available { get; set; }
    public bool IsCurrency { get; set; }
    public bool Insufficient { get; set; }
}

public sealed class CombatSnapshotDto
{
    public bool IsFighting { get; set; }
    public bool IsSpawning { get; set; }
    public string StateLabel { get; set; } = "";
    public string AreaId { get; set; } = "";
    public string AreaName { get; set; } = "";
    public string EnemyId { get; set; } = "";
    public string EnemyName { get; set; } = "";
    public string? EnemyIconUrl { get; set; }
    public int EnemyHp { get; set; }
    public int EnemyMaxHp { get; set; }
    public int EnemyMaxHit { get; set; }
    public int EnemyMaxHitInclCrit { get; set; }
    /// <summary>Both sides' numbers from the game's combat screen. Null when not fighting.</summary>
    public CombatDetailsDto? Details { get; set; }
    public bool EnemyCanCrit { get; set; }

    public int PlayerHp { get; set; }
    public int PlayerMaxHp { get; set; }
    public int PlayerMaxHit { get; set; }
    public int AutoEatThresholdHp { get; set; }
    public double AutoEatThresholdPercent { get; set; }
    public bool IsAutoEatRisky { get; set; }
    public bool CanBeOneShot { get; set; }
    public AutoEatStatusDto AutoEat { get; set; } = new();

    public FoodSlotDto? SelectedFood { get; set; }
    /// <summary>In the order of the game's own food list.</summary>
    public List<FoodSlotDto> AvailableFoods { get; set; } = new();
    /// <summary>The mod takes the next food when one runs out, and stops once all is gone. Also applies to skills that use food.</summary>
    public bool IsFoodOptimal { get; set; }
    /// <summary>The food each skill has chosen, by skill id, as the skill list is refreshed less often.</summary>
    public Dictionary<string, string> SkillFoodIds { get; set; } = new();
    public List<StanceDto> Stances { get; set; } = new();
    /// <summary>The mod picks the stance with the best chance to hit each enemy.</summary>
    public bool IsStanceAutomatic { get; set; }
    public List<CombatSkillXpDto> CombatSkills { get; set; } = new();
    public List<LoadoutDto> Loadouts { get; set; } = new();
    public List<EquipmentSlotSummaryDto> EquipmentSlots { get; set; } = new();
    public List<BuffGroupDto> BuffGroups { get; set; } = new();
    public List<SlayerMasterDto> SlayerMasters { get; set; } = new();
    public string MonsterAdvice { get; set; } = ""; // Why no monster is marked: searching, no_food, food_empty, cannot_attack, unsafe, no_match or failed.
    public List<CombatAreaCategoryDto> AreaCategories { get; set; } = new();
}

public sealed class CombatDetailsDto
{
    public CombatantDto Player { get; set; } = new();
    public CombatantDto Enemy { get; set; } = new();
    /// <summary>Only the pairs the game gives a bonus or a penalty.</summary>
    public List<CombatMatchupDto> Matchups { get; set; } = new();

    /// <summary>Resistance is left out when neither side has any.</summary>
    public static void HideWithoutEffect(CombatDetailsDto details)
    {
        if (details.Player.Resistance is > 0 || details.Enemy.Resistance is > 0) return;
        details.Player.Resistance = details.Enemy.Resistance = null;
    }
}

public sealed class CombatantDto
{
    /// <summary>In percent. Null until both sides face each other, like the damage and the resistance.</summary>
    public double? HitChance { get; set; }
    public int? MinHit { get; set; }
    public int? MaxHit { get; set; }
    public double TurnSeconds { get; set; }
    public double? Resistance { get; set; }
}

public sealed class CombatMatchupDto
{
    public string Kind { get; set; } = ""; // style | element
    public string PlayerName { get; set; } = "";
    public string? PlayerIconUrl { get; set; }
    public string EnemyName { get; set; } = "";
    public string? EnemyIconUrl { get; set; }
    public string Advantage { get; set; } = ""; // player | enemy | ""
    /// <summary>What it changes for the player, in the game's words.</summary>
    public List<string> Effects { get; set; } = new();
}

public sealed class AutoEatStatusDto
{
    public string Mode { get; set; } = "default"; // default | optimal | custom
    public int CustomPercent { get; set; } = 25;
    public int TriggerHp { get; set; }
    public double TriggerPercent { get; set; }
    public int FoodCountPerTrigger { get; set; }
    public int HealTargetHp { get; set; }
    public bool IncludesCrit { get; set; }
    public bool BelowVanillaOverride { get; set; }
    public bool OneShotWarning { get; set; }
    public string Summary { get; set; } = "";
}

public sealed class FoodSlotDto
{
    public string ItemId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public int Quantity { get; set; }
    public int HealAmount { get; set; }
    public int AutoEatHealAmount { get; set; }
    /// <summary>Hidden in the game's food list, so never chosen automatically.</summary>
    public bool IsHidden { get; set; }
    public List<string> Effects { get; set; } = new();
}

public sealed class StanceDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsSelected { get; set; }
    public List<StanceXpShareDto> XpShares { get; set; } = new();
    public List<string> BonusEffects { get; set; } = new();
    /// <summary>Against the current enemy, in percent. Null without one.</summary>
    public double? HitChance { get; set; }
    public string Matchup { get; set; } = ""; // best | worst | ""
}

public sealed class StanceXpShareDto
{
    public string SkillId { get; set; } = "";
    public string SkillName { get; set; } = "";
    public string? IconUrl { get; set; }
    public double Percent { get; set; }
}

public sealed class CombatSkillXpDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public int Level { get; set; }
    public int LevelCap { get; set; }
    public double Progress { get; set; } // 0..1
    public long XpToNext { get; set; }
    public bool IsTrainedByStance { get; set; }
    /// <summary>Gains experience from the current fight: by the stance, a slayer task or a prayer in use.</summary>
    public bool IsGaining { get; set; }
}

public sealed class LoadoutDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsSelected { get; set; }
    public bool IsUnlocked { get; set; } = true;
    public List<string> UnlockConditions { get; set; } = new();
}

public sealed class EquipmentSlotSummaryDto
{
    public string SlotId { get; set; } = "";
    public string SlotName { get; set; } = "";
    public string? EquippedItemId { get; set; }
    public string? EquippedItemName { get; set; }
    public string? IconUrl { get; set; }
    public int Quantity { get; set; }
    public bool IsStack { get; set; }
    public bool IsOccupied { get; set; }
}

public sealed class GearSlotDetailDto
{
    public string SlotId { get; set; } = "";
    public string SlotName { get; set; } = "";
    public bool IsLocked { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
    public GearCandidateDto? Equipped { get; set; }
    public List<GearCandidateDto> Candidates { get; set; } = new();
}

public sealed class GearCandidateDto
{
    public string ItemId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    /// <summary>In the slot when equipped, otherwise in the bank.</summary>
    public int Quantity { get; set; }
    /// <summary>Used up over time, so the whole stack is equipped.</summary>
    public bool IsStack { get; set; }
    public bool IsEquipped { get; set; }
    public bool RequirementsMet { get; set; } = true;
    public List<RequirementLineDto> Requirements { get; set; } = new();
    public List<StatComparisonDto> Stats { get; set; } = new();
    public List<string> Effects { get; set; } = new();
    public List<string> SpecialAttacks { get; set; } = new();
    public List<string> SetBonuses { get; set; } = new();
}

public sealed class RequirementLineDto
{
    public string Text { get; set; } = "";
    public bool IsMet { get; set; }
}

public sealed class StatComparisonDto
{
    public string Label { get; set; } = "";
    public string Value { get; set; } = "";
    public double Delta { get; set; }
    public string? DeltaText { get; set; }
}

public sealed class BuffGroupDto
{
    public string Type { get; set; } = ""; // prayer | spell | imbuement | potion
    public string Title { get; set; } = "";
    public List<BuffEntryDto> Entries { get; set; } = new();
}

public sealed class BuffEntryDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public bool IsActive { get; set; }
    public bool IsLocked { get; set; }
    public bool IsMasked { get; set; } // Locked, and the game hides what it is.
    public List<string> UnlockConditions { get; set; } = new();
    public List<string> Effects { get; set; } = new();
    public int? Quantity { get; set; }
    public string? CostText { get; set; }
}

public sealed class SlayerMasterDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public bool IsLocked { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
    public bool AutoSlayerEnabled { get; set; }
    public string? TaskEnemyId { get; set; }
    public string? TaskEnemyName { get; set; }
    public string? TaskEnemyIconUrl { get; set; }
    public string? TaskAreaId { get; set; }
    public int TaskProgress { get; set; } // Kills done, counting up as in the game.
    public int TaskLength { get; set; }
    public bool IsExtended { get; set; }
    public string RerollCostText { get; set; } = "";
    public string ExtendCostText { get; set; } = "";
    public bool CanAffordReroll { get; set; }
    public bool CanAffordExtend { get; set; }
}

public sealed class CombatAreaCategoryDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsLocked { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
    public bool IsAdvised { get; set; } // The tab whose monsters are compared.
    public List<CombatAreaDto> Areas { get; set; } = new();
}

public sealed class CombatAreaDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public bool IsDungeon { get; set; }
    public bool IsLocked { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
    public List<CombatEnemyDto> Enemies { get; set; } = new();
}

public sealed class CombatEnemyDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public int CombatLevel { get; set; }
    public int MaxHp { get; set; }
    public List<BestForDto> BestFor { get; set; } = new(); // The mod's own advice.
    public bool IsFighting { get; set; }
    public bool IsLocked { get; set; }
    public bool IsMasked { get; set; } // Locked, and the game hides what it is.
    public List<string> UnlockConditions { get; set; } = new();
}

/// <summary>A combat skill that gains the most XP per hour from this monster, and the stance to use.</summary>
public sealed class BestForDto
{
    public string SkillId { get; set; } = "";
    public string SkillName { get; set; } = "";
    public string? IconUrl { get; set; }
    public string StanceName { get; set; } = "";
}

public sealed class SkillsSnapshotDto
{
    public List<SkillListEntryDto> Skills { get; set; } = new();
    public StatIconsDto StatIcons { get; set; } = new();
    public FarmingDetailDto Farming { get; set; } = new();
    public RanchingDetailDto Ranching { get; set; } = new();
}

/// <summary>The icons the game puts in front of a number on its skill screens.</summary>
public sealed class StatIconsDto
{
    public string? Xp { get; set; }
    public string? Steps { get; set; }
    public string? Interval { get; set; }
    public string? Health { get; set; }
    public string? BreakChance { get; set; }
}

public sealed class SkillListEntryDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public int Level { get; set; }
    public int LevelCap { get; set; }
    public double Progress { get; set; }
    public long XpToNext { get; set; }
    public bool IsAtLevelCap { get; set; }
    /// <summary>All experience so far, and the total that the next level takes, as the game shows them.</summary>
    public long Xp { get; set; }
    public long NextLevelXp { get; set; }
    public bool IsActive { get; set; }
    public bool IsLocked { get; set; }
    public bool IsFarming { get; set; }
    public bool IsRanching { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
    public string ActiveCategoryId { get; set; } = "";
    public List<SkillCategoryDto> Categories { get; set; } = new();
    /// <summary>Fishing only: one bait is used at every spot.</summary>
    public FishingBaitDto? Bait { get; set; }
    /// <summary>Hunting only: the traps of the unlocked animals. Each animal names the ones that work on it.</summary>
    public List<SupplyOptionDto> Traps { get; set; } = new();
    /// <summary>Astrology only: the bonus found while studying. Null while there is none.</summary>
    public AstrologyBonusDto? AstrologyBonus { get; set; }
    /// <summary>Skills that can hurt the player. Health is shared with combat, the chosen food is not. Null for the others.</summary>
    public SkillFoodDto? Food { get; set; }
    /// <summary>This skill's own equipment. What fits each slot is only read when the player opens it.</summary>
    public List<SkillGearSlotDto> Gear { get; set; } = new();
}

public sealed class SkillFoodDto
{
    public FoodSlotDto? Selected { get; set; }
    public List<FoodSlotDto> Options { get; set; } = new();
    /// <summary>The game eats by itself at or below this health, and the mod may stop there without food. 0 while neither applies.</summary>
    public int AutoEatHp { get; set; }
}

public sealed class SkillGearSlotDto
{
    /// <summary>The equipped item, or the kind of item the slot takes while it is empty.</summary>
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public bool IsEquipped { get; set; }
    public bool IsLocked { get; set; }
    /// <summary>Only for items worn as a stack, such as supplies.</summary>
    public int? StackQuantity { get; set; }
}

public sealed class SkillGearDetailDto
{
    public List<GearSlotDetailDto> Slots { get; set; } = new();
}

/// <summary>A found bonus does nothing until it is activated, and no other bonus can be found while it waits.</summary>
public sealed class AstrologyBonusDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public List<string> Effects { get; set; } = new();
    public int ChargesLeft { get; set; }
    public bool IsActivated { get; set; }
}

/// <summary>One unlocked agility course. The chosen path decides the chances, the time and what is found on the way.</summary>
public sealed class AgilityCourseDto
{
    public List<AgilityPathDto> Paths { get; set; } = new();
    /// <summary>Null until the player chooses a path. The game cannot start the course before that.</summary>
    public string? SelectedPathId { get; set; }
    /// <summary>The path being run. Choosing another one does not switch a running course.</summary>
    public string? RunningPathId { get; set; }
    public int PlayerHp { get; set; }
    public List<AgilityTechniqueDto> Techniques { get; set; } = new(); // Of the chosen path, as are Finds.
    public List<ItemAmountDto> Rewards { get; set; } = new();
    public List<TimedRewardDto> TimedRewards { get; set; } = new();
    public List<ItemAmountDto> Finds { get; set; } = new();
}

public sealed class AgilityPathDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double SuccessChance { get; set; } // 0..1, for the whole path without a single fail.
    public double Seconds { get; set; }
    public double Xp { get; set; }
    public int MaxDamage { get; set; } // Worst single fail.
}

/// <summary>All obstacles of a path that need the same technique. Traps ignore technique levels.</summary>
public sealed class AgilityTechniqueDto
{
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public bool IsTrap { get; set; }
    public int Level { get; set; }
    public int Count { get; set; }
    public int Difficulty { get; set; } // Of the hardest obstacle.
    public double LowestChance { get; set; } // 0..1
}

public sealed class ItemAmountDto
{
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public long Quantity { get; set; }
    public double Chance { get; set; } = 1;
}

public sealed class TimedRewardDto
{
    public double WithinSeconds { get; set; }
    public double Chance { get; set; }
    public List<ItemAmountDto> Items { get; set; } = new();
}

/// <summary>One unlocked constellation: what a study gives and how far the nodes are.</summary>
public sealed class ConstellationDto
{
    public double Xp { get; set; }
    public double KnowledgePerStudy { get; set; }
    public double Knowledge { get; set; }
    public double PreviousNodeKnowledge { get; set; }
    public double? NextNodeKnowledge { get; set; } // Null when study opens no more minor nodes.
    public NodeProgressDto MinorNodes { get; set; } = new();
    public NodeProgressDto MajorNodes { get; set; } = new();
    public int? MinorNodesUntilMajor { get; set; }
    public List<ItemAmountDto> Skills { get; set; } = new(); // The skills its nodes improve.
}

public sealed class NodeProgressDto
{
    public int Unlocked { get; set; }
    public int Total { get; set; }
    public int Available { get; set; } // Unlocks the player has earned and not used.
    public bool CanUnlock { get; set; } // False when every remaining node still has other requirements.
}

/// <summary>The bonuses of one unlocked constellation. Read only when the player opens them.</summary>
public sealed class ConstellationNodesDto
{
    public List<string> PerMinorNodeEffects { get; set; } = new(); // Gained once more with every minor node.
    public List<AstrologyNodeDto> MajorNodes { get; set; } = new();
    public List<AstrologyNodeDto> MinorNodes { get; set; } = new();
}

public sealed class AstrologyNodeDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> Effects { get; set; } = new();
    public bool IsUnlocked { get; set; }
    public bool CanUnlock { get; set; } // Its conditions are met and an earned unlock is left to use.
    public List<string> UnlockConditions { get; set; } = new(); // Only those not met yet.
}

public sealed class FishingBaitDto
{
    public string? SelectedItemId { get; set; }
    public List<SupplyOptionDto> Options { get; set; } = new();
}

/// <summary>An item a skill uses up while it runs, such as bait or a trap.</summary>
public sealed class SupplyOptionDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public int Quantity { get; set; }
    public List<string> Effects { get; set; } = new();
}

/// <summary>The trap chosen for one unlocked animal. Every animal keeps its own choice.</summary>
public sealed class HuntingTrapDto
{
    public string? SelectedItemId { get; set; }
    public List<string> OptionIds { get; set; } = new();
    /// <summary>Null for animals the game cannot hunt without a trap.</summary>
    public TraplessHuntingDto? Trapless { get; set; }
}

public sealed class TraplessHuntingDto
{
    public bool IsEnabled { get; set; } // The chosen trap is kept, but not used.
    public bool IsUnlocked { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
    public List<string> Effects { get; set; } = new();
}

/// <summary>What one unlocked fishing spot can give. Chances are 0..1 per catch.</summary>
public sealed class FishingSpotDto
{
    public List<ItemChanceDto> Fish { get; set; } = new();
    public ItemChanceDto? Junk { get; set; }
    /// <summary>Rolled separately, on top of the fish or junk.</summary>
    public List<ItemChanceDto> Specials { get; set; } = new();
    public string? PriorityItemId { get; set; }
    public bool PriorityUnlocked { get; set; }
    public List<string> PriorityConditions { get; set; } = new();
}

public sealed class ItemChanceDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public double Chance { get; set; }
}

public sealed class SkillCategoryDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public bool IsLocked { get; set; }
    public bool HasBestXp { get; set; } // The entry marked IsBestXp is in here.
    public List<string> UnlockConditions { get; set; } = new();
    public RequiredGearDto? RequiredGear { get; set; }
    public List<SkillSubcategoryDto> Subcategories { get; set; } = new();
}

public sealed class SkillSubcategoryDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<SkillRecipeDto> Recipes { get; set; } = new();
}

public sealed class SkillRecipeDto
{
    public string Id { get; set; } = "";
    public string CategoryId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public bool IsActive { get; set; }
    public bool IsLocked { get; set; }
    public bool IsMasked { get; set; } // Locked, and the game hides what it is.
    public bool IsSilhouette { get; set; } // Show the icon as a black shape.
    public bool CanStart { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
    public string? BlockedReason { get; set; }
    public double IntervalSeconds { get; set; }
    public RecipeCountInfoDto ItemInfo { get; set; } = new();
    public FishingSpotDto? Fishing { get; set; }
    public HuntingTrapDto? Trap { get; set; }
    public AgilityCourseDto? Agility { get; set; }
    public ConstellationDto? Constellation { get; set; }
    /// <summary>Shown when the player opens the card. Null while locked.</summary>
    public RecipeDetailsDto? Details { get; set; }
    public bool IsBestXp { get; set; } // The mod's own: most experience per second of what can be started now in this skill.

    /// <summary>Never sent. The game's own check, for what CanStart leaves out: no room in the bank, no trap.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Func<bool>? GameCanStart { get; init; }

    public RequiredGearDto? RequiredGear { get; set; }
}

/// <summary>
/// The mod's own feature: the bank holds everything a locked entry still needs, so one tap can put it on. Null when
/// something else is missing too. Only names the player's own items, never the locked entry.
/// </summary>
public sealed class RequiredGearDto
{
    public string PlanId { get; set; } = "";
    public List<RequiredGearItemDto> Items { get; set; } = new();
    /// <summary>What this skill is doing right now. Only set when gear comes off while it is running.</summary>
    public string? AffectedAction { get; set; }
    public bool StopsAction { get; set; } // It needs the gear that comes off.
}

public sealed class RequiredGearItemDto
{
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public string? ReplacedName { get; set; } // Goes back to the bank.
    public string? ReplacedIconUrl { get; set; }
}

/// <summary>What the game shows about an entry besides its materials. Null where the game shows no such number for the skill.</summary>
public sealed class RecipeDetailsDto
{
    public long? SellPrice { get; set; }
    public string? SellIconUrl { get; set; } // Of the currency.
    public int? Steps { get; set; }
    public int? TreeHealth { get; set; }
    public double? BreakChance { get; set; } // 0..1, per hit.
    public double? SuccessChance { get; set; } // 0..1
    public int? Stages { get; set; } // Of a heist.
    public double Xp { get; set; }
    public double? MaxXp { get; set; } // Hunting: bigger animals give more, from Xp to MaxXp.
    public double IntervalSeconds { get; set; }
    public double? MaxIntervalSeconds { get; set; } // For skills that roll the time of every action.
    public int BatchSize { get; set; } = 1; // Herblore: how many the interval makes.
    public double? TrapSeconds { get; set; }
    public double? MaxTrapSeconds { get; set; }
    public double? XpPerSecond { get; set; } // The mod's own average. Only filled in with the mod's information on.
    public List<LootTableDto>? Loot { get; set; } // Thieving.
}

/// <summary>One of the rolls a successful theft makes. At most one of its drops is given.</summary>
public sealed class LootTableDto
{
    public const string Currency = "currency";
    public const string Common = "common";
    public const string Rare = "rare";
    public const string Completion = "completion"; // Rolled once at the end of a heist.

    public string Kind { get; set; } = "";
    public double Chance { get; set; } = 1; // 0..1, that the table gives anything.
    public List<ItemDropDto> Drops { get; set; } = new(); // Their chances are shares of the table, as the game lists them.

    /// <summary>What the player's Fortune makes of a quantity, rounded as the game does.</summary>
    public static int WithFortune(int quantity, double fortune) => (int)Math.Floor(quantity * (1.0 + fortune / 100.0));
}

/// <summary>What the Overview shows for a skill that runs by itself, without being the active action.</summary>
public abstract class PassiveSkillSummaryDto
{
    public bool IsVisible { get; set; } // False while the game itself does not list the skill yet.
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public int Level { get; set; }
    public bool IsLocked { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
}

public sealed class FarmingSummaryDto : PassiveSkillSummaryDto
{
    public int TotalPlots { get; set; }
    public int ReadyCount { get; set; }
    public int GrowingCount { get; set; }
    public int BonusCount { get; set; } // Fully grown and giving a bonus instead of a harvest.
    public int EmptyCount { get; set; }
    public int WaterableCount { get; set; }
    public string? NextCropName { get; set; } // The growing crop that is ready first.
    public string? NextCropIconUrl { get; set; }
    public double NextCropSeconds { get; set; }
    public double NextCropProgress { get; set; }
}

public sealed class RanchingSummaryDto : PassiveSkillSummaryDto
{
    public int EnclosureCount { get; set; }
    public int AnimalCount { get; set; }
    public double Happiness { get; set; } // 0..1, of the least happy enclosure.
    public double NextProductSeconds { get; set; }
    public double? FeedSeconds { get; set; } // Null when no animal needs feed.
    public bool IsFeedShort { get; set; } // The next meal cannot be served in full.
    public bool RequiresAttention { get; set; } // The game's own marker.
    public int AnimalsWantingPets { get; set; }
    public List<EnclosureIssueDto> Issues { get; set; } = new();
    /// <summary>Null when no enclosure is worth repairing yet. Named before it covered more than critical ones; kept for phone pages of other versions.</summary>
    public RepairPlanDto? CriticalRepair { get; set; }
}

public sealed class RepairPlanDto
{
    public string PlanId { get; set; } = "";
    public List<RepairTargetDto> Enclosures { get; set; } = new();
    public List<IngredientCostDto> Costs { get; set; } = new();
    public bool CanAfford { get; set; }
}

public sealed class RepairTargetDto
{
    public string Name { get; set; } = "";
    public string LandName { get; set; } = "";
    public double Maintenance { get; set; } // 0..1
}

public sealed class EnclosureIssueDto
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = ""; // critical | repair | repair_best | hungry | unhappy
    public double Value { get; set; } // 0..1
}

public sealed class FarmingDetailDto
{
    public int Level { get; set; }
    public bool IsLocked { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
    public List<FarmingCategoryDto> Categories { get; set; } = new();
    public List<ItemChoiceDto> Composts { get; set; } = new();
}

public sealed class FarmingCategoryDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsLocked { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
    public List<FarmingPlotDto> Plots { get; set; } = new();
    public List<FarmingSeedDto> Seeds { get; set; } = new();
}

public sealed class FarmingPlotDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsPurchased { get; set; }
    public bool CanPurchase { get; set; }
    public string? PurchaseCostText { get; set; }
    public bool IsLocked { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
    public string State { get; set; } = "empty"; // empty | growing | ready | locked
    public string? RecipeName { get; set; }
    public string? RecipeIconUrl { get; set; }
    public double RemainingSeconds { get; set; }
    public double Progress { get; set; }
    public string? CompostName { get; set; }
    public bool CanHarvest { get; set; }
    public bool CanPlant { get; set; }
    public bool CanWater { get; set; }
    public bool IsWatered { get; set; }
    public bool CanCompost { get; set; } // The game takes compost on an empty plot only, once per planting.
}

public sealed class RanchingDetailDto
{
    /// <summary>In the order the player gave them in the game.</summary>
    public List<RanchingLandDto> Lands { get; set; } = new();
}

public sealed class RanchingLandDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsLocked { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
    public bool IsPurchased { get; set; }
    public string? PurchaseCostText { get; set; }
    public string? EnclosureName { get; set; } // Null while nothing is built on the land.
    public string? EnclosureIconUrl { get; set; }
    public int AnimalCount { get; set; }
    public int AnimalLimit { get; set; }
    public double Happiness { get; set; } // This and the three below: 0..1
    public double Hunger { get; set; } // 1 is well fed.
    public double Maintenance { get; set; }
    public double Satisfaction { get; set; }
    public int AnimalsWantingPets { get; set; }
    public List<RanchingAnimalCountDto> Animals { get; set; } = new();
}

public sealed class RanchingAnimalCountDto
{
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public int Count { get; set; }
}

public sealed class FarmingSeedDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public int Owned { get; set; }
    public int SeedCost { get; set; }
    public bool IsLocked { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
}

public sealed class ItemChoiceDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public int Quantity { get; set; }
}

public sealed class BankSummaryDto
{
    public long Gold { get; set; }
    public long SlayerCoins { get; set; }
    public int UsedSlots { get; set; }
    public int MaxSlots { get; set; }
}

public sealed class BankSnapshotDto
{
    public BankSummaryDto Summary { get; set; } = new();
    public List<BankTabGroupDto> Tabs { get; set; } = new();
    public List<BankItemDto> AllItems { get; set; } = new();
    /// <summary>What else the game's bank can do with an item than sell it, by item id. Items without a use are left out.</summary>
    public Dictionary<string, BankItemUseDto> Uses { get; set; } = new();
}

public sealed class BankItemUseDto
{
    public ItemOpenDto? Open { get; set; }
    public ItemBuryDto? Bury { get; set; }
    public List<ItemUpgradeDto> Upgrades { get; set; } = new();
}

public sealed class ItemOpenDto
{
    public bool RequirementsMet { get; set; }
    public List<RequirementLineDto> Requirements { get; set; } = new();
    public List<ItemDropDto> Drops { get; set; } = new();
}

public sealed class ItemDropDto
{
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public long MinQuantity { get; set; }
    public long MaxQuantity { get; set; }
    /// <summary>1 for what is always inside.</summary>
    public double Chance { get; set; }
}

public sealed class ItemBuryDto
{
    public string CurrencyName { get; set; } = "";
    public long PerItem { get; set; }
}

public sealed class ItemUpgradeDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public int QuantityPerUpgrade { get; set; } = 1;
    public int MaxTimes { get; set; }
    public bool RequirementsMet { get; set; }
    public List<RequirementLineDto> Requirements { get; set; } = new();
    public List<IngredientCostDto> Costs { get; set; } = new();
}

/// <summary>Sent back with the open_item command.</summary>
public sealed class ItemOpenResultDto
{
    public string Name { get; set; } = "";
    public int Opened { get; set; }
    public int Requested { get; set; }
    public bool IsBankFull { get; set; }
    public List<ItemFoundDto> Found { get; set; } = new();
}

public sealed class ItemFoundDto
{
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public long Quantity { get; set; }
    /// <summary>Never found before, which the game highlights.</summary>
    public bool IsNew { get; set; }
}

public sealed class BankTabGroupDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public List<BankSubgroupDto> Subgroups { get; set; } = new();
}

public sealed class BankSubgroupDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<BankItemDto> Items { get; set; } = new();
}

public sealed class BankItemDto
{
    public string ItemId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public int Quantity { get; set; }
    public long UnitSellPrice { get; set; }
    public string SellCurrencyName { get; set; } = "GP";
    public bool IsLocked { get; set; }
    public bool CanSell { get; set; } = true;
}

public sealed class ShopSnapshotDto
{
    public long Gold { get; set; }
    public long SlayerCoins { get; set; }
    public List<ShopCategoryDto> Categories { get; set; } = new();
}

public sealed class ShopCategoryDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public bool IsLocked { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
    public List<ShopPurchaseDto> Purchases { get; set; } = new();
}

/// <summary>An item or a currency that a purchase gives, with what the game's own tooltip says the item does.</summary>
public sealed class ShopProvidedDto
{
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public long Quantity { get; set; }
    public int HealAmount { get; set; }
    public List<string> Effects { get; set; } = new();
}

public sealed class ShopPurchaseDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? IconUrl { get; set; }
    public bool IsUpgrade { get; set; }
    public bool IsPurchased { get; set; }
    public int BuyLimit { get; set; }
    public int PurchasedCount { get; set; }
    public int MaxAffordable { get; set; }
    public bool IsLocked { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
    /// <summary>The permanent bonuses of the purchase itself.</summary>
    public List<string> Effects { get; set; } = new();
    public List<ShopProvidedDto> Provides { get; set; } = new();
    public List<IngredientCostDto> UnitCosts { get; set; } = new();
}

public sealed class QuestsSnapshotDto
{
    public List<QuestEntryDto> Claimable { get; set; } = new();
    public List<QuestEntryDto> InProgress { get; set; } = new();
    public List<QuestEntryDto> Available { get; set; } = new();
    public List<QuestEntryDto> Locked { get; set; } = new();
    public List<QuestEntryDto> Completed { get; set; } = new();
}

public sealed class QuestEntryDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string State { get; set; } = ""; // claimable | in_progress | available | locked | completed
    public int StepsDone { get; set; }
    public int StepCount { get; set; }
    public List<string> UnlockConditions { get; set; } = new();
    public List<QuestTaskDto> ActiveTasks { get; set; } = new();
    public List<string> RewardTexts { get; set; } = new();
}

public sealed class QuestTaskDto
{
    public string Id { get; set; } = "";
    /// <summary>The step's description, on the first task of the step only.</summary>
    public string Description { get; set; } = "";
    public bool IsComplete { get; set; }
    /// <summary>What has to be done, with its progress, in the game's words.</summary>
    public List<QuestGoalDto> Goals { get; set; } = new();
    /// <summary>What has to be reached and then confirmed by the player.</summary>
    public List<QuestGoalDto> ConditionGoals { get; set; } = new();
    public bool ConditionGoalsConfirmed { get; set; }
    /// <summary>All condition goals are met and only the player's confirmation is missing.</summary>
    public bool NeedsConfirmation { get; set; }
    /// <summary>There are items to hand in and they have not been handed in yet.</summary>
    public bool HasDeliveryCosts { get; set; }
    /// <summary>The items can be handed in now.</summary>
    public bool CostsMet { get; set; }
    public List<IngredientCostDto> DeliveryCosts { get; set; } = new();
}

public sealed class QuestGoalDto
{
    public string Text { get; set; } = "";
    public bool IsComplete { get; set; }
    /// <summary>An alternative to the goal before it.</summary>
    public bool IsOr { get; set; }
}

public sealed class CompletionSnapshotDto
{
    public double TotalPercent { get; set; }
    public List<CompletionCategoryDto> Categories { get; set; } = new();
}

public sealed class CompletionCategoryDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Current { get; set; }
    public int Maximum { get; set; }
    public double Percent { get; set; }
    public bool HasDetails { get; set; }
    public List<CompletionEntryDto> Entries { get; set; } = new();
}

public sealed class CompletionEntryDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public bool IsComplete { get; set; }
    public bool IsUnknown { get; set; }
    public string ValueText { get; set; } = "";
    public double Percent { get; set; }
}

public sealed class GainsSnapshotDto
{
    public int WindowMinutes { get; set; } = 60;
    public double EffectiveMinutes { get; set; }
    public long SessionStartedAtMs { get; set; }
    public List<GainsItemDto> Items { get; set; } = new();
}

public sealed class TrackerDto
{
    public int PeriodMinutes { get; set; }
    public List<TrackerRateDto> Rates { get; set; } = new();
}

public sealed class TrackerRateDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public double PerHour { get; set; } // Negative when more is used than gained.
}

public sealed class GainsItemDto
{
    public string ItemId { get; set; } = "";
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
    public long Gained { get; set; }
    public double PerHour { get; set; }
}
