using Melvor2Remote.Core;
using Melvor2Remote.GameBridge;

namespace Melvor2Remote.Tests;

/// <summary>
/// Realistic Traditional Chinese (zh-TW) mock Melvor Idle 2 state for unit tests and Playwright E2E verification.
/// </summary>
public sealed class MockGameBridge : IGameBridge
{
    private readonly object _lock = new();
    private readonly long _sessionStartMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1800_000;
    private string _eatMode = "default";
    private int _customEatPct = 25;
    private int _gainsWindow = 60;
    private long _gold = 125_400;
    private long _slayerCoins = 4_200;
    private string _selectedStance = "slash";
    private string _activeSkill = "smithing";
    private string _activeRecipe = "iron_platebody";
    private string? _bait = "basic_bait";
    private readonly Dictionary<string, string?> _agilityPath = new() { ["rooftops"] = "steady" };
    private string? _runningPath;
    private bool _bonusActivated;
    private readonly Dictionary<string, string?> _priority = new() { ["sardine_shoal"] = "raw_sardine" };
    private int _playerHp = 260;
    /// <summary>The moment between two enemies.</summary>
    public bool IsSpawning { get; set; }
    private const int PlayerMaxHp = 400;
    private int _enemyHp = 185;
    private const int EnemyMaxHp = 240;
    /// <summary>Whether the fight has a pairing with a bonus, and resistance.</summary>
    public bool HasMatchups { get; set; } = true;

    private CombatDetailsDto BuildDetails()
    {
        var details = new CombatDetailsDto
        {
            Player = new() { HitChance = _selectedStance == "slash" ? 82.4 : 61, MinHit = 6, MaxHit = 64, TurnSeconds = 2.4, Resistance = HasMatchups ? 12 : 0 },
            Enemy = new() { HitChance = 45, MinHit = 1, MaxHit = EnemyMaxHit, TurnSeconds = 2.8, Resistance = HasMatchups ? 8 : 0 }
        };
        CombatDetailsDto.HideWithoutEffect(details);
        if (!HasMatchups) return details;
        details.Matchups.Add(new() { Kind = "style", PlayerName = "近戰", EnemyName = "遠程", Advantage = "player", Effects = { "傷害上限+10%", "抗性+15%" } });
        details.Matchups.Add(new() { Kind = "element", PlayerName = "蒼空", EnemyName = "烈火", Advantage = "enemy", Effects = { "傷害上限-15%" } });
        return details;
    }

    private const int EnemyMaxHit = 48;
    private const double EnemyCritChance = 0.15;
    private const double EnemyCritMult = 1.5;
    private bool _autoSlayer = true;

    private readonly Dictionary<string, (string Name, int Qty, long Price, bool Locked)> _bank = new(StringComparer.Ordinal)
    {
        ["ore_copper"] = ("銅礦", 120, 4, false),
        ["ore_iron"] = ("鐵礦", 12, 10, false),
        ["bar_iron"] = ("鐵錠", 35, 25, false),
        ["sword_bronze"] = ("青銅長劍", 1, 180, false),
        ["gem_sapphire"] = ("藍寶石", 3, 250, true),
        ["loot_wolf_fang"] = ("霜狼牙", 8, 95, false),
        ["shrimp_cooked"] = ("烤蝦", 142, 8, false),
        ["tool_compass"] = ("冒險羅盤", 1, 500, false),
        ["chest_farm"] = ("豐收農場寶箱", 40, 400, false),
        ["bones"] = ("骨頭", 1814, 2, true),
        ["shard_dragon"] = ("龍晶碎片", 25, 60, false),
    };

    private readonly List<BankClassificationInput> _classInputs = new()
    {
        new("ore_copper", "mining", "採礦", "ores", "礦石", false, null, null, false, null, false, null),
        new("ore_iron", "mining", "採礦", "ores", "礦石", false, null, null, false, null, false, null),
        new("bar_iron", "smithing", "鍛造", "bars", "金屬錠", false, null, null, false, null, false, null),
        new("sword_bronze", "smithing", "鍛造", "weapons", "武器", false, null, null, true, "主手", false, null),
        new("gem_sapphire", null, null, null, null, true, "mining", "採礦", false, null, false, null),
        new("loot_wolf_fang", null, null, null, null, false, null, null, false, null, true, null),
        new("shrimp_cooked", "cooking", "烹飪", "fish", "魚料理", false, null, null, false, null, false, "食物"),
        new("tool_compass", null, null, null, null, false, null, null, false, null, false, "工具與道具"),
        new("chest_farm", null, null, null, null, false, null, null, false, null, false, "道具與其他"),
        new("bones", null, null, null, null, false, null, null, false, null, false, "道具與其他"),
        new("shard_dragon", null, null, null, null, false, null, null, false, null, false, "道具與其他"),
    };

    /// <summary>How many more chests can be opened before the bank is full.</summary>
    public int ChestRoom { get; set; } = 30;

    private Dictionary<string, BankItemUseDto> BuildUses() => new()
    {
        ["chest_farm"] = new()
        {
            Open = new()
            {
                RequirementsMet = true,
                Drops = new()
                {
                    new() { Name = "化肥", IconUrl = "/api/icon/compost", MinQuantity = 5, MaxQuantity = 5, Chance = 1 },
                    new() { Name = "馬鈴薯種子", IconUrl = "/api/icon/seed_potato", MinQuantity = 10, MaxQuantity = 40, Chance = 0.6 },
                    new() { Name = "曼塔萊姆藥草種子", IconUrl = "/api/icon/seed_mantalyme", MinQuantity = 1, MaxQuantity = 3, Chance = 0.392 },
                    new() { Name = "農夫的幸運草帽", IconUrl = "/api/icon/hat_farmer", MinQuantity = 1, MaxQuantity = 1, Chance = 0.008 },
                }
            }
        },
        ["bones"] = new() { Bury = new() { CurrencyName = "祈禱點數", PerItem = 1 } },
        ["shard_dragon"] = new()
        {
            Upgrades = new()
            {
                new()
                {
                    Id = "up_sword", Name = "龍晶劍", IconUrl = "/api/icon/sword_dragon", MaxTimes = 2, RequirementsMet = true,
                    Costs = new()
                    {
                        new() { Name = "龍晶碎片", IconUrl = "/api/icon/shard_dragon", Required = 10, Available = _bank["shard_dragon"].Qty },
                        new() { Name = "鐵錠", IconUrl = "/api/icon/bar_iron", Required = 5, Available = _bank["bar_iron"].Qty }
                    }
                },
                new()
                {
                    Id = "up_shield", Name = "龍晶盾", IconUrl = "/api/icon/shield_dragon", MaxTimes = 0, RequirementsMet = false,
                    Requirements = new() { new() { Text = "鍛造等級 50", IsMet = false } },
                    Costs = new() { new() { Name = "龍晶碎片", IconUrl = "/api/icon/shard_dragon", Required = 30, Available = _bank["shard_dragon"].Qty, Insufficient = true } }
                }
            }
        }
    };

    private readonly Dictionary<string, int> _shopBought = new(StringComparer.Ordinal);
    private readonly HashSet<string> _wateredPlots = new(StringComparer.Ordinal), _compostedPlots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _farmStates = new(StringComparer.Ordinal)
    {
        ["plot_1"] = "ready",
        ["plot_2"] = "growing",
        ["plot_3"] = "empty",
        ["plot_4"] = "unpurchased",
    };

    private readonly Dictionary<string, string> _questStates = new(StringComparer.Ordinal)
    {
        ["q_claim"] = "claimable",
        ["q_prog"] = "in_progress",
        ["q_avail"] = "available",
        ["q_lock"] = "locked",
        ["q_done"] = "completed",
    };

    private readonly Dictionary<string, bool> _activePrayers = new(StringComparer.Ordinal)
    {
        ["prayer_atk"] = true,
        ["prayer_def"] = false,
    };

    private readonly byte[] _placeholderSvg = System.Text.Encoding.UTF8.GetBytes(
        """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32"><rect width="32" height="32" rx="6" fill="#2a2d36"/><circle cx="16" cy="16" r="9" fill="#e5b84b"/></svg>""");

    /// <summary>The mod's settings, for the parts of the bridge that read or change them.</summary>
    public RemoteConfig? Config { get; set; }
    private bool ShowsGameOnly => Config?.Snapshot().ExtraContentLevel == ExtraContent.GameOnly;

    public RemoteSnapshot GetSnapshot(int gainsWindowMinutes)
    {
        lock (_lock)
        {
            var mode = ParseMode(_eatMode);
            var plan = AutoEatPlanner.Compute(mode, _customEatPct, _playerHp, PlayerMaxHp, EnemyMaxHit, EnemyCritChance, EnemyCritMult, 60, 0.40, 0.80, 1.0, "zh-TW");
            var eatStatus = new AutoEatStatusDto
            {
                Mode = _eatMode,
                CustomPercent = _customEatPct,
                TriggerHp = plan.TriggerHp,
                TriggerPercent = plan.TriggerPercent,
                FoodCountPerTrigger = plan.FoodCountTypical,
                HealTargetHp = plan.ProjectedHpAfterEat,
                IncludesCrit = plan.IncludesCrit,
                BelowVanillaOverride = plan.OverridesVanillaThreshold,
                OneShotWarning = plan.OneShotWarning,
                Summary = plan.Summary
            };

            return new RemoteSnapshot
            {
                HasActiveCharacter = true,
                IsComputingOffline = false,
                Locale = "zh-TW",
                CharacterName = "測試勇者",
                AllowControls = true,
                ServerTimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Alerts = new()
                {
                    new AlertDto
                    {
                        Id = "crops_ready",
                        Severity = "info",
                        Title = "可收穫的田地 ×1",
                        Detail = "點擊全部收穫",
                        ActionTab = "skills",
                        ActionCommand = "farm_harvest_all"
                    },
                    new AlertDto
                    {
                        Id = "low_food",
                        Severity = "warn",
                        Title = "食物數量偏低",
                        Detail = "烤蝦 ×8",
                        ActionTab = "combat"
                    }
                },
                ActiveActivities = new()
                {
                    new ActiveActivityDto
                    {
                        Kind = "combat",
                        EntityId = "combat",
                        EntityName = "戰鬥",
                        TargetId = "frost_wolf",
                        TargetName = "霜狼",
                        IconUrl = "/api/icon/enemy_wolf",
                        Level = 42,
                        Progress = 0.62,
                        RemainingSeconds = 3.2,
                        IntervalSeconds = 2.4
                    },
                    new ActiveActivityDto
                    {
                        Kind = "skill",
                        EntityId = _activeSkill,
                        EntityName = "鍛造",
                        TargetId = _activeRecipe,
                        TargetName = "鐵製胸甲",
                        IconUrl = "/api/icon/bar_iron",
                        Level = 38,
                        LevelCap = 99,
                        LevelProgress = 0.54,
                        XpToNext = 2450,
                        Progress = 0.45,
                        RemainingSeconds = 1.6,
                        IntervalSeconds = 3.0,
                        ItemInfo = _activeSkill == "hunting" ? new RecipeCountInfoDto { Owned = 214, EquippedSupplyLabel = "陷阱 (基礎圈套陷阱)", EquippedSupplyCount = 30 } : new RecipeCountInfoDto
                        {
                            Owned = 4,
                            CraftableTimes = 7,
                            OutputQuantity = 1,
                            Ingredients = new()
                            {
                                new IngredientCostDto { Id = "bar_iron", Name = "鐵錠", IconUrl = "/api/icon/bar_iron", Required = 5, Available = _bank["bar_iron"].Qty }
                            }
                        }
                    }
                },
                Combat = BuildCombatSnapshot(eatStatus, plan),
                BankSummary = new BankSummaryDto
                {
                    Gold = _gold,
                    SlayerCoins = _slayerCoins,
                    UsedSlots = _bank.Count(kv => kv.Value.Qty > 0),
                    MaxSlots = 60
                },
                FarmingSummary = new FarmingSummaryDto
                {
                    IsVisible = true,
                    Name = "農耕",
                    IconUrl = "/api/icon/skill_farming",
                    Level = 24,
                    NextCropName = "馬鈴薯",
                    NextCropIconUrl = "/api/icon/crop_potato",
                    NextCropSeconds = 754,
                    NextCropProgress = 0.62,
                    TotalPlots = 4,
                    ReadyCount = _farmStates.Values.Count(s => s == "ready"),
                    GrowingCount = _farmStates.Values.Count(s => s == "growing"),
                    EmptyCount = _farmStates.Values.Count(s => s == "empty"),
                    WaterableCount = _farmStates.Count(s => s.Value == "growing" && !_wateredPlots.Contains(s.Key))
                },
                RanchingSummary = new RanchingSummaryDto
                {
                    IsVisible = true,
                    Name = "畜牧",
                    IconUrl = "/api/icon/skill_ranching",
                    Level = 12,
                    EnclosureCount = 2,
                    AnimalCount = 12,
                    Happiness = 0.92,
                    NextProductSeconds = 2045,
                    FeedSeconds = 190800,
                    RequiresAttention = true,
                    AnimalsWantingPets = 3,
                    Issues = new() { new EnclosureIssueDto { Name = "雞舍", Kind = "repair_best", Value = 0.76 } },
                    CriticalRepair = CriticalPlan()
                },
                Tracker = !ShowsGameOnly ? null : new TrackerDto
                {
                    PeriodMinutes = 10,
                    Rates = new()
                    {
                        new TrackerRateDto { Id = "gp", Name = "金幣", IconUrl = "/api/icon/gp", PerHour = 12840 },
                        new TrackerRateDto { Id = "loot_wolf_fang", Name = "霜狼牙", IconUrl = "/api/icon/loot_wolf_fang", PerHour = 32.4 },
                        new TrackerRateDto { Id = "shrimp_cooked", Name = "烤蝦", IconUrl = "/api/icon/shrimp_cooked", PerHour = -18 }
                    }
                },
                Gains = new GainsSnapshotDto
                {
                    WindowMinutes = gainsWindowMinutes > 0 ? gainsWindowMinutes : _gainsWindow,
                    EffectiveMinutes = 30.0,
                    SessionStartedAtMs = _sessionStartMs,
                    Items = new()
                    {
                        new GainsItemDto { ItemId = "ore_iron", Name = "鐵礦", IconUrl = "/api/icon/ore_iron", Gained = 240, PerHour = 480 },
                        new GainsItemDto { ItemId = "loot_wolf_fang", Name = "霜狼牙", IconUrl = "/api/icon/loot_wolf_fang", Gained = 16, PerHour = 32 }
                    }
                }
            };
        }
    }

    private CombatSnapshotDto BuildCombatSnapshot(AutoEatStatusDto eatStatus, AutoEatPlan plan)
    {
        var trained = _selectedStance switch
        {
            "slash" => new HashSet<string> { "attack", "strength", "hitpoints" },
            "block" => new HashSet<string> { "defence", "hitpoints" },
            _ => new HashSet<string> { "attack", "hitpoints" }
        };

        return new CombatSnapshotDto
        {
            IsFighting = true,
            IsSpawning = IsSpawning,
            IsNextFoodAutomatic = Config?.Read(ExtraContent.SwitchesFood) == true,
            StopsWithoutFood = Config?.Read(ExtraContent.StopsWithoutFood) == true,
            IsStanceAutomatic = Config != null && ExtraContent.PicksStance(Config.Snapshot()),
            StateLabel = IsSpawning ? "正在生成……" : "戰鬥中",
            AreaId = "frost_woods",
            AreaName = "霜雪森林",
            EnemyId = "frost_wolf",
            EnemyName = IsSpawning ? "正在生成……" : "霜狼",
            EnemyIconUrl = "/api/icon/enemy_wolf",
            EnemyHp = _enemyHp,
            EnemyMaxHp = EnemyMaxHp,
            EnemyMaxHit = EnemyMaxHit,
            EnemyMaxHitInclCrit = (int)Math.Ceiling(EnemyMaxHit * EnemyCritMult),
            EnemyCanCrit = true,
            Details = BuildDetails(),
            PlayerHp = _playerHp,
            PlayerMaxHp = PlayerMaxHp,
            PlayerMaxHit = 64,
            AutoEatThresholdHp = plan.TriggerHp,
            AutoEatThresholdPercent = plan.TriggerPercent,
            IsAutoEatRisky = plan.TriggerHp < (int)Math.Ceiling(EnemyMaxHit * EnemyCritMult),
            CanBeOneShot = plan.OneShotWarning,
            AutoEat = eatStatus,
            SelectedFood = new FoodSlotDto
            {
                ItemId = "shrimp_cooked",
                Name = "烤蝦",
                IconUrl = "/api/icon/shrimp_cooked",
                Quantity = _bank["shrimp_cooked"].Qty,
                HealAmount = 60,
                AutoEatHealAmount = 60
            },
            AvailableFoods = new()
            {
                new FoodSlotDto { ItemId = "shrimp_cooked", Name = "烤蝦", IconUrl = "/api/icon/shrimp_cooked", Quantity = _bank["shrimp_cooked"].Qty, HealAmount = 60, AutoEatHealAmount = 60 },
                new FoodSlotDto { ItemId = "crab_cooked", Name = "烤螃蟹", IconUrl = "/api/icon/crab_cooked", Quantity = 340, HealAmount = 150, AutoEatHealAmount = 150 },
                new FoodSlotDto { ItemId = "carrot", Name = "胡蘿蔔", IconUrl = "/api/icon/carrot", Quantity = 1240, HealAmount = 40, AutoEatHealAmount = 40 }
            },
            Stances = new()
            {
                new StanceDto
                {
                    Id = "slash",
                    Name = "斬擊 (Slash)",
                    IsSelected = _selectedStance == "slash",
                    HitChance = 82.4,
                    Matchup = "best",
                    XpShares = new()
                    {
                        new StanceXpShareDto { SkillId = "attack", SkillName = "攻擊", Percent = 50 },
                        new StanceXpShareDto { SkillId = "strength", SkillName = "力量", Percent = 25 },
                        new StanceXpShareDto { SkillId = "hitpoints", SkillName = "生命", Percent = 25 }
                    }
                },
                new StanceDto
                {
                    Id = "block",
                    Name = "格擋 (Block)",
                    IsSelected = _selectedStance == "block",
                    HitChance = 61,
                    Matchup = "worst",
                    XpShares = new()
                    {
                        new StanceXpShareDto { SkillId = "defence", SkillName = "防禦", Percent = 70 },
                        new StanceXpShareDto { SkillId = "hitpoints", SkillName = "生命", Percent = 30 }
                    },
                    BonusEffects = new() { "+3 防禦等級" }
                }
            },
            CombatSkills = new()
            {
                new CombatSkillXpDto { Id = "attack", Name = "攻擊", Level = 40, LevelCap = 99, Progress = 0.72, XpToNext = 12300, IsTrainedByStance = trained.Contains("attack"), IsGaining = trained.Contains("attack") },
                new CombatSkillXpDto { Id = "strength", Name = "力量", Level = 38, LevelCap = 99, Progress = 0.40, XpToNext = 18500, IsTrainedByStance = trained.Contains("strength"), IsGaining = trained.Contains("strength") },
                new CombatSkillXpDto { Id = "defence", Name = "防禦", Level = 35, LevelCap = 99, Progress = 0.25, XpToNext = 21100, IsTrainedByStance = trained.Contains("defence"), IsGaining = trained.Contains("defence") },
                new CombatSkillXpDto { Id = "hitpoints", Name = "生命", Level = 42, LevelCap = 99, Progress = 0.88, XpToNext = 5200, IsTrainedByStance = trained.Contains("hitpoints"), IsGaining = trained.Contains("hitpoints") }
            },
            Loadouts = new()
            {
                new LoadoutDto { Id = "lo_1", Name = "近戰套裝", IsSelected = true, IsUnlocked = true },
                new LoadoutDto { Id = "lo_2", Name = "遠程套裝", IsSelected = false, IsUnlocked = true },
                new LoadoutDto { Id = "lo_3", Name = "進階配置", IsSelected = false, IsUnlocked = false, UnlockConditions = new() { "商店購買裝備配置欄" } }
            },
            EquipmentSlots = new()
            {
                new EquipmentSlotSummaryDto { SlotId = "weapon", SlotName = "主手", EquippedItemId = "sword_bronze", EquippedItemName = "青銅長劍", IconUrl = "/api/icon/sword_bronze", Quantity = 1, IsOccupied = true },
                new EquipmentSlotSummaryDto { SlotId = "body", SlotName = "身體", EquippedItemId = null, EquippedItemName = null, IsOccupied = false },
                new EquipmentSlotSummaryDto { SlotId = "ammo", SlotName = "彈藥", EquippedItemId = "stone_arrow", EquippedItemName = "石箭矢", IconUrl = "/api/icon/stone_arrow", Quantity = 1840, IsStack = true }
            },
            BuffGroups = new()
            {
                new BuffGroupDto
                {
                    Type = "prayer",
                    Title = "祈禱",
                    Entries = new()
                    {
                        new BuffEntryDto { Id = "prayer_atk", Name = "精準打擊", IsActive = _activePrayers["prayer_atk"], Effects = new() { "+5% 近戰命中" } },
                        new BuffEntryDto { Id = "prayer_def", Name = "厚重皮膚", IsActive = _activePrayers["prayer_def"], Effects = new() { "+5% 物理防禦" } },
                        LockedMask.Apply(new BuffEntryDto { Id = "prayer_secret", Name = "神聖之力", Effects = new() { "+15% 近戰命中" }, UnlockConditions = new() { "祈禱等級達到 40" } }, zh: true)
                    }
                }
            },
            SlayerMasters = new()
            {
                new SlayerMasterDto
                {
                    Id = "sm_novice",
                    Name = "見習屠殺者導師",
                    IsLocked = false,
                    AutoSlayerEnabled = _autoSlayer,
                    TaskEnemyId = "frost_wolf",
                    TaskEnemyName = "霜狼",
                    TaskAreaId = "frost_woods",
                    TaskProgress = 16,
                    TaskLength = 30,
                    RerollCostText = "100",
                    ExtendCostText = "250",
                    CanAffordReroll = _slayerCoins >= 100,
                    CanAffordExtend = _slayerCoins >= 250
                },
                new SlayerMasterDto
                {
                    Id = "sm_master",
                    Name = "宗師屠殺者導師",
                    IsLocked = true,
                    UnlockConditions = new() { "屠殺者等級達到 60" }
                }
            },
            AreaCategories = new()
            {
                new CombatAreaCategoryDto
                {
                    Id = "wilds",
                    Name = "野外區域",
                    IsAdvised = true,
                    Areas = new()
                    {
                        new CombatAreaDto
                        {
                            Id = "frost_woods",
                            Name = "霜雪森林",
                            Enemies = new()
                            {
                                new CombatEnemyDto { Id = "frost_wolf", Name = "霜狼", CombatLevel = 42, MaxHp = 240, IsFighting = true },
                                new CombatEnemyDto { Id = "frost_fox", Name = "霜狐", CombatLevel = 38, MaxHp = 180, BestFor = new() { BestFor("attack", "攻擊", "刺擊") } },
                                LockedMask.Apply(new CombatEnemyDto { Id = "ice_golem", Name = "冰霜魔像", CombatLevel = 68, MaxHp = 650, UnlockConditions = new() { "擊敗霜狼 20 次" } }, zh: true)
                            }
                        },
                        new CombatAreaDto
                        {
                            Id = "old_mine",
                            Name = "廢棄礦坑",
                            Enemies = new()
                            {
                                new CombatEnemyDto { Id = "mine_bat", Name = "礦坑蝙蝠", CombatLevel = 21, MaxHp = 90 },
                                new CombatEnemyDto { Id = "stone_guard", Name = "石像守衛", CombatLevel = 45, MaxHp = 310, BestFor = new() { BestFor("strength", "力量", "劈砍"), BestFor("defence", "防禦", "格擋") } }
                            }
                        },
                        new CombatAreaDto
                        {
                            Id = "volcano",
                            Name = "焦岩火山",
                            IsLocked = true,
                            UnlockConditions = new() { "完成任務：冰原試煉" }
                        }
                    }
                }
            }
        };
    }

    private static BestForDto BestFor(string id, string name, string stance) => new() { SkillId = id, SkillName = name, IconUrl = "/api/icon/skill_" + id, StanceName = stance };

    public SkillsSnapshotDto GetSkillsSnapshot()
    {
        lock (_lock)
        {
            var snapshot = new SkillsSnapshotDto
            {
                StatIcons = new()
                {
                    Xp = "/api/icon/stat_xp", Steps = "/api/icon/stat_steps", Interval = "/api/icon/stat_interval",
                    Health = "/api/icon/stat_health", BreakChance = "/api/icon/stat_break"
                },
                Skills = new()
                {
                    new SkillListEntryDto
                    {
                        Id = "smithing",
                        Name = "鍛造",
                        IconUrl = "/api/icon/bar_iron",
                        Level = 38,
                        LevelCap = 99,
                        Progress = 0.54,
                        XpToNext = 2450,
                        IsActive = _activeSkill == "smithing",
                        ActiveCategoryId = "armor",
                        Categories = new()
                        {
                            new SkillCategoryDto
                            {
                                Id = "armor",
                                Name = "護甲",
                                Subcategories = new()
                                {
                                    new SkillSubcategoryDto
                                    {
                                        Id = "iron",
                                        Name = "鐵製",
                                        Recipes = new()
                                        {
                                            new SkillRecipeDto
                                            {
                                                Id = "iron_platebody",
                                                CategoryId = "armor",
                                                Name = "鐵製胸甲",
                                                IconUrl = "/api/icon/bar_iron",
                                                IsActive = _activeSkill == "smithing" && _activeRecipe == "iron_platebody",
                                                IsLocked = false,
                                                CanStart = true,
                                                Details = Crafted(190, 5, 12),
                                                ItemInfo = new RecipeCountInfoDto
                                                {
                                                    Owned = 4,
                                                    CraftableTimes = 7,
                                                    OutputQuantity = 1,
                                                    Ingredients = new()
                                                    {
                                                        new IngredientCostDto { Id = "bar_iron", Name = "鐵錠", Required = 5, Available = _bank["bar_iron"].Qty }
                                                    }
                                                }
                                            },
                                            new SkillRecipeDto
                                            {
                                                Id = "iron_helmet",
                                                CategoryId = "armor",
                                                Name = "鐵製頭盔",
                                                IsActive = _activeSkill == "smithing" && _activeRecipe == "iron_helmet",
                                                IconUrl = "/api/icon/bar_iron",
                                                IsLocked = false,
                                                CanStart = true,
                                                Details = Crafted(76, 2, 5),
                                                ItemInfo = new RecipeCountInfoDto { Owned = 2, CraftableTimes = 11, OutputQuantity = 1, Ingredients = new() { new IngredientCostDto { Id = "bar_iron", Name = "鐵錠", Required = 3, Available = _bank["bar_iron"].Qty } } }
                                            },
                                            new SkillRecipeDto
                                            {
                                                Id = "iron_boots",
                                                CategoryId = "armor",
                                                Name = "鐵製長靴",
                                                IconUrl = "/api/icon/bar_iron",
                                                IsLocked = false,
                                                CanStart = true,
                                                Details = Crafted(60, 2, 4.5),
                                                ItemInfo = new RecipeCountInfoDto { Owned = 1, CraftableTimes = 17, OutputQuantity = 1, Ingredients = new() { new IngredientCostDto { Id = "bar_iron", Name = "鐵錠", Required = 2, Available = _bank["bar_iron"].Qty } } }
                                            },
                                            new SkillRecipeDto
                                            {
                                                Id = "iron_gloves",
                                                CategoryId = "armor",
                                                Name = "鐵製護手",
                                                IconUrl = "/api/icon/bar_iron",
                                                IsLocked = false,
                                                CanStart = true,
                                                Details = Crafted(60, 2, 4.5),
                                                ItemInfo = new RecipeCountInfoDto { Owned = 3, CraftableTimes = 17, OutputQuantity = 1, Ingredients = new() { new IngredientCostDto { Id = "bar_iron", Name = "鐵錠", Required = 2, Available = _bank["bar_iron"].Qty } } }
                                            },
                                            new SkillRecipeDto
                                            {
                                                Id = "iron_shield",
                                                CategoryId = "armor",
                                                Name = "鐵製圓盾",
                                                IconUrl = "/api/icon/bar_iron",
                                                IsLocked = false,
                                                CanStart = true,
                                                Details = Crafted(114, 3, 8.5),
                                                ItemInfo = new RecipeCountInfoDto { Owned = 0, CraftableTimes = 8, OutputQuantity = 1, Ingredients = new() { new IngredientCostDto { Id = "bar_iron", Name = "鐵錠", Required = 4, Available = _bank["bar_iron"].Qty } } }
                                            },
                                            new SkillRecipeDto
                                            {
                                                Id = "iron_platelegs",
                                                CategoryId = "armor",
                                                Name = "鐵製護腿",
                                                IconUrl = "/api/icon/bar_iron",
                                                IsLocked = false,
                                                CanStart = true,
                                                Details = Crafted(152, 4, 9.5),
                                                ItemInfo = new RecipeCountInfoDto { Owned = 2, CraftableTimes = 8, OutputQuantity = 1, Ingredients = new() { new IngredientCostDto { Id = "bar_iron", Name = "鐵錠", Required = 4, Available = _bank["bar_iron"].Qty } } }
                                            },
                                            new SkillRecipeDto
                                            {
                                                Id = "iron_greaves",
                                                CategoryId = "armor",
                                                Name = "鐵製脛甲",
                                                IconUrl = "/api/icon/bar_iron",
                                                IsLocked = false,
                                                CanStart = true,
                                                Details = Crafted(110, 3, 7),
                                                ItemInfo = new RecipeCountInfoDto { Owned = 1, CraftableTimes = 11, OutputQuantity = 1, Ingredients = new() { new IngredientCostDto { Id = "bar_iron", Name = "鐵錠", Required = 3, Available = _bank["bar_iron"].Qty } } }
                                            },
                                            new SkillRecipeDto
                                            {
                                                Id = "iron_gauntlets",
                                                CategoryId = "armor",
                                                Name = "鐵製重手甲",
                                                IconUrl = "/api/icon/bar_iron",
                                                IsLocked = false,
                                                CanStart = true,
                                                Details = Crafted(70, 2, 5),
                                                ItemInfo = new RecipeCountInfoDto { Owned = 0, CraftableTimes = 11, OutputQuantity = 1, Ingredients = new() { new IngredientCostDto { Id = "bar_iron", Name = "鐵錠", Required = 3, Available = _bank["bar_iron"].Qty } } }
                                            },
                                            new SkillRecipeDto
                                            {
                                                Id = "iron_tower_shield",
                                                CategoryId = "armor",
                                                Name = "鐵製塔盾",
                                                IconUrl = "/api/icon/bar_iron",
                                                IsLocked = false,
                                                CanStart = true,
                                                Details = Crafted(228, 6, 14),
                                                ItemInfo = new RecipeCountInfoDto { Owned = 0, CraftableTimes = 5, OutputQuantity = 1, Ingredients = new() { new IngredientCostDto { Id = "bar_iron", Name = "鐵錠", Required = 6, Available = _bank["bar_iron"].Qty } } }
                                            },
                                            LockedMask.Apply(new SkillRecipeDto
                                            {
                                                Id = "mythril_plate",
                                                CategoryId = "armor",
                                                Name = "秘銀胸甲",
                                                IsLocked = true,
                                                CanStart = false,
                                                UnlockConditions = new() { "鍛造等級達到 65" }
                                            }, "鎖定", keepShape: false)
                                        }
                                    }
                                }
                            },
                            new SkillCategoryDto
                            {
                                Id = "astral",
                                Name = "鎖定",
                                IsLocked = true,
                                UnlockConditions = new() { "完成星界祭壇解鎖", "鍛造等級達到 80" }
                            }
                        }
                    },
                    BuildMining(),
                    BuildThieving(),
                    BuildWoodcutting(),
                    BuildFishing(),
                    BuildHunting(),
                    BuildAgility(),
                    BuildAstrology(),
                    new SkillListEntryDto { Id = "cooking", Name = "烹飪", Level = 31, LevelCap = 99, Progress = 0.74 },
                    new SkillListEntryDto { Id = "firemaking", Name = "生火", Level = 27, LevelCap = 99, Progress = 0.36 },
                    new SkillListEntryDto
                    {
                        Id = "farming",
                        Name = "農耕",
                        Level = 22,
                        LevelCap = 99,
                        Progress = 0.3,
                        IsFarming = true,
                        Gear = BuildGear()
                    },
                    new SkillListEntryDto { Id = "ranching", Name = "畜牧", IconUrl = "/api/icon/skill_ranching", Level = 12, LevelCap = 99, Progress = 0.4, XpToNext = 820, IsRanching = true },
                    new SkillListEntryDto
                    {
                        Id = "beastcrafting",
                        Name = "獸魂工藝",
                        Level = 1,
                        LevelCap = 99,
                        Progress = 0,
                        IsLocked = true,
                        UnlockConditions = new() { "在商店購買獸魂工坊執照", "完成任務：荒野啟程" }
                    }
                },
                Ranching = new RanchingDetailDto
                {
                    Lands = new()
                    {
                        new RanchingLandDto
                        {
                            Id = "land_1", Name = "北側草地", IsPurchased = true, EnclosureName = "雞舍", EnclosureIconUrl = "/api/icon/coop", AnimalCount = 8, AnimalLimit = 10,
                            Happiness = 0.71, Hunger = 1, Maintenance = 0.42, Satisfaction = 0.64, AnimalsWantingPets = 3,
                            Animals = new() { new RanchingAnimalCountDto { Name = "雞", IconUrl = "/api/icon/chicken", Count = 8 } }
                        },
                        new RanchingLandDto
                        {
                            Id = "land_2", Name = "河邊牧場", IsPurchased = true, EnclosureName = "牧場圍欄", EnclosureIconUrl = "/api/icon/pasture", AnimalCount = 4, AnimalLimit = 6,
                            Happiness = 0.96, Hunger = 1, Maintenance = 0.93, Satisfaction = 0.94,
                            Animals = new() { new RanchingAnimalCountDto { Name = "乳牛", IconUrl = "/api/icon/cow", Count = 3 }, new RanchingAnimalCountDto { Name = "綿羊", IconUrl = "/api/icon/sheep", Count = 1 } }
                        },
                        new RanchingLandDto { Id = "land_3", Name = "山坡地", PurchaseCostText = "250K GP" },
                        new RanchingLandDto { Id = "land_4", Name = "鎖定", IsLocked = true, UnlockConditions = new() { "畜牧等級 40" } }
                    }
                },
                Farming = new FarmingDetailDto
                {
                    Level = 22,
                    Categories = new()
                    {
                        new FarmingCategoryDto
                        {
                            Id = "allotment",
                            Name = "菜園",
                            Plots = new()
                            {
                                new FarmingPlotDto { Id = "plot_1", Name = "菜園 1", IsPurchased = true, State = _farmStates["plot_1"], RecipeName = "馬鈴薯", Progress = 1, CanHarvest = _farmStates["plot_1"] == "ready", CanPlant = _farmStates["plot_1"] == "empty" },
                                new FarmingPlotDto { Id = "plot_2", Name = "菜園 2", IsPurchased = true, State = _farmStates["plot_2"], RecipeName = "胡蘿蔔", Progress = 0.65, RemainingSeconds = 420, CanWater = _farmStates["plot_2"] == "growing" && !_wateredPlots.Contains("plot_2"), IsWatered = _wateredPlots.Contains("plot_2") },
                                new FarmingPlotDto { Id = "plot_3", Name = "菜園 3", IsPurchased = true, State = _farmStates["plot_3"], CanPlant = _farmStates["plot_3"] == "empty", CanCompost = _farmStates["plot_3"] == "empty" && !_compostedPlots.Contains("plot_3"), CompostName = _compostedPlots.Contains("plot_3") ? "堆肥" : null },
                                new FarmingPlotDto { Id = "plot_4", Name = "菜園 4", IsPurchased = _farmStates["plot_4"] != "unpurchased", CanPurchase = _farmStates["plot_4"] == "unpurchased", PurchaseCostText = "5,000 GP", State = _farmStates["plot_4"] == "unpurchased" ? "locked" : "empty" }
                            },
                            Seeds = new()
                            {
                                new FarmingSeedDto { Id = "seed_potato", Name = "馬鈴薯種子", Owned = 25, SeedCost = 3 }
                            }
                        },
                        new FarmingCategoryDto
                        {
                            Id = "herb",
                            Name = "藥草園",
                            Plots = new()
                            {
                                new FarmingPlotDto { Id = "herb_1", Name = "藥草 1", IsPurchased = true, State = "empty", CanPlant = true }
                            },
                            Seeds = new()
                            {
                                new FarmingSeedDto { Id = "seed_garum", Name = "加侖草種子", Owned = 10, SeedCost = 2 }
                            }
                        }
                    },
                    Composts = new()
                    {
                        new ItemChoiceDto { Id = "compost", Name = "堆肥", IconUrl = "/api/icon/compost", Quantity = 40 - _compostedPlots.Count }
                    }
                }
            };
            // The live bridge does not work out the averages either when the player does not want them.
            foreach (var skill in snapshot.Skills)
                if (!ShowsGameOnly) XpRate.MarkBest(skill);
                else foreach (var recipe in skill.Categories.SelectMany(c => c.Subcategories).SelectMany(x => x.Recipes))
                    if (recipe.Details != null) recipe.Details.XpPerSecond = null;
            return snapshot;
        }
    }

    private static RecipeDetailsDto Crafted(long price, int steps, double xp, double seconds = 1.5) => new()
    {
        SellPrice = price, SellIconUrl = "/api/icon/cur_gp", Steps = steps, Xp = xp, IntervalSeconds = seconds,
        XpPerSecond = XpRate.PerSecond(xp, seconds * 1000 * XpRate.AverageActions(steps, 0.05))
    };

    private SkillListEntryDto BuildFishing()
    {
        // Numbers of the first location in the game data. Basic bait adds 3 points of fish chance.
        double bait = _bait == "basic_bait" ? 0.03 : 0;
        static ItemChanceDto Item(string id, string name, double chance) =>
            new() { Id = id, Name = name, IconUrl = "/api/icon/item_" + id, Chance = chance };
        SkillRecipeDto Spot(string id, string name, double fish, (string Id, string Name, double Share)[] catches, ItemChanceDto special, bool unlocked = true) => new()
        {
            Id = id,
            CategoryId = "shallow",
            Name = name,
            IconUrl = "/api/icon/rec_" + id,
            IsActive = _activeSkill == "fishing" && _activeRecipe == id,
            CanStart = true,
            Details = new() { SellPrice = catches.Length == 1 ? 3 : null, SellIconUrl = "/api/icon/cur_gp", Xp = 8 + catches.Length * 5, IntervalSeconds = 4, MaxIntervalSeconds = 8 + catches.Length, XpPerSecond = XpRate.PerSecond(8 + catches.Length * 5, 6000 + catches.Length * 500) },
            ItemInfo = new RecipeCountInfoDto { Owned = 1240, EquippedSupplyLabel = "魚餌 (基礎魚餌)", EquippedSupplyCount = 86 },
            Fishing = new FishingSpotDto
            {
                Fish = catches.Select(c => Item(c.Id, c.Name, (fish + bait) * c.Share)).ToList(),
                Junk = Item("junk", "垃圾", 1 - fish - bait),
                Specials = new() { special },
                PriorityItemId = _priority.GetValueOrDefault(id),
                PriorityUnlocked = unlocked,
                PriorityConditions = unlocked ? new() : new() { "精通公會階級達到「熟練釣手」" }
            }
        };

        return new SkillListEntryDto
        {
            Id = "fishing",
            Name = "釣魚",
            Level = 29,
            LevelCap = 99,
            Progress = 0.22,
            IsActive = _activeSkill == "fishing",
            ActiveCategoryId = "shallow",
            Bait = new FishingBaitDto
            {
                SelectedItemId = _bait,
                Options = new()
                {
                    new() { Id = "basic_bait", Name = "基礎魚餌", IconUrl = "/api/icon/item_basic_bait", Quantity = 86, Effects = new() { "+3% 釣到魚的機率" } },
                    new() { Id = "glowfin_bait", Name = "螢光鰭魚餌", IconUrl = "/api/icon/item_glowfin_bait", Quantity = 12, Effects = new() { "+20% 特殊物品機率" } },
                    new() { Id = "giant_bait", Name = "巨魚魚餌", IconUrl = "/api/icon/item_giant_bait", Quantity = 0, Effects = new() { "+8% 雙倍機率" } }
                }
            },
            Categories = new()
            {
                new SkillCategoryDto
                {
                    Id = "shallow",
                    Name = "淺灘海岸",
                    Subcategories = new()
                    {
                        new SkillSubcategoryDto
                        {
                            Id = "default",
                            Recipes = new()
                            {
                                Spot("shallow_pools", "淺水池", 0.8, [("raw_shrimp", "生蝦", 1)], Item("bait_box", "魚餌盒", 0.01), unlocked: false),
                                Spot("sardine_shoal", "沙丁魚群", 0.8, [("raw_sardine", "生沙丁魚", 0.5), ("raw_shrimp", "生蝦", 0.5)], Item("pearl_clam", "珍珠蚌", 0.005)),
                                Spot("lobster_reef", "龍蝦礁", 0.9, [("raw_sardine", "生沙丁魚", 4 / 9.0), ("raw_lobster", "生龍蝦", 5 / 9.0)], Item("lost_ring", "失落的釣魚戒指", 0.00006)),
                                LockedMask.Apply(new SkillRecipeDto { Id = "locked_spot", CategoryId = "shallow", Name = "深水區", UnlockConditions = new() { "釣魚等級達到 40" } }, "鎖定", keepShape: false)
                            }
                        }
                    }
                }
            }
        };
    }

    // Numbers of the game data (v0.11.9).
    // Gear that opens entries. Items, slots and requirements as in the game data (v0.11.9).
    private static readonly Dictionary<string, (string Name, string SlotType, bool Stacks)> SkillTools = new()
    {
        ["starfall_log"] = ("星落開採紀錄", "log", true), ["golden_log"] = ("金色星落開採紀錄", "log", true), ["meteorite_log"] = ("隕石開採紀錄", "log", true),
        ["wizard_hat"] = ("烈火巫師帽", "hat", false), ["wizard_robes"] = ("烈火巫師長袍", "torso", false), ["thief_hood"] = ("盜賊兜帽", "hat", false),
        ["lockpick"] = ("撬鎖器", "tool", true), ["thug_key"] = ("惡棍寶箱鑰匙", "tool", false)
    };
    private readonly Dictionary<string, int> _toolBank = new() { ["starfall_log"] = 12, ["meteorite_log"] = 3, ["golden_log"] = 5, ["wizard_hat"] = 1, ["wizard_robes"] = 1, ["lockpick"] = 20 };
    private readonly Dictionary<string, (string Item, int Quantity)> _toolWorn = new() { ["thieving hat"] = ("thief_hood", 1) };
    private static readonly Dictionary<string, (string Name, int Level, string[] Gear)> GearTargets = new()
    {
        ["mining fallen_star"] = ("墜星", 30, ["starfall_log"]), ["mining golden_star"] = ("黃金墜星", 50, ["golden_log"]), ["mining meteorite"] = ("隕石礦石", 41, ["meteorite_log"]),
        ["thieving thug_chest"] = ("上鎖的惡棍寶箱", 10, ["lockpick", "thug_key"]), ["thieving mage_tower"] = ("法師塔", 28, ["wizard_hat", "wizard_robes"])
    };

    private List<GearPlanner.Need> ReadNeeds(string skill, string id)
    {
        var (_, level, gear) = GearTargets[$"{skill} {id}"];
        bool Worn(string item) => _toolWorn.Any(w => w.Key.StartsWith(skill) && w.Value.Item == item);
        return [new(41 >= level), .. gear.Select((g, i) => new GearPlanner.Need(Worn(g), id == "thug_chest" && i > 0, g))];
    }

    private bool HasGearFor(string skill, string id) => GearTargets.ContainsKey($"{skill} {id}") && GearPlanner.StaysMet([ReadNeeds(skill, id)], []);

    private (List<GearPlanner.Step> Steps, RequiredGearDto Dto)? PlanGear(string skill, string id)
    {
        if (Config?.Snapshot().ExtraContentLevel is not >= ExtraContent.Features || !GearTargets.ContainsKey($"{skill} {id}")) return null;
        var slots = new[] { "hat", "torso", "tool", "log" }.Select(t => new GearPlanner.Slot(t, t, _toolWorn.TryGetValue($"{skill} {t}", out var w) ? w.Item : null)).ToList();
        var steps = GearPlanner.Plan([ReadNeeds(skill, id)], slots, i => new(SkillTools[i].SlotType, _toolBank.GetValueOrDefault(i), Stacks: SkillTools[i].Stacks, IsUsedUp: SkillTools[i].Stacks));
        if (steps == null) return null;
        bool affects = _activeSkill == skill && steps.Any(s => s.ReplacedItemId != null);
        bool stops = affects && GearTargets.ContainsKey($"{skill} {_activeRecipe}") && !GearPlanner.StaysMet([ReadNeeds(skill, _activeRecipe)], steps);
        return (steps, new RequiredGearDto
        {
            PlanId = GearPlanner.Id(steps, affects ? _activeRecipe : null, stops), StopsAction = stops,
            AffectedAction = !affects ? null : GearTargets.TryGetValue($"{skill} {_activeRecipe}", out var t) ? t.Name : _activeRecipe,
            Items = steps.Select(s => new RequiredGearItemDto
            {
                Name = SkillTools[s.ItemId].Name, IconUrl = "/api/icon/item_" + s.ItemId,
                ReplacedName = s.ReplacedItemId == null ? null : SkillTools[s.ReplacedItemId].Name, ReplacedIconUrl = s.ReplacedItemId == null ? null : "/api/icon/item_" + s.ReplacedItemId
            }).ToList()
        });
    }

    private CommandResult EquipRequired(string skill, string id, string? planId)
    {
        if (PlanGear(skill, id) is not { } plan || plan.Dto.PlanId != planId) return CommandResult.Fail("裝備狀態已改變，請再試一次");
        foreach (var s in plan.Steps)
        {
            if (_toolWorn.Remove($"{skill} {s.SlotId}", out var old)) _toolBank[old.Item] = _toolBank.GetValueOrDefault(old.Item) + old.Quantity;
            int amount = SkillTools[s.ItemId].Stacks ? _toolBank[s.ItemId] : 1;
            _toolBank[s.ItemId] -= amount;
            _toolWorn[$"{skill} {s.SlotId}"] = (s.ItemId, amount);
        }
        if (plan.Dto.StopsAction) (_activeSkill, _activeRecipe) = ("", "");
        string back = string.Join("、", plan.Dto.Items.Where(i => i.ReplacedName != null).Select(i => i.ReplacedName));
        return CommandResult.Success($"已裝備：{string.Join("、", plan.Dto.Items.Select(i => i.Name))}" + (back == "" ? "" : $"，已放回倉庫：{back}"));
    }

    /// <summary>A pickpocket target with money, a heist with a reward at the end, and a target with common loot only.</summary>
    private static List<LootTableDto> BuildLoot(string id)
    {
        static ItemDropDto Drop(string icon, string name, long min, long max, double chance) =>
            new() { Name = name, IconUrl = "/api/icon/" + icon, MinQuantity = min, MaxQuantity = max, Chance = chance };
        var common = new LootTableDto
        {
            Kind = LootTableDto.Common, Chance = 0.75,
            Drops = [Drop("item_copper_ore", "銅礦", 1, 3, 0.625), Drop("item_bronze_bar", "青銅錠", 1, 1, 0.25), Drop("item_lockpick", "撬鎖器", 1, 1, 0.125)]
        };
        if (id == "apprentice") return [common];
        var loot = new List<LootTableDto>
        {
            new() { Kind = LootTableDto.Currency, Chance = 1, Drops = [Drop("cur_gp", "金幣", 1, 1250000, 1)] },
            common,
            new()
            {
                Kind = LootTableDto.Rare, Chance = 0.0125,
                Drops = [Drop("item_thug_key", "惡棍寶箱鑰匙", 1, 1, 0.995), Drop("item_wizard_robes", "烈火巫師長袍", 1, 1, 0.005)]
            }
        };
        if (id == "thug_chest") loot.Add(new() { Kind = LootTableDto.Completion, Drops = [Drop("item_gold_bar", "金錠", 10, 20, 1)] });
        return loot;
    }

    private SkillListEntryDto BuildThieving()
    {
        bool tower = HasGearFor("thieving", "mage_tower"), chest = HasGearFor("thieving", "thug_chest");
        SkillRecipeDto Target(string category, string id, string name, bool open) => new()
        {
            Id = id, CategoryId = category, Name = name, IconUrl = "/api/icon/rec_" + id, CanStart = open, IsLocked = !open, IsActive = _activeSkill == "thieving" && _activeRecipe == id,
            Details = !open ? null : new() { SuccessChance = 0.7, Xp = 12, IntervalSeconds = 3, XpPerSecond = 2.8, Loot = BuildLoot(id) },
            UnlockConditions = open ? [] : ["撬鎖器裝備在偷竊工具帶上", "惡棍寶箱鑰匙裝備在偷竊工具帶上"], RequiredGear = open ? null : PlanGear("thieving", id)?.Dto
        };
        return new SkillListEntryDto
        {
            Id = "thieving", Name = "偷竊", Level = 41, LevelCap = 99, Progress = 0.3, IsActive = _activeSkill == "thieving", ActiveCategoryId = "lowtown",
            Categories =
            [
                new() { Id = "lowtown", Name = "下城區", Subcategories = [new() { Id = "default", Recipes = [Target("lowtown", "thug", "惡棍", true), Target("lowtown", "thug_chest", "上鎖的惡棍寶箱", chest)] }] },
                new()
                {
                    Id = "mage_tower", Name = tower ? "法師塔" : "鎖定", IsLocked = !tower, UnlockConditions = tower ? [] : ["烈火巫師帽裝備在偷竊工具帶上", "烈火巫師長袍裝備在偷竊工具帶上"],
                    RequiredGear = tower ? null : PlanGear("thieving", "mage_tower")?.Dto,
                    Subcategories = tower ? [new() { Id = "default", Recipes = [Target("mage_tower", "apprentice", "學徒", true)] }] : []
                }
            ]
        };
    }

    private SkillRecipeDto BuildGearRock(string id)
    {
        var (name, level, gear) = GearTargets[$"mining {id}"];
        bool open = HasGearFor("mining", id);
        var rock = new SkillRecipeDto
        {
            Id = id, CategoryId = "ore", Name = name, IconUrl = "/api/icon/ore_iron", CanStart = open, IsLocked = !open, IsActive = _activeSkill == "mining" && _activeRecipe == id,
            ItemInfo = new RecipeCountInfoDto { Owned = 24 },
            UnlockConditions = open ? [] : [.. level > 41 ? new[] { $"採礦等級達到 {level}" } : [], .. gear.Select(g => $"{SkillTools[g].Name}裝備在採礦工具帶上")],
            Details = open ? new() { BreakChance = 0.25, Xp = 13, IntervalSeconds = 1.5, XpPerSecond = 2.2 } : null
        };
        if (!open) rock = LockedMask.Apply(rock, "鎖定", keepShape: true);
        rock.RequiredGear = open ? null : PlanGear("mining", id)?.Dto;
        return rock;
    }

    private SkillListEntryDto BuildMining()
    {
        static SkillRecipeDto Rock(string category, string id, string name, double chance, double xp, long price) => new()
        {
            Id = id, CategoryId = category, Name = name, IconUrl = "/api/icon/ore_iron", CanStart = true,
            ItemInfo = new RecipeCountInfoDto { Owned = 860 },
            Details = new() { SellPrice = price, SellIconUrl = "/api/icon/cur_gp", BreakChance = chance, Xp = xp, IntervalSeconds = 1.5, XpPerSecond = XpRate.PerSecond(xp, 1500 * XpRate.AverageRockHits(chance, 0)) }
        };
        static SkillCategoryDto Category(string id, string name, params SkillRecipeDto[] rocks) =>
            new() { Id = id, Name = name, Subcategories = new() { new SkillSubcategoryDto { Id = "default", Recipes = rocks.ToList() } } };
        return new SkillListEntryDto
        {
            Id = "mining", Name = "採礦", IconUrl = "/api/icon/ore_iron", Level = 41, LevelCap = 99, Progress = 0.62, ActiveCategoryId = "ore",
            Categories = new()
            {
                Category("ore", "礦石", Rock("ore", "copper", "銅礦石", 0.3, 6, 4), Rock("ore", "iron", "鐵礦石", 0.24, 10, 8), Rock("ore", "coal", "煤", 0.33, 10, 9), BuildGearRock("fallen_star"), BuildGearRock("meteorite"), BuildGearRock("golden_star")),
                Category("gem", "寶石", Rock("gem", "topaz", "黃玉", 0.08, 29, 225), Rock("gem", "sapphire", "藍寶石", 0.07, 46, 335))
            }
        };
    }

    /// <summary>Animals, trap types and bonuses as in the game data. Null means trapless hunting.</summary>
    private readonly Dictionary<string, string?> _trap = new() { ["rabbit"] = "basic_snare", ["wild_chicken"] = null, ["wild_boar"] = "reinforced_snare" };

    private SkillListEntryDto BuildHunting()
    {
        string[] snares = ["basic_snare", "reinforced_snare", "fortified_snare"];
        string[] nets = ["basic_bird_net", "reinforced_bird_net"];
        static SupplyOptionDto Option(string id, string name, int quantity, int keep) => new()
        {
            Id = id, Name = name, IconUrl = "/api/icon/item_" + id, Quantity = quantity,
            Effects = [.. keep > 0 ? new[] { $"在狩獵中的陷阱留存機率+{keep}%" } : [], "每連續失敗一次誘捕：在狩獵中的誘捕成功機率+2%"]
        };
        var traps = new List<SupplyOptionDto>
        {
            Option("basic_snare", "基礎圈套陷阱", 30, 0), Option("reinforced_snare", "加固圈套陷阱", 0, 20), Option("fortified_snare", "強化圈套陷阱", 1250, 40),
            Option("basic_bird_net", "基礎大型捕鳥網", 8, 0), Option("reinforced_bird_net", "加固大型捕鳥網", 0, 20)
        };
        SkillRecipeDto Animal(string id, string name, int owned, string[] options, bool? trapless = null)
        {
            bool chosen = _trap.TryGetValue(id, out var trap);
            bool enabled = chosen && trap == null;
            string? problem = !chosen ? "未選擇陷阱" : !enabled && traps.First(t => t.Id == trap).Quantity < 1 ? "陷阱不足" : null;
            return new()
            {
                Id = id, CategoryId = "woods", Name = name, IconUrl = "/api/icon/rec_" + id, CanStart = problem == null, BlockedReason = problem,
                IsActive = _activeSkill == "hunting" && _activeRecipe == id,
                ItemInfo = new RecipeCountInfoDto { Owned = owned },
                Details = new() { SuccessChance = enabled ? 0.55 : 0.4, Xp = 40 + owned / 4, MaxXp = 120 + owned, IntervalSeconds = 4, MaxIntervalSeconds = 6, TrapSeconds = 10, MaxTrapSeconds = 15, XpPerSecond = 1.2 + owned / 100.0 },
                Trap = new HuntingTrapDto
                {
                    SelectedItemId = trap, OptionIds = [.. options],
                    Trapless = trapless is not bool unlocked ? null : new TraplessHuntingDto
                    {
                        IsEnabled = enabled, IsUnlocked = unlocked,
                        Effects = ["在狩獵中的誘捕成功機率+15%"], UnlockConditions = unlocked ? [] : ["狩獵等級達到 68", "力量等級達到 63"]
                    }
                }
            };
        }
        return new SkillListEntryDto
        {
            Id = "hunting", Name = "狩獵", Level = 46, LevelCap = 99, Progress = 0.61, IsActive = _activeSkill == "hunting", ActiveCategoryId = "woods", Traps = traps,
            Categories =
            [
                new SkillCategoryDto
                {
                    Id = "woods", Name = "林地",
                    Subcategories =
                    [
                        new SkillSubcategoryDto
                        {
                            Id = "default",
                            Recipes =
                            [
                                Animal("rabbit", "兔子", 214, snares), Animal("wild_chicken", "野雞", 96, snares, true),
                                Animal("wild_boar", "野豬", 12, snares, false), Animal("crow", "烏鴉", 0, nets),
                                LockedMask.Apply(new SkillRecipeDto { Id = "wolf", CategoryId = "woods", Name = "野狼", UnlockConditions = ["狩獵等級達到 76"] }, "鎖定", keepShape: false)
                            ]
                        }
                    ]
                }
            ]
        };
    }

    private SkillListEntryDto BuildWoodcutting()
    {
        SkillRecipeDto Tree(string id, string name, int level) => new()
        {
            Id = id, CategoryId = "trees", Name = name, IconUrl = "/api/icon/tree_" + id, CanStart = true,
            Details = new() { SellPrice = 25, SellIconUrl = "/api/icon/cur_gp", TreeHealth = 14, Xp = 24, IntervalSeconds = 1, XpPerSecond = XpRate.PerSecond(24, 1000 * XpRate.AverageTreeHits(14, 4, 0.02, 0.05, 0.1)) },
            ItemInfo = new RecipeCountInfoDto { Owned = 1240 }, UnlockConditions = new() { $"伐木等級{level}" }
        };
        return new SkillListEntryDto
        {
            Id = "woodcutting", Name = "伐木", Level = 26, LevelCap = 99, Progress = 0.48, ActiveCategoryId = "trees",
            Categories = new()
            {
                new SkillCategoryDto
                {
                    Id = "trees", Name = "樹木",
                    Subcategories = new()
                    {
                        new SkillSubcategoryDto
                        {
                            Id = "default",
                            Recipes = new()
                            {
                                Tree("willow", "柳樹", 25),
                                LockedMask.Apply(Tree("maple", "楓樹", 35), "鎖定", keepShape: true),
                                LockedMask.Apply(Tree("yew", "紫杉", 50), "???", keepShape: true)
                            }
                        }
                    }
                }
            }
        };
    }

    private SkillFoodDto AgilityFood()
    {
        FoodSlotDto Food(string id, string name, int heal) => new()
        {
            ItemId = id, Name = name, IconUrl = "/api/icon/" + id, Quantity = _bank["shrimp_cooked"].Qty, HealAmount = heal, AutoEatHealAmount = heal
        };
        var options = new List<FoodSlotDto> { Food("shrimp_cooked", "烤蝦", 60) };
        return new SkillFoodDto
        {
            Options = options,
            Selected = options.FirstOrDefault(f => f.ItemId == _agilityFood),
            AutoEatHp = _agilityFood == null ? 0 : PlayerMaxHp / 4
        };
    }

    private SkillListEntryDto BuildAgility()
    {
        static ItemAmountDto Item(string id, string name, long qty, double chance = 1) =>
            new() { Name = name, IconUrl = "/api/icon/item_" + id, Quantity = qty, Chance = chance };
        SkillRecipeDto Course(string id, string name, List<IngredientCostDto> cost)
        {
            string? selected = _agilityPath.GetValueOrDefault(id);
            bool active = _activeSkill == "agility" && _activeRecipe == id;
            return new SkillRecipeDto
            {
                Id = id,
                CategoryId = "town",
                Name = name,
                IconUrl = "/api/icon/rec_" + id,
                IsActive = active,
                CanStart = selected != null && cost.All(c => !c.Insufficient),
                BlockedReason = selected == null ? "先選路徑" : null,
                ItemInfo = new RecipeCountInfoDto { CraftableTimes = cost.Count == 0 ? null : (int)cost.Min(c => c.Available / c.Required), Ingredients = cost },
                Agility = new AgilityCourseDto
                {
                    SelectedPathId = selected,
                    RunningPathId = active ? _runningPath : null,
                    PlayerHp = 85,
                    Paths = new()
                    {
                        new() { Id = "steady", Name = "安穩路徑", SuccessChance = 0.774, Seconds = 24.6, Xp = 132, MaxDamage = 30 },
                        new() { Id = "daring", Name = "驚險路徑", SuccessChance = 0.38, Seconds = 17.25, Xp = 208, MaxDamage = 95 },
                        new() { Id = "easy", Name = "暖身路徑", SuccessChance = 1, Seconds = 31, Xp = 74.5, MaxDamage = 12 }
                    },
                    Techniques = selected == null ? new() : new()
                    {
                        new() { Name = "陷阱", IsTrap = true, Count = 1, LowestChance = 0.8 },
                        new() { Name = "平衡", IconUrl = "/api/icon/tech_balance", Level = 12, Count = 3, Difficulty = 14, LowestChance = 0.926 },
                        new() { Name = "攀爬", IconUrl = "/api/icon/tech_climb", Level = 18, Count = 2, Difficulty = 15, LowestChance = 1 }
                    },
                    Rewards = new() { Item("gp", "金幣", 1250) },
                    TimedRewards = selected == null ? new() : new() { new() { WithinSeconds = 30, Chance = 0.25, Items = new() { Item("mark", "靈巧徽記", 1) } } },
                    Finds = selected == null ? new() : new() { Item("feather", "羽毛", 5, 0.12), Item("gem", "失落的寶石", 1, 0.004) }
                }
            };
        }

        return new SkillListEntryDto
        {
            Id = "agility",
            Name = "敏捷",
            Level = 24,
            LevelCap = 99,
            Progress = 0.4,
            IsActive = _activeSkill == "agility",
            ActiveCategoryId = "town",
            Food = AgilityFood(),
            Gear = BuildGear(),
            Categories = new()
            {
                new SkillCategoryDto
                {
                    Id = "town",
                    Name = "城鎮",
                    Subcategories = new()
                    {
                        new SkillSubcategoryDto
                        {
                            Id = "default",
                            Recipes = new()
                            {
                                Course("rooftops", "屋頂跑道", new() { new() { Id = "gp", Name = "金幣", IconUrl = "/api/icon/item_gp", Required = 200, Available = 58400, IsCurrency = true } }),
                                Course("harbour", "港口跑道", new()),
                                new SkillRecipeDto { Id = "locked_course", CategoryId = "town", Name = "懸崖跑道", IsLocked = true, UnlockConditions = new() { "敏捷等級達到 40" } }
                            }
                        }
                    }
                }
            }
        };
    }

    // Same shape as the game: 4 major nodes, and 16 minor nodes in 4 runs of the same bonus.
    private readonly HashSet<string> _unlockedNodes = new();

    public ConstellationNodesDto GetConstellationNodes(string constellationId)
    {
        if (constellationId == "locked_constellation") return new ConstellationNodesDto();
        var minor = new List<AstrologyNodeDto>();
        foreach (var (letter, effect, skill, unlocked) in new[] { ("A", "伐木技能經驗 +2%", "伐木", 2), ("B", "農耕技能經驗 +2%", "農耕", 1), ("C", "伐木間隔 -1%", "伐木", 1), ("D", "農耕收成數量 +3%", "農耕", 1) })
            for (int i = 0; i < 4; i++)
                minor.Add(new AstrologyNodeDto
                {
                    Id = letter + (i + 1), Name = letter + (i + 1), Effects = new() { effect },
                    IsUnlocked = i < unlocked || _unlockedNodes.Contains(letter + (i + 1)),
                    CanUnlock = letter == "B" && i == 1 && _unlockedNodes.Count == 0,
                    UnlockConditions = i < unlocked || (letter == "B" && i == 1) ? new() : new() { $"{skill}等級達到 {new[] { 1, 20, 50, 80 }[i]}" }
                });
        return new ConstellationNodesDto
        {
            PerMinorNodeEffects = new() { "知識獲得量 +2%" },
            MinorNodes = minor,
            MajorNodes = new()
            {
                new AstrologyNodeDto { Name = "主要加成1", Effects = new() { "砍伐樹木時觸發繁茂的機率 +8%" }, Description = "繁茂使命中與完整砍伐的數量 +1，每次完整砍伐消耗一層。", IsUnlocked = true },
                new AstrologyNodeDto { Name = "主要加成2", Effects = new() { "擊中弱點的機率 +4%" }, Description = "擊中弱點會造成（0.1 × 樹木生命上限 + 3）點傷害" },
                new AstrologyNodeDto { Name = "主要加成3", Effects = new() { "花朵生長期間的加成 +50%" } },
                new AstrologyNodeDto { Name = "主要加成4", Effects = new() { "農耕間隔 -8%", "岩石破碎機率 +0.4% (每級力量)" } }
            }
        };
    }

    private SkillListEntryDto BuildAstrology()
    {
        static ItemAmountDto Skill(string id, string name) => new() { Name = name, IconUrl = "/api/icon/entity_" + id };
        SkillRecipeDto Constellation(string id, string name, ConstellationDto info) => new()
        {
            Id = id,
            CategoryId = "sky",
            Name = name,
            IconUrl = "/api/icon/rec_" + id,
            IsActive = _activeSkill == "astrology" && _activeRecipe == id,
            CanStart = true,
            IntervalSeconds = 3,
            Constellation = info
        };

        return new SkillListEntryDto
        {
            Id = "astrology",
            Name = "占星術",
            Level = 19,
            LevelCap = 99,
            Progress = 0.7,
            IsActive = _activeSkill == "astrology",
            ActiveCategoryId = "sky",
            AstrologyBonus = new AstrologyBonusDto
            {
                Id = "meteor",
                Name = "流星雨",
                IconUrl = "/api/icon/astro_meteor",
                Effects = new() { "+10% 技能經驗", "-5% 動作間隔" },
                ChargesLeft = 50,
                IsActivated = _bonusActivated
            },
            Categories = new()
            {
                new SkillCategoryDto
                {
                    Id = "sky",
                    Name = "星座",
                    Subcategories = new()
                    {
                        new SkillSubcategoryDto
                        {
                            Id = "default",
                            Recipes = new()
                            {
                                Constellation("deedree", "迪德莉", new()
                                {
                                    Xp = 25, KnowledgePerStudy = 1.2, Knowledge = 1234, PreviousNodeKnowledge = 1000, NextNodeKnowledge = 1500,
                                    MinorNodes = new() { Unlocked = 5 + _unlockedNodes.Count, Total = 16, Available = 1 - _unlockedNodes.Count, CanUnlock = _unlockedNodes.Count == 0 },
                                    MajorNodes = new() { Unlocked = 1, Total = 4 },
                                    MinorNodesUntilMajor = 3 - _unlockedNodes.Count,
                                    Skills = new() { Skill("woodcutting", "伐木"), Skill("farming", "農耕") }
                                }),
                                Constellation("iridan", "伊里丹", new()
                                {
                                    Xp = 60, KnowledgePerStudy = 1, Knowledge = 25200, PreviousNodeKnowledge = 25000,
                                    MinorNodes = new() { Unlocked = 11, Total = 12, Available = 1 },
                                    MajorNodes = new() { Unlocked = 2, Total = 3 },
                                    MinorNodesUntilMajor = 1,
                                    Skills = new() { Skill("mining", "採礦") }
                                }),
                                new SkillRecipeDto { Id = "locked_constellation", CategoryId = "sky", Name = "阿美莉亞", IsLocked = true, UnlockConditions = new() { "占星術等級達到 30" } }
                            }
                        }
                    }
                }
            }
        };
    }

    public BankSnapshotDto GetBankSnapshot()
    {
        lock (_lock)
        {
            var items = _bank
                .Where(kv => kv.Value.Qty > 0)
                .Select(kv => new BankItemDto
                {
                    ItemId = kv.Key,
                    Name = kv.Value.Name,
                    IconUrl = "/api/icon/" + kv.Key,
                    Quantity = kv.Value.Qty,
                    UnitSellPrice = kv.Value.Price,
                    SellCurrencyName = "GP",
                    IsLocked = kv.Value.Locked,
                    CanSell = !kv.Value.Locked
                }).ToList();

            var index = RecipeClassifier.IndexFromMetadata(_classInputs, isChinese: true);
            var tabs = !ShowsGameOnly
                ? RecipeClassifier.BuildDynamicTabs(items, index, new Dictionary<string, string?>(), isChinese: true)
                : new List<BankTabGroupDto>
                {
                    new() { Id = "game_0", IconUrl = "/api/icon/ore_iron", Subgroups = { new BankSubgroupDto { Items = items.Take(4).ToList() } } },
                    new() { Id = "game_1", Name = "戰利品", IconUrl = "/api/icon/loot_wolf_fang", Subgroups = { new BankSubgroupDto { Items = items.Skip(4).ToList() } } }
                };

            return new BankSnapshotDto
            {
                Summary = new BankSummaryDto
                {
                    Gold = _gold,
                    SlayerCoins = _slayerCoins,
                    UsedSlots = items.Count,
                    MaxSlots = 60
                },
                Tabs = tabs,
                AllItems = items,
                Uses = BuildUses().Where(u => _bank[u.Key].Qty > 0).ToDictionary()
            };
        }
    }

    public ShopSnapshotDto GetShopSnapshot()
    {
        lock (_lock)
        {
            int boughtSlots = _shopBought.GetValueOrDefault("bank_slot", 0);
            return new ShopSnapshotDto
            {
                Gold = _gold,
                SlayerCoins = _slayerCoins,
                Categories = new()
                {
                    new ShopCategoryDto
                    {
                        Id = "general",
                        Name = "綜合商店",
                        Purchases = new()
                        {
                            new ShopPurchaseDto
                            {
                                Id = "bank_slot",
                                Name = "倉庫空間 +1",
                                Description = "永久增加 1 格倉庫容量",
                                BuyLimit = 100,
                                PurchasedCount = boughtSlots,
                                MaxAffordable = (int)Math.Min(100 - boughtSlots, _gold / 1000),
                                UnitCosts = new() { new IngredientCostDto { Id = "gp", Name = "GP", Required = 1000, Available = _gold, IsCurrency = true } }
                            },
                            new ShopPurchaseDto
                            {
                                Id = "auto_eat_t2",
                                Name = "自動進食 II",
                                Description = "提高自動進食效率",
                                IsUpgrade = true,
                                Effects = new() { "自動進食門檻 +10%" },
                                IsLocked = true,
                                UnlockConditions = new() { "已購買自動進食 I", "總等級達到 250" },
                                UnitCosts = new() { new IngredientCostDto { Id = "gp", Name = "GP", Required = 500000, Available = _gold, IsCurrency = true } }
                            },
                            new ShopPurchaseDto
                            {
                                Id = "auto_eat_t1",
                                Name = "自動進食 I",
                                IsUpgrade = true,
                                IsPurchased = true,
                                BuyLimit = 1,
                                PurchasedCount = 1,
                                Effects = new() { "自動進食門檻 +20%" },
                                UnitCosts = new() { new IngredientCostDto { Id = "gp", Name = "GP", Required = 100000, Available = _gold, IsCurrency = true } }
                            },
                            new ShopPurchaseDto
                            {
                                Id = "iron_axe",
                                Name = "鐵斧",
                                BuyLimit = 0,
                                MaxAffordable = 1,
                                Provides = new() { new ShopProvidedDto { Name = "鐵斧", Quantity = 1, Effects = new() { "伐木間隔 -5%" } } },
                                UnitCosts = new() { new IngredientCostDto { Id = "gp", Name = "GP", Required = 2000, Available = _gold, IsCurrency = true } }
                            }
                        }
                    }
                }
            };
        }
    }

    public QuestsSnapshotDto GetQuestsSnapshot()
    {
        lock (_lock)
        {
            return new QuestsSnapshotDto
            {
                Claimable = new()
                {
                    new QuestEntryDto { Id = "q_claim", Name = "採礦入門", Description = "挖掘 50 塊銅礦", State = _questStates["q_claim"], StepsDone = 3, StepCount = 3, RewardTexts = new() { "500 GP" } }
                },
                InProgress = new()
                {
                    new QuestEntryDto
                    {
                        Id = "q_prog",
                        Name = "鍛造補給",
                        Description = "交付鐵錠給鐵匠",
                        State = _questStates["q_prog"],
                        StepsDone = 2, StepCount = 3,
                        ActiveTasks = new()
                        {
                            new QuestTaskDto
                            {
                                Id = "t_deliver",
                                Description = "交付 5 個鐵錠",
                                HasDeliveryCosts = true,
                                CostsMet = _bank["bar_iron"].Qty >= 5,
                                DeliveryCosts = new() { new IngredientCostDto { Id = "bar_iron", Name = "鐵錠", Required = 5, Available = _bank["bar_iron"].Qty, Insufficient = _bank["bar_iron"].Qty < 5 } }
                            }
                        }
                    },
                    new QuestEntryDto
                    {
                        Id = "q_goals",
                        Name = "逃出地下城",
                        Description = "為囚犯找到一條逃離堡壘的路。",
                        State = "in_progress",
                        StepsDone = 0, StepCount = 2,
                        ActiveTasks = new()
                        {
                            new QuestTaskDto
                            {
                                Id = "t_kill",
                                Description = "金幣還不夠，對吧？",
                                Goals = new() { new QuestGoalDto { Text = "擊殺 20 / 20 哥布林", IsComplete = true }, new QuestGoalDto { Text = "擊殺 3 / 10 堡壘守衛" } },
                                ConditionGoalsConfirmed = true
                            },
                            new QuestTaskDto
                            {
                                Id = "t_level",
                                ConditionGoals = new() { new QuestGoalDto { Text = "伐木等級 20", IsComplete = true }, new QuestGoalDto { Text = "採礦等級 20", IsOr = true } }
                            },
                            new QuestTaskDto
                            {
                                Id = "t_gold",
                                ConditionGoalsConfirmed = true,
                                HasDeliveryCosts = true,
                                DeliveryCosts = new()
                                {
                                    new IngredientCostDto { Id = "gp", Name = "金幣", Required = 50000, Available = 1234567, IsCurrency = true },
                                    new IngredientCostDto { Id = "log_oak", Name = "橡樹原木", Required = 500, Available = 120, Insufficient = true }
                                }
                            },
                            new QuestTaskDto
                            {
                                Id = "t_given",
                                ConditionGoalsConfirmed = true,
                                IsComplete = true,
                                DeliveryCosts = new() { new IngredientCostDto { Id = "bar_iron", Name = "鐵錠", Required = 5, Available = 0, Insufficient = true } }
                            }
                        }
                    }
                },
                Available = new()
                {
                    new QuestEntryDto { Id = "q_avail", Name = "探索霜林", Description = "前往霜雪森林", State = _questStates["q_avail"], StepsDone = 0, StepCount = 2 }
                },
                Locked = new()
                {
                    new QuestEntryDto { Id = "q_lock", Name = "鎖定", State = _questStates["q_lock"], UnlockConditions = new() { "完成任務：探索霜林" } }
                },
                Completed = new()
                {
                    new QuestEntryDto { Id = "q_done", Name = "初入梅爾沃", Description = "完成教學", State = _questStates["q_done"], StepsDone = 3, StepCount = 3 }
                }
            };
        }
    }

    public CompletionSnapshotDto GetCompletionSnapshot()
    {
        return new CompletionSnapshotDto
        {
            TotalPercent = 42.5,
            Categories = new()
            {
                new CompletionCategoryDto { Id = "skills", Name = "技能", Current = 380, Maximum = 990, Percent = 38.4, HasDetails = false },
                new CompletionCategoryDto { Id = "items", Name = "物品", Current = 120, Maximum = 400, Percent = 30.0, HasDetails = false },
                new CompletionCategoryDto
                {
                    Id = "monsters",
                    Name = "怪物",
                    Current = 1,
                    Maximum = 2,
                    Percent = 50.0,
                    HasDetails = true,
                    Entries = new()
                    {
                        new CompletionEntryDto { Id = "ice_golem", Name = "???", IconUrl = "/api/icon/ice_golem", IsComplete = false, IsUnknown = true, ValueText = "0 次", Percent = 0 },
                        new CompletionEntryDto { Id = "frost_wolf", Name = "霜狼", IsComplete = true, ValueText = "42 次", Percent = 100 }
                    }
                },
                new CompletionCategoryDto
                {
                    Id = "pets",
                    Name = "寵物",
                    Current = 1,
                    Maximum = 2,
                    Percent = 50.0,
                    HasDetails = true,
                    Entries = new()
                    {
                        new CompletionEntryDto { Id = "pet_unknown", Name = "?", IsComplete = false, IsUnknown = true, ValueText = "未取得", Percent = 0 },
                        new CompletionEntryDto { Id = "pet_rock", Name = "小石靈", IsComplete = true, ValueText = "已取得", Percent = 100 }
                    }
                },
                new CompletionCategoryDto { Id = "quests", Name = "任務", Current = 1, Maximum = 5, Percent = 20.0, HasDetails = false },
                new CompletionCategoryDto { Id = "mastery", Name = "專精", Current = 15, Maximum = 100, Percent = 15.0, HasDetails = false }
            }
        };
    }

    private string? _agilityFood;
    private readonly Dictionary<string, string> _worn = new() { ["boots"] = "boots_iron" };
    private static readonly (string Id, string Slot, string Name, string Effect, int Stack, bool Usable)[] Tools =
    [
        ("boots_iron", "boots", "鐵釘跑鞋", "Agility 速度 +5%", 0, true),
        ("boots_steel", "boots", "鋼釘跑鞋", "Agility 速度 +8%", 0, true),
        ("boots_rune", "boots", "符文跑鞋", "Agility 速度 +15%", 0, false),
        ("chalk", "supply", "防滑粉", "成功率 +3%", 240, true)
    ];
    private static readonly (string Id, string Name)[] ToolSlots = [("boots", "跑鞋"), ("supply", "耗材"), ("charm", "護符")];

    private List<SkillGearSlotDto> BuildGear()
    {
        var list = ToolSlots.Select(s =>
        {
            var worn = Tools.FirstOrDefault(t => t.Id == _worn.GetValueOrDefault(s.Id));
            return new SkillGearSlotDto { Name = worn.Name ?? s.Name, IconUrl = "/api/icon/" + (worn.Id ?? "toolslot_" + s.Id), IsEquipped = worn.Id != null, StackQuantity = worn.Stack > 0 ? worn.Stack : null };
        }).ToList();
        list.Add(new SkillGearSlotDto { Name = "鎖定", IsLocked = true });
        return list;
    }

    public SkillGearDetailDto GetSkillGear(string skillId)
    {
        static GearCandidateDto Candidate((string Id, string Slot, string Name, string Effect, int Stack, bool Usable) t, bool worn) => new()
        {
            ItemId = t.Id, Name = t.Name, IconUrl = "/api/icon/" + t.Id, Quantity = Math.Max(1, t.Stack), IsStack = t.Stack > 0,
            IsEquipped = worn, RequirementsMet = t.Usable, Effects = new() { t.Effect },
            Requirements = t.Usable ? new() : new() { new RequirementLineDto { Text = "Agility 等級達到 80" } }
        };
        lock (_lock)
        {
            var dto = new SkillGearDetailDto();
            foreach (var (id, name) in ToolSlots)
            {
                var wornId = _worn.GetValueOrDefault(id);
                dto.Slots.Add(new GearSlotDetailDto
                {
                    SlotId = id,
                    SlotName = name,
                    Equipped = wornId == null ? null : Candidate(Tools.First(t => t.Id == wornId), true),
                    Candidates = Tools.Where(t => t.Slot == id && t.Id != wornId).Select(t => Candidate(t, false)).ToList()
                });
            }
            dto.Slots.Add(new GearSlotDetailDto { SlotId = "extra", SlotName = "鎖定", IsLocked = true, UnlockConditions = new() { "Agility 等級達到 60" } });
            return dto;
        }
    }

    public GearSlotDetailDto GetGearSlotDetail(string slotId)
    {
        if (slotId == "ammo")
            return new GearSlotDetailDto
            {
                SlotId = slotId,
                SlotName = "彈藥",
                Equipped = new GearCandidateDto { ItemId = "stone_arrow", Name = "石箭矢", IconUrl = "/api/icon/stone_arrow", Quantity = 1840, IsStack = true, IsEquipped = true },
                Candidates = new() { new GearCandidateDto { ItemId = "iron_arrow", Name = "鐵箭矢", IconUrl = "/api/icon/iron_arrow", Quantity = 1250000, IsStack = true } }
            };
        return new GearSlotDetailDto
        {
            SlotId = slotId,
            SlotName = slotId == "weapon" ? "主手" : "身體",
            Equipped = slotId == "weapon"
                ? new GearCandidateDto
                {
                    ItemId = "sword_bronze",
                    Name = "青銅長劍",
                    Quantity = 1,
                    IsEquipped = true,
                    Stats = new()
                    {
                        new StatComparisonDto { Label = "近戰攻擊", Value = "18" },
                        new StatComparisonDto { Label = "近戰力量", Value = "14" }
                    }
                }
                : null,
            Candidates = new()
            {
                new GearCandidateDto
                {
                    ItemId = "sword_iron",
                    Name = "鐵製長劍",
                    Quantity = 1,
                    RequirementsMet = true,
                    Requirements = new() { new RequirementLineDto { Text = "攻擊等級 10", IsMet = true } },
                    Stats = new()
                    {
                        new StatComparisonDto { Label = "近戰攻擊", Value = "28", Delta = 10, DeltaText = "+10" },
                        new StatComparisonDto { Label = "近戰力量", Value = "22", Delta = 8, DeltaText = "+8" }
                    }
                },
                new GearCandidateDto
                {
                    ItemId = "sword_dragon",
                    Name = "龍焰長劍",
                    Quantity = 1,
                    RequirementsMet = false,
                    Requirements = new() { new RequirementLineDto { Text = "攻擊等級 60", IsMet = false } },
                    Stats = new()
                    {
                        new StatComparisonDto { Label = "近戰攻擊", Value = "64", Delta = 46, DeltaText = "+46" },
                        new StatComparisonDto { Label = "防禦", Value = "-2", Delta = -2, DeltaText = "-2" }
                    }
                }
            }
        };
    }

    public List<string?> RepairRequests { get; } = new();

    private static RepairPlanDto? CriticalPlan() => RepairPlanner.Build(
        new[] { ("land_1", new RepairTargetDto { Name = "雞舍", LandName = "北側草地", Maintenance = 0.76 }) },
        new[]
        {
            new IngredientCostDto { Id = "bar_iron", Name = "鐵錠", IconUrl = "/api/icon/bar_iron", Required = 1, Available = 1200 },
            new IngredientCostDto { Id = "gp", Name = "金幣", IconUrl = "/api/icon/gp", Required = 1225, Available = 125400, IsCurrency = true }
        });

    public CommandResult ExecuteCommand(CommandRequest req)
    {
        lock (_lock)
        {
            switch (req.Action)
            {
                case "eat_mode":
                case "set_auto_eat":
                    _eatMode = (req.EatMode ?? "default").ToLowerInvariant();
                    _customEatPct = Math.Clamp(req.CustomPercent, 5, 95);
                    Config?.Update(c =>
                    {
                        c.AutoEatMode = _eatMode;
                        c.PausedAutoEatMode = "";
                        if (req.CustomPercent is >= 5 and <= 95) c.CustomAutoEatPercent = req.CustomPercent;
                    });
                    return CommandResult.Success($"自動進食已切換為 {_eatMode}");
                case "extra_level":
                    var changed = ExtraContent.SetLevel(Config!, req.Level, req.Flag, true);
                    _eatMode = Config!.Snapshot().AutoEatMode;
                    return changed;
                case "eat_once":
                    if (req.SkillId == "agility" && _agilityFood == null) return CommandResult.Fail("還沒選擇食物。");
                    _playerHp = Math.Min(PlayerMaxHp, _playerHp + 60);
                    return CommandResult.Success("已進食烤蝦 +60 HP");
                case "stop":
                    _activeSkill = "";
                    _activeRecipe = "";
                    return CommandResult.Success("已停止目前行動");
                case "select_stance":
                case "set_stance":
                    if (!string.IsNullOrEmpty(req.StanceId)) _selectedStance = req.StanceId;
                    Config?.Update(c => c.AutoStance = false);
                    return CommandResult.Success("已切換戰鬥姿態");
                case "food_auto_next":
                    Config?.Update(c => c.AutoNextFood = req.Flag);
                    return CommandResult.Success("ok");
                case "food_auto_stop":
                    Config?.Update(c => c.StopWithoutFood = req.Flag);
                    return CommandResult.Success("ok");
                case "stance_mode":
                    Config?.Update(c => c.AutoStance = req.StanceMode == "optimal");
                    if (req.StanceMode == "optimal") _selectedStance = "slash";
                    return CommandResult.Success("OK");
                case "toggle_buff":
                    if (!string.IsNullOrEmpty(req.BuffId) && _activePrayers.ContainsKey(req.BuffId))
                        _activePrayers[req.BuffId] = !_activePrayers[req.BuffId];
                    return CommandResult.Success("已更新增益效果");
                case "slayer_action":
                    if (req.BuffType == "toggle_auto")
                    {
                        _autoSlayer = !_autoSlayer;
                        return CommandResult.Success(_autoSlayer ? "已開啟自動屠殺" : "已關閉自動屠殺");
                    }
                    return CommandResult.Success($"已完成殺戮者操作：{req.BuffType}");
                case "toggle_auto_slayer":
                    _autoSlayer = !_autoSlayer;
                    return CommandResult.Success(_autoSlayer ? "已開啟自動屠殺" : "已關閉自動屠殺");
                case "start_skill":
                case "start_recipe":
                    if (req.RecipeId == "mythril_plate") return CommandResult.Fail("尚未解鎖");
                    if (req.SkillId == "agility")
                    {
                        _runningPath = _agilityPath.GetValueOrDefault(req.RecipeId ?? "");
                        if (_runningPath == null) return CommandResult.Fail("請先選擇路徑。");
                    }
                    _activeSkill = req.SkillId ?? "smithing";
                    _activeRecipe = req.RecipeId ?? _activeRecipe;
                    return CommandResult.Success("已開始製作");
                case "fishing_priority":
                    _priority[req.RecipeId ?? ""] = string.IsNullOrEmpty(req.ItemId) ? null : req.ItemId;
                    return CommandResult.Success("已更新優先魚類");
                case "fishing_bait":
                    _bait = string.IsNullOrEmpty(req.ItemId) ? null : req.ItemId;
                    return CommandResult.Success("已更新魚餌");
                case "hunting_trap":
                    _trap[req.RecipeId ?? ""] = string.IsNullOrEmpty(req.ItemId) ? null : req.ItemId;
                    return CommandResult.Success("已選擇陷阱");
                case "select_food":
                    if (req.SkillId == "agility") _agilityFood = req.ItemId;
                    return CommandResult.Success("已選擇食物");
                case "equip_required":
                    return EquipRequired(req.SkillId ?? "", string.IsNullOrEmpty(req.RecipeId) ? req.CategoryId ?? "" : req.RecipeId, req.PlanId);
                case "skill_equip":
                {
                    var tool = Tools.FirstOrDefault(t => t.Id == req.ItemId && t.Slot == req.SlotId);
                    if (tool.Id == null || !tool.Usable) return CommandResult.Fail("無法穿上");
                    _worn[req.SlotId!] = tool.Id;
                    return CommandResult.Success($"已穿上{tool.Name}");
                }
                case "skill_unequip":
                    if (_worn.GetValueOrDefault(req.SlotId ?? "") != req.ItemId) return CommandResult.Fail("已經不在裝備欄了");
                    _worn.Remove(req.SlotId!);
                    return CommandResult.Success("已卸下");
                case "agility_path":
                    _agilityPath[req.RecipeId ?? ""] = req.ItemId;
                    return CommandResult.Success("已選擇路徑");
                case "astrology_activate":
                    if (req.ItemId != "meteor") return CommandResult.Fail("這個加成已經不在了");
                    _bonusActivated = true;
                    return CommandResult.Success("已啟用加成");
                case "astrology_unlock":
                    if (req.RecipeId != "deedree" || req.ItemId != "B2") return CommandResult.Fail("尚未達成解鎖條件");
                    return _unlockedNodes.Add("B2") ? CommandResult.Success("已解鎖：B2") : CommandResult.Fail("節點已經解鎖");
                case "sell_item":
                    if (req.ItemId == null || !_bank.TryGetValue(req.ItemId, out var entry))
                        return CommandResult.Fail("找不到物品");
                    if (entry.Locked) return CommandResult.Fail("物品已鎖定");
                    int sellQty = Math.Clamp(req.Quantity, 1, entry.Qty);
                    long gained = sellQty * entry.Price;
                    _bank[req.ItemId] = (entry.Name, entry.Qty - sellQty, entry.Price, entry.Locked);
                    _gold += gained;
                    return CommandResult.Success($"售出 {entry.Name} x{sellQty}（+{gained:N0} GP）");
                case "open_item":
                    if (req.ItemId != "chest_farm" || req.Quantity <= 0) return CommandResult.Fail("無法開啟");
                    var chest = _bank["chest_farm"];
                    int wanted = Math.Min(req.Quantity, chest.Qty);
                    int chests = Math.Min(wanted, ChestRoom);
                    if (chests == 0) return CommandResult.Fail("倉庫空間不足，未開啟");
                    ChestRoom -= chests;
                    _bank["chest_farm"] = (chest.Name, chest.Qty - chests, chest.Price, chest.Locked);
                    return CommandResult.Success($"已開啟 {chest.Name} ×{chests}", new ItemOpenResultDto
                    {
                        Name = chest.Name, Opened = chests, Requested = wanted, IsBankFull = chests < wanted,
                        Found = new()
                        {
                            new() { Name = "化肥", IconUrl = "/api/icon/compost", Quantity = chests * 5L },
                            new() { Name = "農夫的幸運草帽", IconUrl = "/api/icon/hat_farmer", Quantity = 1, IsNew = true }
                        }
                    });
                case "bury_item":
                    if (req.ItemId != "bones" || req.Quantity <= 0) return CommandResult.Fail("無法埋葬");
                    var bones = _bank["bones"];
                    int buried = Math.Min(req.Quantity, bones.Qty);
                    _bank["bones"] = (bones.Name, bones.Qty - buried, bones.Price, bones.Locked);
                    return CommandResult.Success($"已埋葬 {bones.Name} ×{buried}（+{buried} 祈禱點數）");
                case "upgrade_item":
                    if (req.ItemId != "shard_dragon" || req.RecipeId != "up_sword") return CommandResult.Fail("尚未達成升級條件");
                    var shard = _bank["shard_dragon"];
                    if (req.Quantity <= 0 || shard.Qty < req.Quantity * 10) return CommandResult.Fail("材料不足，物品未使用");
                    _bank["shard_dragon"] = (shard.Name, shard.Qty - req.Quantity * 10, shard.Price, shard.Locked);
                    return CommandResult.Success($"已升級為 龍晶劍 ×{req.Quantity}");
                case "toggle_bank_lock":
                    if (req.ItemId == null || !_bank.TryGetValue(req.ItemId, out var lockEntry))
                        return CommandResult.Fail("找不到物品");
                    _bank[req.ItemId] = (lockEntry.Name, lockEntry.Qty, lockEntry.Price, !lockEntry.Locked);
                    return CommandResult.Success(lockEntry.Locked ? "已解除鎖定" : "已鎖定物品");
                case "buy_shop":
                    int qty = Math.Max(1, req.Quantity);
                    long cost = qty * 1000L;
                    if (_gold < cost) return CommandResult.Fail("金幣不足");
                    _gold -= cost;
                    _shopBought["bank_slot"] = _shopBought.GetValueOrDefault("bank_slot") + qty;
                    return CommandResult.Success($"已購買 倉庫欄位 ×{qty}");
                case "farm_harvest":
                case "harvest_plot":
                    if (!string.IsNullOrEmpty(req.PlotId)) _farmStates[req.PlotId] = "empty";
                    return CommandResult.Success("已收穫");
                case "ranch_repair_critical":
                    RepairRequests.Add(req.PlanId);
                    return req.PlanId == CriticalPlan()!.PlanId ? CommandResult.Success("已修理圍欄 ×1") : CommandResult.Fail("請重新確認");
                case "ranch_pet_all":
                    return CommandResult.Success("已撫摸動物 ×3");
                case "farm_water_all":
                    foreach (var k in _farmStates.Keys.Where(k => _farmStates[k] == "growing")) _wateredPlots.Add(k);
                    return CommandResult.Success("已澆水的田地 ×1");
                case "farm_harvest_all":
                    foreach (var k in _farmStates.Keys.Where(k => _farmStates[k] == "ready").ToList())
                        _farmStates[k] = "empty";
                    return CommandResult.Success("已全部收穫");
                case "farm_water":
                    return _wateredPlots.Add(req.PlotId ?? "") ? CommandResult.Success("已澆水") : CommandResult.Fail("目前不能澆水");
                case "farm_compost":
                    return req.CompostId == "compost" && _compostedPlots.Add(req.PlotId ?? "") ? CommandResult.Success("已施肥：堆肥") : CommandResult.Fail("這塊田地目前不能施肥");
                case "farm_plant":
                    if (!string.IsNullOrEmpty(req.PlotId)) _farmStates[req.PlotId] = "growing";
                    return CommandResult.Success("已播種");
                case "farm_buy":
                    if (!string.IsNullOrEmpty(req.PlotId)) _farmStates[req.PlotId] = "empty";
                    return CommandResult.Success("已購買田地");
                case "gains_window":
                    _gainsWindow = Math.Clamp(req.WindowMinutes, 1, 1440);
                    return CommandResult.Success("已更新統計區間");
                case "gains_reset":
                    return CommandResult.Success("已重設收益統計");
                default:
                    return CommandResult.Success($"OK: {req.Action}");
            }
        }
    }

    public (byte[] Bytes, string ContentType, string ETag)? GetIcon(string iconKey) =>
        (_placeholderSvg, "image/svg+xml", "\"mock-v1\"");

    private static AutoEatMode ParseMode(string mode) => mode switch
    {
        "optimal" => AutoEatMode.Optimal,
        "custom" => AutoEatMode.Custom,
        _ => AutoEatMode.Default
    };
}
