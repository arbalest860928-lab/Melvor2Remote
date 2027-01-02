using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Actions;
using GamesByMalcs.Melvor2.Components.ArtisanAction;
using GamesByMalcs.Melvor2.Components.CategorizedCraftingAction;
using GamesByMalcs.Melvor2.Components.Characters;
using GamesByMalcs.Melvor2.Components.CombatAreas;
using GamesByMalcs.Melvor2.Components.CombatFood;
using GamesByMalcs.Melvor2.Components.Completion;
using GamesByMalcs.Melvor2.Components.CraftingAction;
using GamesByMalcs.Melvor2.Components.Equipment;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Components.Inventories;
using GamesByMalcs.Melvor2.Components.ItemBurying;
using GamesByMalcs.Melvor2.Components.ItemEquipping;
using GamesByMalcs.Melvor2.Components.ItemSales;
using GamesByMalcs.Melvor2.Components.ItemUpgrading;
using GamesByMalcs.Melvor2.Components.Loadouts;
using GamesByMalcs.Melvor2.Components.MagicSpells;
using GamesByMalcs.Melvor2.Components.MasteryGuild;
using GamesByMalcs.Melvor2.Components.Pets;
using GamesByMalcs.Melvor2.Components.Prayers;
using GamesByMalcs.Melvor2.Components.Shop;
using GamesByMalcs.Melvor2.Components.SlayerTasks;
using GamesByMalcs.Melvor2.Components.Toolbelt;
using GamesByMalcs.Melvor2.Components.Toolbelt.Conditions;
using GamesByMalcs.Melvor2.Components.ToolbeltEquipping;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Core.InventoryWalletTransactions;
using GamesByMalcs.Melvor2.Data;
using GamesByMalcs.Melvor2.Data.Currencies;
using GamesByMalcs.Melvor2.Data.Items;
using GamesByMalcs.Melvor2.Data.Recipes;
using GamesByMalcs.Melvor2.Data.Rewards;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Agility;
using GamesByMalcs.Melvor2.Entities.Astrology;
using GamesByMalcs.Melvor2.Entities.Bank;
using GamesByMalcs.Melvor2.Entities.Combat;
using GamesByMalcs.Melvor2.Entities.CompletionLog;
using GamesByMalcs.Melvor2.Entities.Cooking;
using GamesByMalcs.Melvor2.Entities.Farming;
using GamesByMalcs.Melvor2.Entities.Ranching;
using GamesByMalcs.Melvor2.Entities.Firemaking;
using GamesByMalcs.Melvor2.Entities.Fishing;
using GamesByMalcs.Melvor2.Entities.Herblore;
using GamesByMalcs.Melvor2.Entities.Hunting;
using GamesByMalcs.Melvor2.Entities.Layout;
using GamesByMalcs.Melvor2.Entities.Mining;
using GamesByMalcs.Melvor2.Entities.Quests;
using GamesByMalcs.Melvor2.Entities.Shop;
using GamesByMalcs.Melvor2.Entities.Slayer;
using GamesByMalcs.Melvor2.Entities.Thieving;
using GamesByMalcs.Melvor2.Entities.Woodcutting;
using GamesByMalcs.Melvor2.GameMenus.Pages;
using GamesByMalcs.Melvor2.ItemCapabilities;
using GamesByMalcs.Melvor2.Modifiers;
using GamesByMalcs.Melvor2.ScalingFactors;
using GamesByMalcs.Melvor2.Settings;
using GamesByMalcs.Melvor2.Data.DropTables;
using GamesByMalcs.Melvor2.Random;
using Godot;
using Melvor2Remote.Core;

namespace Melvor2Remote.GameBridge;

/// <summary>
/// Live implementation of IGameBridge interacting directly with GamesByMalcs.Melvor2.dll (v0.11.9).
/// Discovers entities by component type so it stays resilient across game updates.
/// All game access runs on the Godot main thread via MainThreadDispatcher.
/// </summary>
public sealed class MelvorGameBridge : IGameBridge
{
    private readonly MainThreadDispatcher _dispatcher;
    private readonly RemoteConfig _config;
    private readonly Func<Game?> _getGame;
    private readonly Func<bool> _isComputingOffline;
    private readonly Action<string> _log;

    private readonly GainsTracker _gains = new();
    private readonly AutoEatController _autoEat = new();
    private readonly StanceController _stances = new();
    private readonly MonsterAdvisor _monsters;
    private string _lastStanceError = "";
    private string _lastFoodGuardError = "";
    private readonly Dictionary<ActionComponent, FoodComponent> _foodOwners = new();
    private (FoodComponent?, FoodItem?, int Hp, object? Enemy) _lastOfflineFoodCheck;
    private FoodItem? _anyFood;
    private (string Name, string Tab)? _stoppedWithoutFood; // What was stopped, until something else is started.
    private string _lastDetailsError = "";
    private string _lastAdviceError = "";
    private string? _lastAdvice;
    private readonly IconCache _icons;
    private readonly CombatDetailsReader _combatDetails;
    private readonly DiscordAlertNotifier _discord;
    private readonly UpdateChecker? _updates;

    private Game? _boundGame;
    private BankEntity? _bank;
    private CombatEntity? _combat;
    private FarmingEntity? _farming;
    private RanchingEntity? _ranching;
    private ShopEntity? _shop;
    private QuestsEntity? _quests;
    private CompletionLogEntity? _completion;
    private SlayerEntity? _slayer;
    private readonly List<GameEntity> _skillEntities = new();
    private readonly Dictionary<string, PageNavigationOption> _skillNavOptions = new(StringComparer.Ordinal);

    private Dictionary<string, List<ItemClassification>>? _itemClassIndex;
    private string _cachedIndexLocale = "";
    private int _mainThreadId;
    private (int Hp, int MaxHit, double CritChance, double CritMult) _lastOfflineCheck = (-1, 0, 0, 0);
    private string _lastAutoEatError = "";
    private ulong _lastAutoEatTickMs;
    private ulong _lastDiscordCheckMs;
    private int _lastKnownEnemyMaxHit;
    private double _lastKnownEnemyCritChance;
    private double _lastKnownEnemyCritMultiplier = 1.0;

    public MelvorGameBridge(
        MainThreadDispatcher dispatcher,
        RemoteConfig config,
        Func<Game?> getGame,
        Func<bool> isComputingOffline,
        Action<string> log,
        DiscordAlertNotifier? discord = null,
        UpdateChecker? updates = null)
    {
        _dispatcher = dispatcher;
        _config = config;
        _getGame = getGame;
        _isComputingOffline = isComputingOffline;
        _log = log;
        _icons = new IconCache(log);
        _combatDetails = new CombatDetailsReader((key, icon) => _icons.Register(key, icon), ExtractModifierValues);
        _monsters = new MonsterAdvisor(log);
        _discord = discord ?? new DiscordAlertNotifier(config, log: log);
        _updates = updates;
    }

    /// <summary>True while a loaded save is in use.</summary>
    public bool IsGameOpen => _boundGame != null;

    public void OnMainThreadFrame()
    {
        _mainThreadId = System.Environment.CurrentManagedThreadId;
        _dispatcher.Drain();

        if (_isComputingOffline()) return;

        Game? game = _getGame();
        if (game is not { IsSaveLoaded: true })
        {
            if (_boundGame != null)
            {
                _autoEat.Restore(_boundGame);
                _discord.ResetState();
                _boundGame = null;
                ClearEntityCache();
            }
            return;
        }

        if (!ReferenceEquals(game, _boundGame))
        {
            if (_boundGame != null) _autoEat.Restore(_boundGame);
            _discord.ResetState();
            BindGame(game);
        }

        // Run auto-eat controller ~10 times per second while fighting.
        ulong nowMs = Time.GetTicksMsec();
        if (nowMs - _lastAutoEatTickMs >= 100)
        {
            _lastAutoEatTickMs = nowMs;
            TickAutoEat(game);
            TickStance(game);
        }
        _monsters.Tick();

        // Check alerts for Discord background push notifications every 3 seconds.
        if (nowMs - _lastDiscordCheckMs >= 3000)
        {
            _lastDiscordCheckMs = nowMs;
            EvaluateBackgroundAlerts(game);
        }
    }

    public void Shutdown()
    {
        if (_boundGame != null)
        {
            _autoEat.Restore(_boundGame);
            _boundGame = null;
        }
        ClearEntityCache();
    }

    private void ClearEntityCache()
    {
        _monsters.Reset();
        if (_bank != null)
        {
            try { _bank.Inventory.ItemQuantityChanged -= OnBankItemQuantityChanged; } catch { }
        }
        if (_combat != null)
        {
            try { _combat.Player.Health.Damaged -= OnPlayerDamaged; } catch { }
            try { _combat.Action.Ticked -= OnCombatTicked; } catch { }
        }
        foreach (var action in _foodOwners.Keys)
        {
            try { action.Ticked -= OnFoodOwnerTicked; } catch { }
        }
        _foodOwners.Clear();
        _lastOfflineFoodCheck = default;
        _anyFood = null;
        _stoppedWithoutFood = null;

        _bank = null;
        _combat = null;
        _farming = null;
        _ranching = null;
        _shop = null;
        _quests = null;
        _completion = null;
        _slayer = null;
        _skillEntities.Clear();
        _skillNavOptions.Clear();
        _itemClassIndex = null;
    }

    private void BindGame(Game game)
    {
        ClearEntityCache();
        _boundGame = game;
        _gains.Reset();

        try
        {
            var navOrder = new Dictionary<string, int>(StringComparer.Ordinal);
            if (game.Layout?.Sidebar?.Options != null)
            {
                int idx = 0;
                foreach (var opt in game.Layout.Sidebar.Options)
                {
                    if (opt.Entity == null) continue;
                    _skillNavOptions[opt.Entity.Id] = opt;
                    navOrder.TryAdd(opt.Entity.Id, idx++);
                }
            }

            foreach (var entity in game.Entities.GetAllObjects())
            {
                switch (entity)
                {
                    case BankEntity b: _bank = b; break;
                    case CombatEntity c: _combat = c; break;
                    case FarmingEntity f: _farming = f; break;
                    case RanchingEntity r: _ranching = r; break;
                    case ShopEntity s: _shop = s; break;
                    case QuestsEntity q: _quests = q; break;
                    case CompletionLogEntity cl: _completion = cl; break;
                    case SlayerEntity sl: _slayer = sl; break;
                }

                if (HasActiveSkillAction(entity) || entity is FarmingEntity or RanchingEntity)
                    _skillEntities.Add(entity);

                // Only what can hurt the player has food of its own: combat, Agility and Thieving.
                if (entity.Components.Values.OfType<FoodComponent>().FirstOrDefault() is { } food
                    && entity.Components.Values.OfType<ActionComponent>().FirstOrDefault() is { } foodAction)
                    _foodOwners[foodAction] = food;
            }

            if (navOrder.Count > 0)
            {
                _skillEntities.Sort((a, b) =>
                {
                    int oa = navOrder.TryGetValue(a.Id, out int va) ? va : int.MaxValue;
                    int ob = navOrder.TryGetValue(b.Id, out int vb) ? vb : int.MaxValue;
                    return oa.CompareTo(ob);
                });
            }

            if (_bank != null)
                _bank.Inventory.ItemQuantityChanged += OnBankItemQuantityChanged;
            if (_combat != null)
            {
                _combat.Player.Health.Damaged += OnPlayerDamaged;
                _combat.Action.Ticked += OnCombatTicked;
            }
            foreach (var action in _foodOwners.Keys) action.Ticked += OnFoodOwnerTicked;
        }
        catch (Exception ex)
        {
            _log($"Error binding game entities: {ex.Message}");
        }
    }

    private void OnPlayerDamaged(object? sender, HealthDamagedEventArgs e)
    {
        // Must also run while the game catches up on offline time (PC sleep, requested offline hours).
        // The vanilla threshold is still lowered to 5% then, so skipping here would leave the player unfed.
        // Raised synchronously by whichever thread is ticking the game, so touching game state is safe.
        if (_boundGame == null) return;
        TickAutoEat(_boundGame);
    }

    /// <summary>
    /// Offline catch-up ticks the game on a background thread while frames do nothing. This replaces the 10 Hz
    /// frame check there, so a stronger enemy is accounted for before its first hit.
    /// </summary>
    private void OnCombatTicked(object? sender, ActionTickedEventArgs e)
    {
        if (System.Environment.CurrentManagedThreadId == _mainThreadId) return;
        if (_boundGame == null || _combat == null) return;

        // Hours of ticks are replayed at once: do the full evaluation only when an input changed.
        ReadEnemyDamageProfile(_combat, out int maxHit, out double critChance, out double critMult);
        var current = (_combat.Player.Health.Current, maxHit, critChance, critMult);
        if (current == _lastOfflineCheck) return;
        _lastOfflineCheck = current;
        TickAutoEat(_boundGame);
    }

    private void OnFoodOwnerTicked(object? sender, ActionTickedEventArgs e)
    {
        if (_combat == null || sender is not ActionComponent action || !_foodOwners.TryGetValue(action, out var food)) return;
        try
        {
            if (FoodGuard.HasFood(food)) return;
            if (!_config.Read(ExtraContent.ManagesFood)) return;

            // Hours of ticks are replayed at once after offline time: look again only when something changed.
            if (System.Environment.CurrentManagedThreadId != _mainThreadId)
            {
                var current = (food, food.SelectedFood, _combat.Player.Health.Current, (object?)_combat.Enemy.Enemy);
                if (current == _lastOfflineFoodCheck) return;
                _lastOfflineFoodCheck = current;
            }

            if (FoodGuard.Tick(food, action, _combat.Player.Health, () => EatingLineHp(food)) != FoodGuard.Outcome.Stopped) return;
            _stoppedWithoutFood = (action.Entity.DisplayName?.Text ?? "", food == _combat.Food ? "combat" : "skills");
            _log($"Stopped {action.Entity.Id}: no food left and health at the eating line.");
        }
        catch (Exception ex)
        {
            if (ex.Message == _lastFoodGuardError) return;
            _lastFoodGuardError = ex.Message;
            _log($"Food check skipped: {ex.Message}");
        }
    }

    /// <summary>The game's own eating line with the shop's upgrades, as a share of health. The game only works it out while food is chosen.</summary>
    private double GameEatingLine(FoodComponent food)
    {
        double line = food.BaseAutoEatThreshold;
        if (food.Stats != null) line = food.Stats.AutoEatThreshold.Value;
        else if (AnyFood() is { } any)
        {
            var stats = food.CreateStats(any);
            try { line = stats.AutoEatThreshold.Value; }
            finally { stats.Destroy(); }
        }
        return food == _combat?.Food ? _autoEat.GameThreshold(line) : line;
    }

    private FoodItem? AnyFood()
    {
        if (_anyFood != null || _boundGame == null) return _anyFood;
        foreach (var item in _boundGame.Data.GetDataRegistryOutput<Item>().GetAllObjects())
            if (item.Capabilities.TryGet<FoodCapability>(out var capability)) return _anyFood = new FoodItem(item, capability);
        return null;
    }

    /// <summary>The health at or below which this owner eats. The mod's eating strategies only apply to combat.</summary>
    private int EatingLineHp(FoodComponent food)
    {
        if (_combat == null) return 0;
        int maxHp = Math.Max(1, _combat.Player.Health.Max);
        double gameLine = GameEatingLine(food);
        if (food != _combat.Food) return (int)Math.Round(gameLine * maxHp);
        var cfg = _config.Snapshot();
        ReadEnemyDamageProfile(_combat, out int maxHit, out double critChance, out double critMult);
        return AutoEatPlanner.Compute(ParseEatMode(cfg.AutoEatMode), cfg.CustomAutoEatPercent, _combat.Player.Health.Current, maxHp,
            maxHit, critChance, critMult, 0, gameLine, 1.0, 1.0).TriggerHp;
    }

    /// <summary>Told until something is started again, as the player was probably away when it happened.</summary>
    private AlertDto? BuildFoodStopAlert(Game game, bool zh)
    {
        if (_stoppedWithoutFood is not { } stopped) return null;
        if (game.ActionManager.ActiveActions.Count > 0)
        {
            _stoppedWithoutFood = null;
            return null;
        }
        return new AlertDto
        {
            Id = "food_stop",
            Severity = "danger",
            Title = zh ? "食物耗盡，已自動停止" : "Out of food, stopped automatically",
            Detail = stopped.Name,
            ActionTab = stopped.Tab
        };
    }

    /// <summary>With another food to switch to, a small rest of this one needs no attention.</summary>
    private bool HasFoodToSwitchTo(FoodComponent food) =>
        _config.Read(ExtraContent.ManagesFood) && FoodGuard.FindNext(food) != null;

    private void OnBankItemQuantityChanged(object? sender, ItemQuantityChangedEventArgs e)
    {
        try
        {
            if (e.Item == null || e.QuantityChange == 0) return;
            string? iconUrl = _icons.Register("item_" + e.Item.Id, e.Item.Icon);
            _gains.RecordDelta(e.Item.Id, SafePlural(e.Item.DisplayName, 1), iconUrl, e.QuantityChange);
        }
        catch
        {
            // Event can fire during offline progress background thread: never throw or touch UI.
        }
    }

    private void TickAutoEat(Game game)
    {
        if (_combat == null) return;
        try
        {
            bool fighting = _combat.Action.IsStarted && _combat.Areas.CurrentArea != null;
            var cfg = _config.Snapshot();
            AutoEatMode mode = ParseEatMode(cfg.AutoEatMode);
            if (!fighting || mode == AutoEatMode.Default)
            {
                _autoEat.Restore(game);
                return;
            }

            ReadEnemyDamageProfile(_combat, out int maxHit, out double critChance, out double critMult);
            _lastKnownEnemyMaxHit = maxHit;
            _lastKnownEnemyCritChance = critChance;
            _lastKnownEnemyCritMultiplier = critMult;

            int foodHeal = 0;
            if (_combat.Food.SelectedFood != null)
            {
                var fs = _combat.Food.CreateStats(_combat.Food.SelectedFood);
                try { foodHeal = fs.Healing.Value; }
                finally { fs.Destroy(); }
            }

            _autoEat.Tick(
                game,
                _combat,
                mode,
                cfg.CustomAutoEatPercent,
                maxHit,
                critChance,
                critMult,
                foodHeal,
                fighting);
        }
        catch (Exception ex)
        {
            // May repeat every tick during offline catch-up: log each distinct error once.
            if (ex.Message == _lastAutoEatError) return;
            _lastAutoEatError = ex.Message;
            _log($"AutoEat tick skipped: {ex.Message}");
        }
    }

    /// <summary>
    /// Only on the main thread, so not while the game catches up on offline time: a stance change reaches the game's
    /// buttons, which must not be touched from the thread that runs the catch-up.
    /// </summary>
    private void TickStance(Game game)
    {
        if (_combat == null) return;
        try
        {
            if (ExtraContent.PicksStance(_config.Snapshot())) _stances.Tick(game, _combat);
            else _stances.Reset();
        }
        catch (Exception ex)
        {
            if (ex.Message == _lastStanceError) return;
            _lastStanceError = ex.Message;
            _log($"Automatic stance skipped: {ex.Message}");
        }
    }

    private void EvaluateBackgroundAlerts(Game game)
    {
        try
        {
            bool zh = IsChinese(GetLocale());
            var alerts = new List<AlertDto>();

            if (_combat != null && _combat.Action.IsStarted && _combat.Areas.CurrentArea != null)
            {
                var selFood = _combat.Food.SelectedFood;
                int foodQty = selFood?.Item != null ? GetItemQty(selFood.Item) : 0;
                if (selFood == null || foodQty <= 0)
                {
                    alerts.Add(new AlertDto { Id = "no_food", Severity = "danger", Title = zh ? "食物已耗盡" : "Out of food", Detail = zh ? "戰鬥中沒有可用食物" : "No food equipped during combat", ActionTab = "combat" });
                }
                else if (foodQty < 10 && !HasFoodToSwitchTo(_combat.Food))
                {
                    string fName = SafePlural(selFood.Item.DisplayName, foodQty);
                    alerts.Add(new AlertDto { Id = "low_food", Severity = "warn", Title = zh ? "食物數量偏低" : "Low food", Detail = $"{fName} ×{foodQty}", ActionTab = "combat" });
                }

                ReadEnemyDamageProfile(_combat, out int maxHit, out double critChance, out double critMult);
                bool canCrit = critChance > 0.0001 && critMult > 1.0001;
                int maxHitInclCrit = canCrit ? (int)Math.Ceiling(maxHit * critMult) : maxHit;
                int playerMaxHp = Math.Max(1, _combat.Player.Health.Max);
                if (maxHitInclCrit >= playerMaxHp)
                {
                    alerts.Add(new AlertDto { Id = "oneshot", Severity = "danger", Title = zh ? "單擊致死警告" : "One-shot risk", Detail = zh ? $"敵人最大傷害 {maxHitInclCrit} ≥ 最大血量 {playerMaxHp}" : $"Enemy hit {maxHitInclCrit} ≥ Max HP {playerMaxHp}", ActionTab = "combat" });
                }
            }

            var foodStop = BuildFoodStopAlert(game, zh);
            if (foodStop != null) alerts.Add(foodStop);

            // Being told why it stopped also says that it is idle, unless that kind of notification is off.
            if (game.ActionManager.ActiveActions.Count == 0 && (foodStop == null || !_config.Read(static c => c.DiscordNotifyCombat)))
            {
                alerts.Add(new AlertDto { Id = "idle", Severity = "warn", Title = zh ? "角色目前閒置" : "Character is idle", Detail = zh ? "前往技能或戰鬥開始活動" : "Start a skill or fight", ActionTab = "skills" });
            }

            var bank = BuildBankSummary();
            if (bank.MaxSlots > 0 && bank.UsedSlots >= bank.MaxSlots)
            {
                alerts.Add(new AlertDto { Id = "bank_full", Severity = "danger", Title = zh ? "倉庫已滿" : "Bank is full", Detail = $"{bank.UsedSlots}/{bank.MaxSlots}", ActionTab = "hub" });
            }

            var farm = BuildFarmingSummary();
            if (farm.ReadyCount > 0)
            {
                alerts.Add(new AlertDto { Id = "crops_ready", Severity = "info", Title = zh ? $"可收穫的田地 ×{farm.ReadyCount}" : $"{farm.ReadyCount} plots ready", Detail = zh ? "前往農耕收穫" : "Open Farming to harvest", ActionTab = "skills", ActionCommand = "farm_harvest_all" });
            }

            if (_updates?.Available is { } update) alerts.Add(UpdateChecker.ToAlert(update, zh));

            _discord.EvaluateAndEnqueue(
                string.IsNullOrWhiteSpace(game.CharacterName) ? "Melvor2" : game.CharacterName,
                alerts,
                _config.Snapshot(),
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }
        catch (Exception ex)
        {
            _log($"Discord alert check skipped: {ex.Message}");
        }
    }

    public RemoteSnapshot GetSnapshot(int gainsWindowMinutes)
    {
        return _dispatcher.Invoke(() =>
        {
            string locale = GetLocale();
            bool zh = IsChinese(locale);

            if (_isComputingOffline())
            {
                return new RemoteSnapshot
                {
                    HasActiveCharacter = false,
                    IsComputingOffline = true,
                    Locale = locale,
                    ServerTimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    Discord = DiscordAlertNotifier.BuildSettingsDto(_config.Snapshot())
                };
            }

            Game? game = _getGame();
            if (game is not { IsSaveLoaded: true } || !ReferenceEquals(game, _boundGame))
            {
                return new RemoteSnapshot
                {
                    HasActiveCharacter = false,
                    IsComputingOffline = false,
                    Locale = locale,
                    ServerTimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    Discord = DiscordAlertNotifier.BuildSettingsDto(_config.Snapshot())
                };
            }

            var snap = new RemoteSnapshot
            {
                HasActiveCharacter = true,
                IsComputingOffline = false,
                Locale = locale,
                CharacterName = game.CharacterName ?? "",
                ServerTimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                BankSummary = BuildBankSummary(),
                FarmingSummary = BuildFarmingSummary(),
                RanchingSummary = BuildRanchingSummary(),
                Gains = _gains.BuildSnapshot(gainsWindowMinutes),
                Discord = DiscordAlertNotifier.BuildSettingsDto(_config.Snapshot())
            };

            BuildActiveActivities(game, snap.ActiveActivities);
            snap.Combat = BuildCombatSnapshot(game, zh);
            if (BuildFoodStopAlert(game, zh) is { } foodStop) snap.Alerts.Add(foodStop);
            BuildAlerts(snap, zh);
            if (_config.Snapshot().ExtraContentLevel is not >= ExtraContent.Information) snap.Tracker = BuildTracker(game);
            return snap;
        }, label: "GetSnapshot");
    }

    public SkillsSnapshotDto GetSkillsSnapshot()
    {
        return _dispatcher.Invoke(() =>
        {
            var result = new SkillsSnapshotDto();
            Game? game = _getGame();
            if (game is not { IsSaveLoaded: true } || _isComputingOffline()) return result;
            bool zh = IsChinese(GetLocale());
            int? level = _config.Snapshot().ExtraContentLevel;
            bool rate = level is >= ExtraContent.Information, features = level is >= ExtraContent.Features;

            foreach (var entity in _skillEntities)
            {
                if (!IsSkillDisplayed(entity)) continue;
                var entry = entity is FarmingEntity or RanchingEntity ? BuildPassiveSkillEntry(entity) : BuildSkillListEntry(game, entity, zh, rate);
                if (entry == null) continue;
                if (!entry.IsLocked)
                {
                    if (rate) XpRate.MarkBest(entry);
                    if (features) AddRequiredGear(entity, entry);
                    entry.Food = BuildSkillFood(entity);
                    entry.Gear = BuildSkillGear(entity, zh);
                }
                result.Skills.Add(entry);
            }

            result.StatIcons = BuildStatIcons();
            result.Farming = BuildFarmingDetail(zh);
            result.Ranching = BuildRanchingDetail(zh);
            return result;
        }, label: "GetSkillsSnapshot");
    }

    private StatIconsDto? _statIcons;

    /// <summary>The scenes of the game's skill screens use these files. Loaded once, on the first request.</summary>
    private StatIconsDto BuildStatIcons() => _statIcons ??= new StatIconsDto
    {
        Xp = LoadStatIcon("stat_xp", "res://Assets/Icons/SkillIcon.png"),
        Steps = LoadStatIcon("stat_steps", "res://Assets/hammer.png"),
        Interval = LoadStatIcon("stat_interval", "res://Assets/Icons/TimeInterval_48.png"),
        Health = LoadStatIcon("stat_health", "res://Assets/Icons/Hitpoints.png"),
        BreakChance = LoadStatIcon("stat_break", "res://Assets/Icons/prospecting.png")
    };

    /// <summary>Null when a game update moved the file. The phone then shows the name of the number instead.</summary>
    private string? LoadStatIcon(string key, string path) =>
        Godot.ResourceLoader.Exists(path) ? _icons.Register(key, Godot.ResourceLoader.Load<Godot.Texture2D>(path)) : null;

    public BankSnapshotDto GetBankSnapshot()
    {
        return _dispatcher.Invoke(() =>
        {
            var result = new BankSnapshotDto { Summary = BuildBankSummary() };
            if (_bank == null || _isComputingOffline()) return result;
            string locale = GetLocale();
            bool zh = IsChinese(locale);
            string gpName = zh ? "金幣" : "GP";
            var owned = new List<BankItemDto>();
            foreach (var stack in _bank.Inventory.Stacks)
            {
                if (stack.Quantity <= 0 || stack.Item == null) continue;
                var stats = _bank.ItemSales.GetItemStats(stack.Item);
                long unitPrice = 0;
                try { unitPrice = stats.PricePerItem.Value; }
                finally { stats.Destroy(); }

                owned.Add(new BankItemDto
                {
                    ItemId = stack.Item.Id,
                    Name = SafePlural(stack.Item.DisplayName, stack.Quantity),
                    IconUrl = _icons.Register("item_" + stack.Item.Id, stack.Item.Icon),
                    Quantity = stack.Quantity,
                    UnitSellPrice = unitPrice,
                    SellCurrencyName = gpName,
                    IsLocked = stack.IsLocked,
                    CanSell = !stack.IsLocked && unitPrice > 0
                });
                if (BuildItemUse(stack.Item) is { } use) result.Uses[stack.Item.Id] = use;
            }

            result.AllItems = owned;
            // Sorting by skill is the mod's own. Without it, show the tabs the player made in the game.
            if (_config.Snapshot().ExtraContentLevel is not >= ExtraContent.Information)
            {
                result.Tabs = BuildGameBankTabs(owned);
                return result;
            }

            EnsureRecipeClassIndex(locale, zh);
            var tabIcons = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var s in _skillEntities)
                tabIcons[s.Id] = _icons.Register("entity_" + s.Id, s.Icon);
            if (_combat != null)
                tabIcons[RecipeClassifier.CombatTabId] = _icons.Register("entity_" + _combat.Id, _combat.Icon);

            result.Tabs = RecipeClassifier.BuildDynamicTabs(owned, _itemClassIndex!, tabIcons, zh);
            return result;
        }, label: "GetBankSnapshot");
    }

    /// <summary>The actions of the game's own bank panel. Wearing gear and choosing food have their own pages.</summary>
    private BankItemUseDto? BuildItemUse(Item item)
    {
        var use = new BankItemUseDto();
        if (item.Capabilities.TryGet<OpenableCapability>(out var openable) && openable != null)
        {
            use.Open = new ItemOpenDto
            {
                RequirementsMet = AreConditionsMet(openable.Requirements),
                Requirements = BuildRequirementLines(openable.Requirements),
                Drops = openable.AlwaysDrops.Select(d => BuildDrop(d.Item, d.Quantity, d.Quantity, 1))
                    .Concat(openable.DropTable.Items.Select(d => BuildDrop(d.Item, d.MinQuantity, d.MaxQuantity, openable.DropTable.GetItemChance(d)))
                        .OrderByDescending(d => d.Chance)).ToList()
            };
        }
        if (item.Capabilities.TryGet<BuryCapability>(out var bury) && bury != null)
        {
            var stats = _bank!.ItemBurying.GetItemStats(item);
            try
            {
                use.Bury = new ItemBuryDto { CurrencyName = bury.CurrencyGain.Currency.DisplayName?.Text ?? "", PerItem = stats.RewardPerBury.Value };
            }
            finally { stats.Destroy(); }
        }
        foreach (var upgrade in _bank!.ItemUpgrading.GetUpgradesForItem(item))
        {
            // The game hides these until then.
            if (!AreConditionsMet(upgrade.DisplayRequirements)) continue;
            use.Upgrades.Add(new ItemUpgradeDto
            {
                Id = upgrade.Id,
                Name = SafePlural(upgrade.UpgradedItem.DisplayName, upgrade.QuantityPerUpgrade),
                IconUrl = _icons.Register("item_" + upgrade.UpgradedItem.Id, upgrade.UpgradedItem.Icon),
                QuantityPerUpgrade = upgrade.QuantityPerUpgrade,
                MaxTimes = MaxUpgradeTimes(upgrade),
                RequirementsMet = AreConditionsMet(upgrade.Requirements),
                Requirements = BuildRequirementLines(upgrade.Requirements),
                Costs = ExtractCosts(upgrade.Costs)
            });
        }
        return use.Open == null && use.Bury == null && use.Upgrades.Count == 0 ? null : use;
    }

    private ItemDropDto BuildDrop(Item item, int min, int max, double chance) => new()
    {
        Name = SafePlural(item.DisplayName, 1),
        IconUrl = _icons.Register("item_" + item.Id, item.Icon),
        MinQuantity = min,
        MaxQuantity = max,
        Chance = chance
    };

    /// <summary>The tables of the game's own rewards window. It hides nothing once the target is unlocked.</summary>
    private List<LootTableDto> BuildThievingLoot(ActiveThievingRecipe active)
    {
        var (recipe, stats) = (active.Recipe, active.Stats);
        double fortune = stats.Fortune.Value;
        var loot = new List<LootTableDto>();
        var money = stats.CurrencyReward.Value;
        if (money.MaxQuantity > 0)
        {
            loot.Add(new LootTableDto
            {
                Kind = LootTableDto.Currency,
                Chance = stats.CurrencyLootChance.Value,
                Drops =
                [
                    new ItemDropDto
                    {
                        Name = money.Currency.DisplayName?.Text ?? "",
                        IconUrl = _icons.Register("cur_" + money.Currency.Id, money.Currency.Icon),
                        MinQuantity = money.MinQuantity,
                        MaxQuantity = money.MaxQuantity,
                        Chance = 1
                    }
                ]
            });
        }
        AddItems(LootTableDto.Common, stats.CommonLootChance.Value, recipe.CommonDropTable);
        AddItems(LootTableDto.Rare, stats.RareLootChance.Value, recipe.RareDropTable);
        AddItems(LootTableDto.Completion, 1, recipe.CompletionDropTable);
        return loot;

        void AddItems(string kind, double chance, IReadOnlyWeightedTable<WeightedItemDrop> table)
        {
            var drops = table.GetItemsSortedByWeight().Select(d => BuildDrop(d.Item,
                LootTableDto.WithFortune(d.MinQuantity, fortune), LootTableDto.WithFortune(d.MaxQuantity, fortune), table.GetItemChance(d))).ToList();
            if (drops.Count > 0) loot.Add(new LootTableDto { Kind = kind, Chance = chance, Drops = drops });
        }
    }

    /// <summary>How often the materials last. The game multiplies in 32 bits, so its own MaxUpgradeable is a limit too.</summary>
    private int MaxUpgradeTimes(ItemUpgrade upgrade)
    {
        long times = Math.Min(upgrade.MaxUpgradeable, int.MaxValue / Math.Max(1, upgrade.QuantityPerUpgrade));
        foreach (var cost in upgrade.Costs.Items)
            if (cost.Quantity > 0) times = Math.Min(times, _bank!.Inventory.GetQuantity(cost.Item) / cost.Quantity);
        foreach (var cost in upgrade.Costs.Currencies)
            if (cost.Quantity > 0) times = Math.Min(times, _bank!.Wallet.GetQuantity(cost.Currency) / cost.Quantity);
        return (int)Math.Max(0, times);
    }

    private List<BankTabGroupDto> BuildGameBankTabs(List<BankItemDto> owned)
    {
        var byId = new Dictionary<string, BankItemDto>(StringComparer.Ordinal);
        foreach (var item in owned) byId.TryAdd(item.ItemId, item);
        var tabs = new List<BankTabGroupDto>();
        foreach (var tab in _bank!.Inventory.InventoryTabs)
        {
            var items = tab.Stacks.Select(s => byId.GetValueOrDefault(s.Item.Id)).OfType<BankItemDto>().ToList();
            if (items.Count == 0) continue;
            tabs.Add(new BankTabGroupDto
            {
                Id = "game_" + tabs.Count,
                Name = tab.Label ?? "",
                IconUrl = tab.DisplayIconItem is { } icon ? _icons.Register("item_" + icon.Id, icon.Icon) : null,
                Subgroups = { new BankSubgroupDto { Items = items } }
            });
        }
        return tabs;
    }

    public ShopSnapshotDto GetShopSnapshot()
    {
        return _dispatcher.Invoke(() =>
        {
            var result = new ShopSnapshotDto();
            if (_shop == null || _bank == null || _isComputingOffline()) return result;
            result.Gold = GetCurrencyQuantity("GoldPieces");
            result.SlayerCoins = GetCurrencyQuantity("SlayerCoins");

            var shop = _shop.Shop;
            string locale = GetLocale();
            if (_shopEffectsLocale != locale)
            {
                _shopEffects.Clear();
                _shopEffectsLocale = locale;
            }
            var orderedCats = shop.GetOrderedCategories(ShopCategoryOrder.Default);
            foreach (var cat in orderedCats)
            {
                bool catDisplayed = AreConditionsMet(cat.DisplayRequirements);
                if (!catDisplayed) continue;
                bool catUnlocked = AreConditionsMet(cat.Requirements);

                var catDto = new ShopCategoryDto
                {
                    Id = cat.Id,
                    Name = catUnlocked ? cat.DisplayName?.Text ?? cat.LocalId : LockedMask.Name(IsChinese(GetLocale())),
                    IconUrl = catUnlocked ? _icons.Register("shopcat_" + cat.Id, cat.Icon) : null,
                    IsLocked = !catUnlocked,
                    UnlockConditions = catUnlocked ? new() : ExtractConditions(cat.Requirements)
                };

                // The game does not let the player open a locked category.
                if (catUnlocked && shop.PurchasesByCategory.TryGetValue(cat, out var purchases))
                {
                    foreach (var p in purchases)
                    {
                        if (!AreConditionsMet(p.DisplayRequirements)) continue;
                        bool pUnlocked = AreConditionsMet(p.Requirements);
                        int bought = shop.GetUpgradesPurchased(p);
                        bool isPurchased = shop.IsPurchased(p);
                        var unitCosts = ExtractCosts(p.Costs);
                        int maxAff = pUnlocked && !isPurchased ? GetMaxPurchasable(shop, p, unitCosts) : 0;

                        var pDto = new ShopPurchaseDto
                        {
                            Id = p.Id,
                            Name = p.DisplayName?.Text ?? p.LocalId,
                            Description = StripBbCode(p.Description?.Text ?? ""),
                            IconUrl = RegisterShopIcon(shop, p),
                            IsUpgrade = p.IsUpgrade,
                            IsPurchased = isPurchased,
                            BuyLimit = p.DefaultBuyLimit,
                            PurchasedCount = bought,
                            MaxAffordable = Math.Max(0, maxAff),
                            IsLocked = !pUnlocked,
                            UnlockConditions = pUnlocked ? new() : ExtractConditions(p.Requirements),
                            Effects = ShopEffects(p.Id, () => ExtractModifierValues(p.Provides.Bonuses)),
                            Provides = BuildShopProvides(p.Provides, IsChinese(locale)),
                            UnitCosts = unitCosts
                        };
                        catDto.Purchases.Add(pDto);
                    }
                }

                if (catDto.Purchases.Count > 0 || catDto.IsLocked)
                    result.Categories.Add(catDto);
            }

            return result;
        }, label: "GetShopSnapshot");
    }

    // The wording of a purchase's effects never changes while playing, and the shop holds hundreds of them. It is
    // written once per language instead of on every refresh, because this runs on the game's main thread.
    private readonly Dictionary<string, List<string>> _shopEffects = new(StringComparer.Ordinal);
    private string? _shopEffectsLocale;

    private List<string> ShopEffects(string key, Func<List<string>> read)
    {
        if (!_shopEffects.TryGetValue(key, out var effects)) _shopEffects[key] = effects = read();
        return effects;
    }

    private List<ShopProvidedDto> BuildShopProvides(ShopPurchaseProvides provides, bool zh)
    {
        var list = new List<ShopProvidedDto>();
        foreach (var given in provides.Items)
        {
            if (given.Item is not { } item) continue;
            list.Add(new ShopProvidedDto
            {
                Name = SafePlural(item.DisplayName, given.Quantity),
                IconUrl = _icons.Register("item_" + item.Id, item.Icon),
                Quantity = given.Quantity,
                HealAmount = item.Capabilities.TryGet<FoodCapability>(out var food) && food != null ? food.BaseHealing : 0,
                Effects = ShopEffects("item_" + item.Id, () => DescribeItemEffects(item, zh))
            });
        }
        foreach (var given in provides.Currencies)
        {
            if (given.Currency is not { } currency) continue;
            list.Add(new ShopProvidedDto
            {
                Name = currency.DisplayName?.Text ?? currency.LocalId,
                IconUrl = _icons.Register("cur_" + currency.Id, currency.Icon),
                Quantity = given.Quantity
            });
        }
        return list;
    }

    /// <summary>What an item does, as in the tooltip that the game shows for it in the shop.</summary>
    private static List<string> DescribeItemEffects(Item item, bool zh)
    {
        var list = new List<string>();
        if (item.Capabilities.TryGet<EquipmentCapability>(out var gear) && gear != null)
        {
            // The stat knows its own number format: some are percentages.
            foreach (var s in (gear.Stats?.Stats ?? []).Where(s => s.Stat != null && s.Value != 0).OrderBy(s => s.Stat.DisplayPriority))
                list.Add($"{s.Stat.DisplayName?.Text ?? s.Stat.LocalId} {StripBbCode(s.Stat.NumberFormat.Format(s.Value))}");
            list.AddRange(ExtractModifierValues(gear.Bonuses));
        }
        if (item.Capabilities.TryGet<ToolbeltCapability>(out var tool)) list.AddRange(ExtractModifierValues(tool?.Bonuses));
        if (item.Capabilities.TryGet<FoodCapability>(out var food)) list.AddRange(ExtractModifierValues(food?.Bonuses?.Modifiers));
        if (item.Capabilities.TryGet<FishingBaitCapability>(out var bait)) list.AddRange(ExtractModifierValues(bait?.Bonuses));
        if (item.Capabilities.TryGet<CompostCapability>(out var compost)) list.AddRange(ExtractModifierValues(compost?.CompostModifierTemplate?.CreateModifiers(null)));
        list.AddRange(DescribeTrapEffects(item, zh));
        return list;
    }

    /// <summary>
    /// CapPurchaseQuantity only applies the buy limit, so the wallet and bank are checked here. Purchases that
    /// the game does not sell in bulk are bought one at a time.
    /// </summary>
    private static int GetMaxPurchasable(ShopComponent shop, ShopPurchase purchase, List<IngredientCostDto> unitCosts)
    {
        long max = purchase.AllowBulkPurchase ? 999_999 : 1;
        foreach (var cost in unitCosts)
            if (cost.Required > 0) max = Math.Min(max, cost.Available / cost.Required);
        return max <= 0 ? 0 : shop.CapPurchaseQuantity(purchase, (int)max);
    }

    /// <summary>
    /// About 200 purchases have no artwork yet and point at the game's grey "missing artwork" picture. Show the
    /// closest real icon instead: the item it gives, the finished tool a part belongs to, or its shop section.
    /// Each fallback uses its own key, so phones do not keep the grey picture they cached for the purchase.
    /// </summary>
    private string? RegisterShopIcon(ShopComponent shop, ShopPurchase purchase)
    {
        if (IconCache.HasArtwork(purchase.Icon)) return _icons.Register("shop_" + purchase.Id, purchase.Icon);

        foreach (var provided in purchase.Provides.Items)
            if (IconCache.HasArtwork(provided.Item?.Icon)) return _icons.Register("item_" + provided.Item!.Id, provided.Item.Icon);

        foreach (var (part, tool) in ToolParts)
        {
            if (!purchase.Id.EndsWith(part, StringComparison.Ordinal)) continue;
            string toolId = purchase.Id[..^part.Length] + tool;
            var finished = shop.Purchases.FirstOrDefault(x => x.Id == toolId);
            if (IconCache.HasArtwork(finished?.Icon)) return _icons.Register("shop_" + toolId, finished!.Icon);
        }

        var sub = purchase.Subcategory;
        if (IconCache.HasArtwork(sub?.Icon)) return _icons.Register("shopsub_" + sub!.Id, sub.Icon);
        var cat = purchase.Category;
        if (IconCache.HasArtwork(cat?.Icon)) return _icons.Register("shopcat_" + cat!.Id, cat.Icon);
        return null;
    }

    // Id endings of tool parts, with the ending of the finished tool that has artwork.
    private static readonly (string Part, string Tool)[] ToolParts = [("Head", ""), ("Reel", "FishingRod")];

    /// <summary>
    /// The game draws no icon for fishing spots. Its own spot list reveals the catch once the spot is unlocked, so
    /// show it only then and the location before that. The most valuable catch differs between all spots of a location.
    /// </summary>
    private Texture2D?[] FishingSpotStandIns(ActiveFishingRecipe spot, GameEntity entity)
    {
        if (!AreConditionsMet(spot.Recipe.Requirements))
            return [spot.Location?.Icon, entity.Icon];

        var bestCatch = spot.Recipe.RandomProducts?.Items.MaxBy(p => p.Item?.SellsFor?.Quantity ?? 0)?.Item;
        return [spot.PriorityProduct?.Icon, bestCatch?.Icon, spot.Location?.Icon, entity.Icon];
    }

    private string? RegisterEnemyIcon(Enemy enemy) => _icons.Register("enemy_" + enemy.Id, enemy.Sprite, _combat?.Icon);

    public QuestsSnapshotDto GetQuestsSnapshot()
    {
        return _dispatcher.Invoke(() =>
        {
            var result = new QuestsSnapshotDto();
            if (_quests == null || _isComputingOffline()) return result;

            foreach (var q in _quests.Quests.ActiveQuests.Values)
            {
                bool displayed = AreConditionsMet(q.DisplayRequirements);
                if (!displayed) continue;

                var dto = new QuestEntryDto
                {
                    Id = q.Data.Id,
                    Name = q.DisplayName?.Text ?? q.Data.LocalId,
                    Description = QuestText(q.Description?.Text),
                    StepsDone = q.GetDisplayedStepIndex(q.CompletedSteps),
                    StepCount = q.DisplayedStepCount,
                    RewardTexts = ExtractRewards(q.Rewards)
                };

                if (q.State == QuestState.Claimed)
                {
                    dto.State = "completed";
                    result.Completed.Add(dto);
                }
                else if (q.State == QuestState.Completed)
                {
                    dto.State = "claimable";
                    result.Claimable.Add(dto);
                }
                else if (q.State == QuestState.InProgress)
                {
                    dto.State = "in_progress";
                    foreach (var step in q.ActiveSteps)
                    {
                        if (step.State != QuestStepState.Active) continue;
                        // The game writes the step's description once, above everything its tasks ask for.
                        string description = QuestText(step.Description?.Text ?? q.DisplayName?.Text);
                        foreach (var task in step.ActiveTasks)
                        {
                            if (!task.TaskVisible) continue;
                            bool active = task.State == QuestStepState.Active;
                            var costs = ExtractCosts(task.Costs);
                            dto.ActiveTasks.Add(new QuestTaskDto
                            {
                                Id = task.Id,
                                Description = description,
                                IsComplete = task.State == QuestStepState.Complete,
                                Goals = task.ActiveGoals.Select(g => new QuestGoalDto
                                {
                                    Text = StripBbCode(g.GetDescription()),
                                    IsComplete = g.IsComplete
                                }).ToList(),
                                ConditionGoals = (task.ConditionGoals?.Conditions ?? []).Select(c => new QuestGoalDto
                                {
                                    Text = StripBbCode(c.GetDescription(false, false)),
                                    IsComplete = c.IsMet,
                                    IsOr = c.IsOr
                                }).ToList(),
                                ConditionGoalsConfirmed = task.ConditionGoalsConfirmed,
                                NeedsConfirmation = active && task.ConditionGoals is { Conditions.Count: > 0, AreMet: true } && !task.ConditionGoalsConfirmed,
                                HasDeliveryCosts = costs.Count > 0 && !task.CostsMet,
                                CostsMet = active && costs.All(c => !c.Insufficient),
                                DeliveryCosts = costs
                            });
                            description = "";
                        }
                    }
                    result.InProgress.Add(dto);
                }
                else if (q.IsUnlocked)
                {
                    dto.State = "available";
                    result.Available.Add(dto);
                }
                else
                {
                    dto.State = "locked";
                    dto.Name = LockedMask.Name(IsChinese(GetLocale()));
                    dto.Description = "";
                    dto.RewardTexts = new();
                    dto.UnlockConditions = ExtractConditions(q.Requirements);
                    result.Locked.Add(dto);
                }
            }

            return result;
        }, label: "GetQuestsSnapshot");
    }

    /// <summary>Quest texts hold placeholders for characters the player can name; the game fills them in when it shows them.</summary>
    private string QuestText(string? text) => StripBbCode(_quests!.Quests.ReplaceCustomNPCNames(text ?? ""));

    public CompletionSnapshotDto GetCompletionSnapshot()
    {
        return _dispatcher.Invoke(() =>
        {
            var result = new CompletionSnapshotDto();
            if (_completion == null || _isComputingOffline()) return result;
            bool zh = IsChinese(GetLocale());

            var comp = _completion.Completion;
            result.TotalPercent = Math.Round(comp.TotalProgressBaseGame * 100.0, 2);

            // 1. Skills
            var sc = comp.SkillCompletion;
            var skillCat = new CompletionCategoryDto
            {
                Id = "skills",
                Name = zh ? "技能" : "Skills",
                Percent = Math.Round(sc.Progress.GetPercent("MelvorBase") * 100.0, 2),
                HasDetails = true
            };
            foreach (var le in sc.CompletionLeveledEntities)
            {
                bool done = le.Experience.Level >= le.Experience.LevelCap;
                skillCat.Entries.Add(new CompletionEntryDto
                {
                    Id = le.Id,
                    Name = le.DisplayName?.Text ?? le.Id,
                    IconUrl = _icons.Register("entity_" + le.Id, le.Icon),
                    IsComplete = done,
                    ValueText = $"Lv.{le.Experience.Level}/{le.Experience.LevelCap}",
                    Percent = le.Experience.LevelCap > 0 ? Math.Round((double)le.Experience.Level / le.Experience.LevelCap * 100.0, 1) : 0
                });
            }
            skillCat.Current = skillCat.Entries.Count(e => e.IsComplete);
            skillCat.Maximum = skillCat.Entries.Count;
            result.Categories.Add(skillCat);

            // 2. Mastery Guild
            var mc = comp.MasteryGuildCompletion;
            var masteryCat = new CompletionCategoryDto
            {
                Id = "mastery",
                Name = zh ? "精通等級" : "Mastery Guild",
                Percent = Math.Round(mc.Progress.GetPercent("MelvorBase") * 100.0, 2),
                HasDetails = true
            };
            foreach (var me in mc.MasteryGuildEntities)
            {
                var mg = me.MasteryGuild;
                int done = mg.ActiveTasks.Values.Count(t => t.IsComplete);
                int total = mg.ActiveTasks.Count;
                masteryCat.Entries.Add(new CompletionEntryDto
                {
                    Id = me.Id,
                    Name = me.DisplayName?.Text ?? me.Id,
                    IconUrl = _icons.Register("entity_" + me.Id, me.Icon),
                    IsComplete = total > 0 && done >= total,
                    ValueText = $"{done}/{total}",
                    Percent = total > 0 ? Math.Round((double)done / total * 100.0, 1) : 0
                });
            }
            masteryCat.Current = masteryCat.Entries.Count(e => e.IsComplete);
            masteryCat.Maximum = masteryCat.Entries.Count;
            result.Categories.Add(masteryCat);

            // 3. Monsters, as in the game: its order, with undefeated ones as a black silhouette named "???"
            var ec = comp.EnemyCompletion;
            var enemyCat = new CompletionCategoryDto
            {
                Id = "enemies",
                Name = zh ? "怪物" : "Monsters",
                Percent = Math.Round(ec.Progress.GetPercent("MelvorBase") * 100.0, 2),
                HasDetails = true
            };
            var enemyEntries = ec.EnemyDisplayOrder.Select(en =>
            {
                bool done = ec.IsEnemyComplete(en);
                return new CompletionEntryDto
                {
                    Id = en.Id,
                    Name = done ? en.DisplayName?.Text ?? en.LocalId : "???",
                    IconUrl = _icons.Register("enemy_" + en.Id, en.Sprite),
                    IsComplete = done,
                    IsUnknown = !done,
                    Percent = done ? 100 : 0
                };
            }).ToList();
            enemyCat.Entries = enemyEntries;
            enemyCat.Current = enemyEntries.Count(x => x.IsComplete);
            enemyCat.Maximum = enemyEntries.Count;
            result.Categories.Add(enemyCat);

            // 4. Pets (unobtained displayed as "?")
            var pc = comp.PetsCompletion;
            var petCat = new CompletionCategoryDto
            {
                Id = "pets",
                Name = zh ? "寵物" : "Pets",
                Percent = Math.Round(pc.Progress.GetPercent("MelvorBase") * 100.0, 2),
                HasDetails = true
            };
            foreach (var pe in pc.PetEntities)
            {
                foreach (var ap in pe.Pets.ActivePets.Values)
                {
                    bool unlocked = ap.IsUnlocked;
                    petCat.Entries.Add(new CompletionEntryDto
                    {
                        Id = ap.Pet.Id,
                        Name = unlocked ? (ap.Pet.DisplayName?.Text ?? ap.Pet.LocalId) : "?",
                        IconUrl = unlocked ? _icons.Register("pet_" + ap.Pet.Id, ap.Pet.Icon, (ap.Pet.Trigger as ChancePerExperienceTrigger)?.Component.Entity.Icon) : null,
                        IsComplete = unlocked,
                        IsUnknown = !unlocked,
                        ValueText = unlocked ? "" : "?",
                        Percent = unlocked ? 100 : 0
                    });
                }
            }
            petCat.Current = petCat.Entries.Count(x => x.IsComplete);
            petCat.Maximum = petCat.Entries.Count;
            result.Categories.Add(petCat);

            // 5. Items (progress bar & count only — no huge item dump)
            var ic = comp.ItemCompletion;
            int foundCount = ic.ItemDisplayOrder.Count(ic.IsItemFound);
            result.Categories.Add(new CompletionCategoryDto
            {
                Id = "items",
                Name = zh ? "物品" : "Items",
                Current = foundCount,
                Maximum = ic.ItemDisplayOrder.Count,
                Percent = Math.Round(ic.Progress.GetPercent("MelvorBase") * 100.0, 2),
                HasDetails = false
            });

            // 6. Quests
            var qc = comp.QuestsCompletion;
            int qDone = qc.Quests.ActiveQuests.Values.Count(qc.IsQuestComplete);
            int qTotal = qc.Quests.ActiveQuests.Count;
            result.Categories.Add(new CompletionCategoryDto
            {
                Id = "quests",
                Name = zh ? "任務" : "Quests",
                Current = qDone,
                Maximum = qTotal,
                Percent = Math.Round(qc.Progress.GetPercent("MelvorBase") * 100.0, 2),
                HasDetails = false
            });

            return result;
        }, label: "GetCompletionSnapshot");
    }

    public GearSlotDetailDto GetGearSlotDetail(string slotId)
    {
        return _dispatcher.Invoke(() =>
        {
            var dto = new GearSlotDetailDto { SlotId = slotId };
            if (_combat == null || _bank == null || _isComputingOffline()) return dto;

            ActiveEquipmentSlot? targetSlot = FindEquipmentSlot(_combat.Equipment, slotId);
            if (targetSlot == null) return dto;

            dto.SlotName = targetSlot.Slot.DisplayName?.Text ?? targetSlot.Slot.LocalId;
            EquipmentItem? currentEquip = targetSlot.Equipped;
            if (!targetSlot.IsEmpty && currentEquip != null)
            {
                dto.Equipped = BuildGearCandidate(currentEquip.Item, currentEquip.Equipment, targetSlot.Quantity, true, null);
            }

            foreach (var stack in _bank.Inventory.Stacks)
            {
                if (stack.Quantity <= 0 || stack.Item == null) continue;
                if (!stack.Item.Capabilities.TryGet<EquipmentCapability>(out var eqCap) || eqCap == null) continue;
                if (!FitsSlot(eqCap, targetSlot.Slot)) continue;
                // An item can only be worn once, but a stack that is already worn can be topped up.
                if (_combat.Equipment.IsItemEquipped(stack.Item) && !(eqCap.CanEquipQuantity && currentEquip?.Item == stack.Item)) continue;

                dto.Candidates.Add(BuildGearCandidate(stack.Item, eqCap, stack.Quantity, false, currentEquip?.Equipment));
            }

            return dto;
        }, label: "GetGearSlotDetail");
    }

    public ConstellationNodesDto GetConstellationNodes(string constellationId)
    {
        return _dispatcher.Invoke(() =>
        {
            var dto = new ConstellationNodesDto();
            var entity = _skillEntities.OfType<AstrologyEntity>().FirstOrDefault();
            if (entity == null || _isComputingOffline() || !IsSkillUnlocked(entity)) return dto;
            var active = entity.Action.ActiveConstellations.Values.FirstOrDefault(c => c.Constellation.Id == constellationId);
            // The game lists every node of an open constellation in full, and nothing of a locked one.
            if (active == null || !AstrologyActionComponent.AreConstellationRequirementsMet(active)) return dto;

            var data = active.Constellation;
            dto.PerMinorNodeEffects = ExtractModifierValues(data.PerMinorNodeBonuses);
            dto.MajorNodes = data.MajorNodes.Select(n => BuildAstrologyNode(n, active.IsMajorNodeUnlocked(n), active.UnlockableMajorNodeCount)).ToList();
            dto.MinorNodes = data.MinorNodes.Select(n => BuildAstrologyNode(n, active.IsMinorNodeUnlocked(n), active.UnlockableMinorNodeCount)).ToList();
            return dto;
        }, label: "GetConstellationNodes");
    }

    private static AstrologyNodeDto BuildAstrologyNode(AstrologyNode node, bool unlocked, int unlocksLeft) => new()
    {
        Id = node.Id,
        Name = node.DisplayName?.Text ?? node.LocalId,
        Description = StripBbCode(node.Description?.Text ?? ""),
        Effects = ExtractModifierValues(node.Bonuses),
        IsUnlocked = unlocked,
        CanUnlock = !unlocked && unlocksLeft > 0 && node.UnlockRequirements.AreMet,
        UnlockConditions = unlocked ? new() : ExtractConditions(node.UnlockRequirements)
    };

    public SkillGearDetailDto GetSkillGear(string skillId)
    {
        return _dispatcher.Invoke(() =>
        {
            var dto = new SkillGearDetailDto();
            var entity = _skillEntities.FirstOrDefault(e => e.Id == skillId);
            if (_bank == null || _isComputingOffline() || FindSkillGear(entity) is not { } gear || !IsSkillUnlocked(entity!)) return dto;
            bool zh = IsChinese(GetLocale());

            var tools = new List<(Item Item, ToolbeltCapability Tool, int Quantity)>();
            foreach (var stack in _bank.Inventory.Stacks)
                if (stack.Quantity > 0 && stack.Item != null && stack.Item.Capabilities.TryGet<ToolbeltCapability>(out var tool))
                    tools.Add((stack.Item, tool, stack.Quantity));

            foreach (var slot in EnumerateSkillGearSlots(gear.Toolbelt))
            {
                bool unlocked = AreConditionsMet(slot.Slot.UnlockRequirements);
                var detail = new GearSlotDetailDto
                {
                    SlotId = slot.Slot.Id,
                    SlotName = unlocked ? slot.Slot.DisplayName?.Text ?? slot.Slot.LocalId : LockedMask.Name(zh),
                    IsLocked = !unlocked,
                    UnlockConditions = unlocked ? new() : ExtractConditions(slot.Slot.UnlockRequirements)
                };
                dto.Slots.Add(detail);
                if (!unlocked) continue;

                if (slot.Equipped != null)
                    detail.Equipped = BuildToolCandidate(gear.Toolbelt, slot.Equipped.Item, slot.Equipped.Toolbelt, slot.Quantity, true);
                foreach (var (item, tool, quantity) in tools)
                {
                    if (tool.FitsInSlot != slot.Slot.FitsType) continue;
                    // An item can only be worn once, but a stack that is already worn can be topped up.
                    if (gear.Toolbelt.IsItemEquipped(item) && !(tool.CanEquipQuantity && slot.Equipped?.Item == item)) continue;
                    detail.Candidates.Add(BuildToolCandidate(gear.Toolbelt, item, tool, quantity, false));
                }
                detail.Candidates = detail.Candidates.OrderByDescending(c => c.RequirementsMet).ToList();
            }
            return dto;
        }, label: "GetSkillGear");
    }

    public CommandResult ExecuteCommand(CommandRequest req)
    {
        return _dispatcher.Invoke(() =>
        {
            if (_isComputingOffline())
                return CommandResult.Fail("Game is computing offline progress.");

            Game? game = _getGame();
            if (game is not { IsSaveLoaded: true } || !ReferenceEquals(game, _boundGame))
                return CommandResult.Fail("No active character loaded.");

            if (!string.IsNullOrEmpty(req.CharacterName) &&
                !string.Equals(req.CharacterName, game.CharacterName, StringComparison.Ordinal))
            {
                return CommandResult.Fail("Character mismatch.");
            }

            try
            {
                return req.Action switch
                {
                    "stop" => CmdStop(game),
                    "eat_once" => CmdEatOnce(req.SkillId),
                    "eat_mode" => CmdEatMode(req),
                    "select_food" => CmdSelectFood(game, req.SkillId, req.ItemId),
                    "food_optimal" => CmdFoodOptimal(req.Flag),
                    "select_stance" => CmdSelectStance(req.StanceId),
                    "stance_mode" => CmdStanceMode(game, req.StanceMode),
                    "start_fight" => CmdStartFight(req.AreaId, req.EnemyId, req.DungeonId),
                    "start_skill" => CmdStartSkill(req.SkillId, req.CategoryId, req.RecipeId),
                    "fishing_priority" => CmdFishingPriority(req.RecipeId, req.ItemId),
                    "fishing_bait" => CmdFishingBait(req.ItemId),
                    "hunting_trap" => CmdHuntingTrap(req.RecipeId, req.ItemId),
                    "agility_path" => CmdAgilityPath(req.RecipeId, req.ItemId),
                    "astrology_activate" => CmdAstrologyActivate(req.ItemId),
                    "astrology_unlock" => CmdAstrologyUnlock(req.RecipeId, req.ItemId),
                    "equip_item" => CmdEquipItem(game, req.SlotId, req.ItemId),
                    "unequip_item" => CmdUnequipItem(game, req.ItemId),
                    "skill_equip" => CmdSkillEquip(game, req.SkillId, req.SlotId, req.ItemId),
                    "equip_required" => CmdEquipRequired(game, req.SkillId, string.IsNullOrEmpty(req.RecipeId) ? CategoryKey(req.CategoryId ?? "") : req.RecipeId, req.PlanId),
                    "skill_unequip" => CmdSkillUnequip(req.SkillId, req.SlotId, req.ItemId),
                    "swap_loadout" => CmdSwapLoadout(req.LoadoutId),
                    "toggle_buff" => CmdToggleBuff(req.BuffType, req.BuffId),
                    "slayer_action" => CmdSlayerAction(req.MasterId, req.BuffType),
                    "farm_harvest_all" => CmdFarmHarvestAll(),
                    "farm_water_all" => CmdFarmWaterAll(),
                    "ranch_pet_all" => CmdRanchPetAll(),
                    "ranch_repair_critical" => CmdRanchRepairCritical(req.PlanId),
                    "farm_harvest" => CmdFarmPlotAction(req.PlotId, "harvest"),
                    "farm_water" => CmdFarmPlotAction(req.PlotId, "water"),
                    "farm_buy" => CmdFarmPlotAction(req.PlotId, "buy"),
                    "farm_plant" => CmdFarmPlant(req.PlotId, req.RecipeId, req.CompostId),
                    "farm_compost" => CmdFarmCompost(req.PlotId, req.CompostId),
                    "sell_item" => CmdSellItem(game, req.ItemId, req.Quantity),
                    "open_item" => CmdOpenItem(req.ItemId, req.Quantity),
                    "bury_item" => CmdBuryItem(req.ItemId, req.Quantity),
                    "upgrade_item" => CmdUpgradeItem(req.ItemId, req.RecipeId, req.Quantity),
                    "buy_shop" => CmdBuyShop(req.PurchaseId, req.Quantity),
                    "quest_accept" => CmdQuestAccept(req.QuestId),
                    "quest_claim" => CmdQuestClaim(req.QuestId),
                    "quest_deliver" => CmdQuestDeliver(req.QuestId, req.TaskId),
                    "quest_confirm" => CmdQuestConfirm(req.QuestId, req.TaskId),
                    "gains_window" => CmdGainsWindow(req.WindowMinutes),
                    "gains_reset" => CmdGainsReset(),
                    "extra_level" => CmdExtraLevel(req.Level, req.Flag),
                    _ => CommandResult.Fail($"Unknown action: {req.Action}")
                };
            }
            catch (Exception ex)
            {
                _log($"Command '{req.Action}' failed: {ex.Message}");
                return CommandResult.Fail(ex.Message);
            }
        }, priority: JobPriority.Command, label: $"command {req.Action}");
    }

    public (byte[] Bytes, string ContentType, string ETag)? GetIcon(string iconKey)
    {
        var cached = _icons.GetCached(iconKey);
        if (cached != null) return cached;

        bool ok = _dispatcher.Invoke(() =>
        {
            if (_isComputingOffline()) return false;
            return _icons.TryMaterializeOnMainThread(iconKey);
        }, timeoutMs: 20_000, priority: JobPriority.Background, label: "icon");
        return ok ? _icons.GetCached(iconKey) : null;
    }

    // ---- Command implementations ----

    private CommandResult CmdStop(Game game)
    {
        game.ActionManager.TryStopActive(false);
        _autoEat.Restore(game);
        return CommandResult.Success("Stopped.");
    }

    /// <summary>Combat's food without a skill id. A skill that can hurt the player has its own.</summary>
    private FoodComponent? FindFood(string? skillId)
    {
        if (string.IsNullOrEmpty(skillId)) return _combat?.Food;
        var entity = _skillEntities.FirstOrDefault(e => e.Id == skillId);
        return entity != null && IsSkillUnlocked(entity) ? entity.Components.Values.OfType<FoodComponent>().FirstOrDefault() : null;
    }

    private CommandResult CmdEatOnce(string? skillId)
    {
        bool zh = IsChinese(GetLocale());
        var food = FindFood(skillId);
        if (food?.SelectedFood == null || _combat == null) return CommandResult.Fail(zh ? "還沒選擇食物。" : "No food selected.");
        // The game ignores eating at full health.
        if (_combat.Player.Health.Current >= _combat.Player.Health.Max) return CommandResult.Fail(zh ? "生命值已滿。" : "Health is already full.");
        string name = SafePlural(food.SelectedFood.Item.DisplayName, 1);
        if (GetItemQty(food.SelectedFood.Item) <= 0) return CommandResult.Fail(zh ? $"{name}已經吃完了。" : $"Out of {name}.");
        food.ManualEat();
        return CommandResult.Success(zh ? $"已食用 {name} ×1" : $"Ate 1 {name}.");
    }

    private CommandResult CmdEatMode(CommandRequest req)
    {
        string mode = (req.EatMode ?? "default").ToLowerInvariant();
        if (mode is not ("default" or "optimal" or "custom"))
            return CommandResult.Fail("Invalid eat mode.");
        _config.Update(c =>
        {
            c.AutoEatMode = mode;
            c.PausedAutoEatMode = ""; // A choice made now replaces one that was kept aside.
            if (req.CustomPercent is >= 5 and <= 95) c.CustomAutoEatPercent = req.CustomPercent;
        });
        if (mode == "default" && _boundGame != null) _autoEat.Restore(_boundGame);
        return CommandResult.Success($"Eat mode set to {mode}.");
    }

    private CommandResult CmdSelectFood(Game game, string? skillId, string? itemId)
    {
        var food = FindFood(skillId);
        if (food == null || string.IsNullOrEmpty(itemId)) return CommandResult.Fail("Invalid food.");
        if (!game.Data.GetDataRegistryOutput<Item>().TryGetObjectById(itemId, out var item) || item == null)
            return CommandResult.Fail("Food item not found.");
        food.SelectFood(item);
        return CommandResult.Success($"Selected {SafePlural(item.DisplayName, 1)}.");
    }

    private CommandResult CmdFoodOptimal(bool enabled)
    {
        _config.Update(c => c.OptimalFood = enabled);
        return CommandResult.Success(enabled ? "Optimal food is on." : "Optimal food is off.");
    }

    private CommandResult CmdSelectStance(string? stanceId)
    {
        if (_combat == null || string.IsNullOrEmpty(stanceId)) return CommandResult.Fail("Invalid stance.");
        var weaponType = _combat.Equipment.CurrentWeapon?.Weapon?.Type;
        if (weaponType == null) return CommandResult.Fail("No weapon type available.");
        var stance = weaponType.Stances.FirstOrDefault(s => s.Id == stanceId);
        if (stance == null) return CommandResult.Fail("Stance not available for current weapon.");
        // A stance chosen by hand would be replaced at the next enemy, so it ends the automatic choice.
        bool wasAutomatic = ExtraContent.PicksStance(_config.Snapshot());
        if (wasAutomatic) _config.Update(c => c.AutoStance = false);
        _combat.Player.SetSelectedStance(weaponType, stance);
        if (wasAutomatic) return CommandResult.Success(IsChinese(GetLocale()) ? $"姿態：{stance.DisplayName?.Text}，已停用自動選擇" : $"Stance: {stance.DisplayName?.Text}. Automatic choice is off");
        return CommandResult.Success($"Stance: {stance.DisplayName?.Text}");
    }

    private CommandResult CmdStanceMode(Game game, string? mode)
    {
        if (mode is not ("optimal" or "manual")) return CommandResult.Fail("Invalid stance mode.");
        _config.Update(c => c.AutoStance = mode == "optimal");
        _stances.Reset();
        TickStance(game);
        return CommandResult.Success(mode == "optimal" ? "Automatic stance ON" : "Automatic stance OFF");
    }

    private CommandResult CmdStartFight(string? areaId, string? enemyId, string? dungeonId)
    {
        if (_combat == null) return CommandResult.Fail("Combat unavailable.");
        if (!string.IsNullOrEmpty(dungeonId))
        {
            var area = _combat.Areas.ActiveAreas.Values.FirstOrDefault(a => a.Area is Dungeon && a.Area.Id == dungeonId);
            if (area?.Area is not Dungeon d) return CommandResult.Fail("Dungeon not found.");
            if (!AreConditionsMet(d.UnlockRequirements)) return CommandResult.Fail("Dungeon is locked.");
            _combat.Areas.SelectDungeon(d);
            return CommandResult.Success($"Entered {d.DisplayName?.Text}.");
        }

        if (string.IsNullOrEmpty(areaId) || string.IsNullOrEmpty(enemyId))
            return CommandResult.Fail("Missing area or enemy.");
        var activeArea = _combat.Areas.ActiveAreas.Values.FirstOrDefault(a => a.Area.Id == areaId);
        if (activeArea?.Area is not CombatArea ca) return CommandResult.Fail("Area not found.");
        if (!AreConditionsMet(ca.UnlockRequirements)) return CommandResult.Fail("Area is locked.");
        var enemy = ca.Enemies.FirstOrDefault(e => e.Id == enemyId);
        if (enemy == null) return CommandResult.Fail("Enemy not found.");
        if (!AreConditionsMet(enemy.Requirements)) return CommandResult.Fail("Enemy is locked.");

        if (_combat.Action.IsStarted && _combat.Areas.CurrentArea?.Area == ca && _combat.Areas.SelectedEnemy == enemy)
            return CommandResult.Success("Already fighting this enemy.");

        _combat.Areas.SelectEnemy(ca, enemy);
        return CommandResult.Success($"Fighting {enemy.DisplayName?.Text}.");
    }

    /// <summary>An empty item id clears the choice, like pressing the chosen button again in the game.</summary>
    private CommandResult CmdFishingPriority(string? recipeId, string? itemId)
    {
        var entity = _skillEntities.OfType<FishingEntity>().FirstOrDefault();
        var spot = entity?.Action.Recipes.Values.FirstOrDefault(r => r.Recipe.Id == recipeId);
        if (entity == null || spot == null) return CommandResult.Fail("Fishing spot not found.");
        if (!IsSkillUnlocked(entity) || !AreConditionsMet(spot.Recipe.DisplayRequirements) || !AreConditionsMet(spot.Recipe.Requirements))
            return CommandResult.Fail("Fishing recipe is locked.");

        Item? fish = null;
        if (!string.IsNullOrEmpty(itemId))
        {
            fish = spot.Recipe.RandomProducts.Items.FirstOrDefault(p => p.Item.Id == itemId)?.Item;
            if (fish == null) return CommandResult.Fail("This fish is not at this spot.");
            if (!AreConditionsMet(spot.Location.PriorityRequirements)) return CommandResult.Fail("Priority fish is locked.");
        }
        spot.SetPriorityProduct(fish);
        return CommandResult.Success(fish == null ? "Priority fish cleared." : $"Priority: {SafePlural(fish.DisplayName, 1)}.");
    }

    private CommandResult CmdFishingBait(string? itemId)
    {
        var entity = _skillEntities.OfType<FishingEntity>().FirstOrDefault();
        if (entity == null) return CommandResult.Fail("Skill not found.");
        if (!IsSkillUnlocked(entity)) return CommandResult.Fail("Skill is locked.");

        Item? bait = null;
        if (!string.IsNullOrEmpty(itemId))
        {
            bait = entity.BaitComponent.BaitItems.FirstOrDefault(i => i.Id == itemId);
            if (bait == null) return CommandResult.Fail("Bait not found.");
            if (GetItemQty(bait) < 1) return CommandResult.Fail("No bait of this type in the bank.");
        }
        entity.BaitComponent.SelectBait(bait);
        return CommandResult.Success(bait == null ? "Bait cleared." : $"Bait: {SafePlural(bait.DisplayName, 1)}.");
    }

    /// <summary>
    /// Chooses the trap for one animal, or hunting without a trap when no item is given.
    /// Choosing only points at an item in the bank: the game takes one trap each time it is set, not here.
    /// </summary>
    private CommandResult CmdHuntingTrap(string? animalId, string? itemId)
    {
        var entity = _skillEntities.OfType<HuntingEntity>().FirstOrDefault();
        var hu = entity?.Components.Values.OfType<HuntingActionComponent>().FirstOrDefault();
        var animal = hu?.Animals.Values.FirstOrDefault(a => a.Animal.Id == animalId);
        if (entity == null || hu == null || animal == null) return CommandResult.Fail("Animal not found.");
        if (!IsSkillUnlocked(entity) || !HuntingActionComponent.AreAnimalRequirementsMet(animal)) return CommandResult.Fail("Animal is locked.");

        if (string.IsNullOrEmpty(itemId))
        {
            if (!animal.Animal.EnableTrapless) return CommandResult.Fail("This animal does not support Trapless Hunting.");
            if (!AreConditionsMet(animal.Animal.TraplessRequirements)) return CommandResult.Fail("Trapless Hunting is locked.");
            if (!animal.TraplessEnabled) animal.EnableTrapless();
            return CommandResult.Success("Trapless Hunting enabled.");
        }

        var trap = animal.CompatibleTraps.FirstOrDefault(i => i.Id == itemId);
        if (trap == null) return CommandResult.Fail("This trap does not work on this animal.");
        if (GetItemQty(trap) < 1) return CommandResult.Fail("No trap of this type in the bank.");
        // Choosing the same trap again would drop the bonus it built up from failed attempts.
        if (!animal.TraplessEnabled && animal.SelectedTrap == trap) return CommandResult.Success("Trap already selected.");

        bool hunting = hu.IsStarted && hu.CurrentAnimal == animal;
        // The game ignores a new trap while trapless hunting is on.
        if (animal.TraplessEnabled) animal.DisableTrapless();
        animal.SelectTrap(trap);
        // Between those two steps the old trap counts, and the game stops the hunt if none of it is left.
        if (hunting && hu.CurrentAnimal != animal)
        {
            hu.SelectAnimal(animal);
            hu.StartTracking();
        }
        return CommandResult.Success($"Trap: {SafePlural(trap.DisplayName, 1)}.");
    }

    /// <summary>Only chooses, like the game. A running course stays on its path, because switching pays the entry cost again.</summary>
    private CommandResult CmdAgilityPath(string? courseId, string? pathId)
    {
        var entity = _skillEntities.OfType<AgilityEntity>().FirstOrDefault();
        var course = entity?.Action.Courses.Values.FirstOrDefault(c => c.Course.Id == courseId);
        if (entity == null || course == null) return CommandResult.Fail("Course not found.");
        if (!IsSkillUnlocked(entity) || !AreConditionsMet(course.Course.DisplayRequirements) || !AreConditionsMet(course.Course.Requirements))
            return CommandResult.Fail("Course is locked.");
        var path = course.ActivePaths.Values.FirstOrDefault(p => p.Path.Id == pathId);
        if (path == null) return CommandResult.Fail("Path not found.");
        course.SelectPath(path);
        return CommandResult.Success($"Path: {path.Path.DisplayName?.Text}.");
    }

    /// <summary>The id is the bonus the player saw. It may have been skipped or replaced since.</summary>
    private CommandResult CmdAstrologyActivate(string? eventId)
    {
        var entity = _skillEntities.OfType<AstrologyEntity>().FirstOrDefault();
        if (entity == null) return CommandResult.Fail("Skill not found.");
        if (!IsSkillUnlocked(entity)) return CommandResult.Fail("Skill is locked.");
        var bonus = entity.Action.ActiveBonuses;
        if (bonus == null || bonus.Event.Id != eventId) return CommandResult.Fail("This bonus is gone.");
        bonus.Activate();
        return CommandResult.Success($"Activated {SafePlural(bonus.Event.DisplayName, 1)}.");
    }

    /// <summary>
    /// Unlocks a node through the same method as the game's own button. It uses one earned unlock, takes no knowledge
    /// or items, and cannot be undone. The method checks the conditions itself, so the state is compared afterwards.
    /// </summary>
    private CommandResult CmdAstrologyUnlock(string? constellationId, string? nodeId)
    {
        bool zh = IsChinese(GetLocale());
        var entity = _skillEntities.OfType<AstrologyEntity>().FirstOrDefault();
        if (entity == null) return CommandResult.Fail("Skill not found.");
        if (!IsSkillUnlocked(entity)) return CommandResult.Fail(zh ? "技能尚未解鎖" : "Skill is locked.");
        var active = entity.Action.ActiveConstellations.Values.FirstOrDefault(c => c.Constellation.Id == constellationId);
        if (active == null || !AstrologyActionComponent.AreConstellationRequirementsMet(active))
            return CommandResult.Fail(zh ? "星座尚未解鎖" : "Constellation is locked.");

        var node = active.Constellation.MajorNodes.FirstOrDefault(n => n.Id == nodeId);
        bool major = node != null;
        node ??= active.Constellation.MinorNodes.FirstOrDefault(n => n.Id == nodeId);
        if (node == null) return CommandResult.Fail(zh ? "找不到節點" : "Node not found.");

        bool IsUnlocked() => major ? active.IsMajorNodeUnlocked(node) : active.IsMinorNodeUnlocked(node);
        int Count() => major ? active.MajorNodeUnlockCount : active.MinorNodeUnlockCount;
        if (IsUnlocked()) return CommandResult.Fail(zh ? "節點已經解鎖" : "Node is already unlocked.");
        if ((major ? active.UnlockableMajorNodeCount : active.UnlockableMinorNodeCount) <= 0)
            return CommandResult.Fail(zh ? "沒有可用的解鎖次數" : "No unlocks left to use.");
        if (!node.UnlockRequirements.AreMet)
            return CommandResult.Fail(zh ? "尚未達成解鎖條件" : "Requirements are not met.");

        int before = Count();
        bool accepted = major ? active.UnlockMajorNode(node) : active.UnlockMinorNode(node);
        if (!accepted || !IsUnlocked() || Count() != before + 1)
            return CommandResult.Fail(zh ? "遊戲沒有解鎖這個節點" : "The game did not unlock this node.");
        string name = node.DisplayName?.Text ?? node.LocalId;
        return CommandResult.Success(zh ? $"已解鎖：{name}" : $"Unlocked: {name}");
    }

    private CommandResult CmdStartSkill(string? skillId, string? categoryId, string? recipeId)
    {
        if (string.IsNullOrEmpty(skillId) || string.IsNullOrEmpty(recipeId))
            return CommandResult.Fail("Missing skill or recipe.");

        var entity = _skillEntities.FirstOrDefault(e => e.Id == skillId);
        if (entity == null) return CommandResult.Fail("Skill not found.");
        if (!IsSkillUnlocked(entity)) return CommandResult.Fail("Skill is locked.");

        foreach (var comp in entity.Components.Values)
        {
            switch (comp)
            {
                case WoodcuttingActionComponent wc:
                {
                    var tree = wc.Trees.Values.FirstOrDefault(t => t.Recipe.Id == recipeId);
                    if (tree == null) return CommandResult.Fail("Tree not found.");
                    if (!AreConditionsMet(tree.Recipe.DisplayRequirements) || !AreConditionsMet(tree.Recipe.Requirements)) return CommandResult.Fail("Tree is locked.");
                    if (!wc.IsStarted || wc.CuttingTree != tree) wc.SelectTree(tree);
                    return CommandResult.Success($"Cutting {tree.Recipe.DisplayName?.Text}.");
                }
                case MiningActionComponent mn:
                {
                    var rock = mn.Rocks.Values.FirstOrDefault(r => r.Recipe.Id == recipeId);
                    if (rock == null) return CommandResult.Fail("Rock not found.");
                    if (!AreConditionsMet(rock.Recipe.DisplayRequirements) || !AreConditionsMet(rock.Recipe.Requirements)) return CommandResult.Fail("Rock is locked.");
                    if (!mn.IsStarted || mn.CurrentRock != rock) mn.SelectRock(rock);
                    return CommandResult.Success($"Mining {rock.Recipe.DisplayName?.Text}.");
                }
                case FishingActionComponent fi:
                {
                    var rec = fi.Recipes.Values.FirstOrDefault(r => r.Recipe.Id == recipeId);
                    if (rec == null) return CommandResult.Fail("Fishing spot not found.");
                    if (!AreConditionsMet(rec.Recipe.DisplayRequirements) || !AreConditionsMet(rec.Recipe.Requirements)) return CommandResult.Fail("Fishing recipe is locked.");
                    if (fi.CurrentLocation != rec.ActiveLocation) fi.SetCurrentLocation(rec.ActiveLocation);
                    if (!fi.IsStarted || fi.CurrentRecipe != rec) fi.SelectRecipe(rec);
                    return CommandResult.Success($"Fishing {rec.Recipe.DisplayName?.Text}.");
                }
                case ArtisanActionComponent art:
                    return StartCategorizedRecipe(art, recipeId, art.ActiveRecipes.Values);
                case CookingActionComponent ck:
                    return StartCategorizedRecipe(ck, recipeId, ck.ActiveRecipes.Values);
                case FiremakingActionComponent fm:
                    return StartCategorizedRecipe(fm, recipeId, fm.ActiveRecipes.Values);
                case HerbloreActionComponent hb:
                    return StartCategorizedRecipe(hb, recipeId, hb.ActiveRecipes.Values);
                case ThievingActionComponent th:
                {
                    var rec = th.ActiveRecipes.Values.FirstOrDefault(r => r.Recipe.Id == recipeId);
                    if (rec == null) return CommandResult.Fail("Target not found.");
                    if (!AreConditionsMet(rec.Recipe.DisplayRequirements) || !AreConditionsMet(rec.Recipe.Requirements) || !AreConditionsMet(rec.Recipe.AccessRequirements))
                        return CommandResult.Fail("Thieving target is locked.");
                    if (!th.IsStarted || th.CurrentRecipe != rec) th.TryStartActiveRecipe(rec);
                    return CommandResult.Success($"Thieving {rec.Recipe.DisplayName?.Text}.");
                }
                case AgilityActionComponent ag:
                {
                    var course = ag.Courses.Values.FirstOrDefault(c => c.Course.Id == recipeId);
                    if (course == null) return CommandResult.Fail("Course not found.");
                    if (!AreConditionsMet(course.Course.DisplayRequirements) || !AreConditionsMet(course.Course.Requirements)) return CommandResult.Fail("Course is locked.");
                    if (ag.IsStarted && ag.CurrentCourse == course) return CommandResult.Success($"Running {course.Course.DisplayName?.Text}.");
                    // The game ignores both cases without a message.
                    if (course.SelectedPath == null) return CommandResult.Fail(IsChinese(GetLocale()) ? "請先選擇路徑。" : "Choose a path first.");
                    if (course.Course.EntryCost != null && ag.GetRecipeIngrendientsTransaction(course.Course.EntryCost).Validate() != InventoryWalletTransactionResult.Success)
                        return CommandResult.Fail(IsChinese(GetLocale()) ? "入場材料不足。" : "Not enough for the entry cost.");
                    ag.SelectCourse(course);
                    return CommandResult.Success($"Running {course.Course.DisplayName?.Text}.");
                }
                case AstrologyActionComponent ast:
                {
                    var c = ast.ActiveConstellations.Values.FirstOrDefault(x => x.Constellation.Id == recipeId);
                    if (c == null) return CommandResult.Fail("Constellation not found.");
                    if (!AstrologyActionComponent.AreConstellationRequirementsMet(c)) return CommandResult.Fail("Constellation is locked.");
                    if (!ast.IsStarted || ast.StudiedConstellation != c) ast.StudyConstellation(c);
                    return CommandResult.Success($"Studying {c.Constellation.DisplayName?.Text}.");
                }
                case HuntingActionComponent hu:
                {
                    var animal = hu.Animals.Values.FirstOrDefault(a => a.Animal.Id == recipeId);
                    if (animal == null) return CommandResult.Fail("Animal not found.");
                    if (!HuntingActionComponent.AreAnimalRequirementsMet(animal)) return CommandResult.Fail("Animal is locked.");
                    // StartTracking stops the hunt when this animal is already being hunted.
                    if (hu.IsStarted && hu.CurrentAnimal == animal) return CommandResult.Success($"Hunting {animal.Animal.DisplayName?.Text}.");
                    // The game ignores a start without a trap, without a message.
                    if (TrapProblem(hu, animal, IsChinese(GetLocale())) is { } problem) return CommandResult.Fail(problem);
                    var loc = hu.Locations.Values.FirstOrDefault(l => l.Location == animal.Animal.Location);
                    if (loc != null) hu.SelectLocation(loc);
                    hu.SelectAnimal(animal);
                    hu.StartTracking();
                    return CommandResult.Success($"Hunting {animal.Animal.DisplayName?.Text}.");
                }
            }
        }

        return CommandResult.Fail("Unsupported skill action type.");
    }

    private CommandResult StartCategorizedRecipe<TCat, TActCat, TRec, TActRec>(
        CategorizedCraftingActionComponent<TCat, TActCat, TRec, TActRec> comp,
        string recipeId,
        IEnumerable<TActRec> allRecipes)
        where TCat : RecipeCategory, INamespacedDataClass<TCat>
        where TActCat : ActiveRecipeCategory<TCat, TActRec>
        where TRec : class, ICategorizedRecipe<TCat>, INamespacedDataClass<TRec>
        where TActRec : class, IActiveCategorizedRecipe
    {
        var match = allRecipes.FirstOrDefault(r => (r.Recipe as INamespacedObject)?.Id == recipeId);
        if (match == null) return CommandResult.Fail("Recipe not found.");
        if (!AreConditionsMet(match.Category?.Requirements)) return CommandResult.Fail("Category is locked.");
        if (!AreConditionsMet(match.Recipe.DisplayRequirements) || !AreConditionsMet(match.Recipe.Requirements)) return CommandResult.Fail("Recipe is locked.");
        if (comp.SelectedRecipe != match) comp.SelectRecipe(match);
        if (!comp.IsStarted || comp.CreatingRecipe != match) comp.TryStart();
        return CommandResult.Success($"Started {(match.Recipe as IDescribedObject)?.DisplayName?.Text ?? recipeId}.");
    }

    /// <summary>OccupiesSlots lists only the extra slots an item blocks, such as the off hand of a two-handed weapon.</summary>
    private static bool FitsSlot(EquipmentCapability gear, EquipmentSlot slot) =>
        gear.Type == slot.FitsType && gear.OccupiesSlots?.Contains(slot) != true;

    private CommandResult CmdEquipItem(Game game, string? slotId, string? itemId)
    {
        if (_combat == null || _bank == null || string.IsNullOrEmpty(slotId) || string.IsNullOrEmpty(itemId))
            return CommandResult.Fail("Invalid equipment request.");
        var slot = FindEquipmentSlot(_combat.Equipment, slotId);
        if (slot == null) return CommandResult.Fail("Slot not found.");
        if (!game.Data.GetDataRegistryOutput<Item>().TryGetObjectById(itemId, out var item) || item == null)
            return CommandResult.Fail("Item not found.");
        int qty = _bank.Inventory.GetQuantity(item);
        if (qty <= 0) return CommandResult.Fail("Item not in bank.");
        // The game does not check the slot itself, so a wrong one would put the item where it does not belong.
        if (!item.Capabilities.TryGet<EquipmentCapability>(out var eqCap) || !FitsSlot(eqCap, slot.Slot))
            return CommandResult.Fail("Item does not fit this slot.");
        if (!AreConditionsMet(eqCap.Requirements))
            return CommandResult.Fail("Requirements not met.");

        // Equipment.TryEquipItem only fills the slot. This one also takes the item out of the bank and puts the replaced gear back.
        _combat.ItemEquipping.EquipItem(item, eqCap.CanEquipQuantity ? qty : 1, slot.Slot);
        return EquipResult(item, _bank.Inventory.GetQuantity(item) < qty);
    }

    private CommandResult CmdUnequipItem(Game game, string? itemId)
    {
        if (_combat == null || string.IsNullOrEmpty(itemId)) return CommandResult.Fail("Invalid item.");
        if (!game.Data.GetDataRegistryOutput<Item>().TryGetObjectById(itemId, out var item) || item == null)
            return CommandResult.Fail("Item not found.");
        var slot = EnumerateEquipmentSlots(_combat.Equipment).FirstOrDefault(s => !s.IsEmpty && s.Equipped?.Item == item);
        if (slot == null) return CommandResult.Fail("Item is not equipped.");
        // Equipment.TryUnequipItem would destroy the item. This one returns it to the bank first.
        _combat.ItemEquipping.UnequipSlot(slot.Slot);
        return UnequipResult(item, !_combat.Equipment.IsItemEquipped(item));
    }

    // The game's equip methods return nothing, and do nothing when the bank has no room for what comes off.
    private CommandResult EquipResult(Item item, bool ok)
    {
        bool zh = IsChinese(GetLocale());
        string name = SafePlural(item.DisplayName, 1);
        if (ok) return CommandResult.Success(zh ? $"已裝備{name}" : $"Equipped {name}.");
        return CommandResult.Fail(zh ? $"無法裝備{name}，請確認倉庫有空位。" : $"Could not equip {name}. Check that the bank has room.");
    }

    private CommandResult UnequipResult(Item item, bool ok)
    {
        bool zh = IsChinese(GetLocale());
        string name = SafePlural(item.DisplayName, 1);
        if (ok) return CommandResult.Success(zh ? $"已卸下{name}" : $"Unequipped {name}.");
        return CommandResult.Fail(zh ? $"無法卸下{name}，請確認倉庫有空位。" : $"Could not unequip {name}. Check that the bank has room.");
    }

    private (ToolbeltEquippingComponent Gear, IActiveToolbeltSlot Slot)? FindSkillGearSlot(string? skillId, string? slotId)
    {
        var entity = _skillEntities.FirstOrDefault(e => e.Id == skillId);
        if (entity == null || !IsSkillUnlocked(entity) || FindSkillGear(entity) is not { } gear) return null;
        var slot = EnumerateSkillGearSlots(gear.Toolbelt).FirstOrDefault(s => s.Slot.Id == slotId);
        return slot == null ? null : (gear, slot);
    }

    /// <summary>Goes through the game's own equip step, which moves the items between the bank and the slot.</summary>
    private CommandResult CmdSkillEquip(Game game, string? skillId, string? slotId, string? itemId)
    {
        if (_bank == null || string.IsNullOrEmpty(itemId) || FindSkillGearSlot(skillId, slotId) is not { } found) return CommandResult.Fail("Slot not found.");
        if (!game.Data.GetDataRegistryOutput<Item>().TryGetObjectById(itemId, out var item) || item == null
            || !item.Capabilities.TryGet<ToolbeltCapability>(out var tool) || tool.FitsInSlot != found.Slot.Slot.FitsType)
            return CommandResult.Fail("Item does not fit this slot.");
        if (!AreConditionsMet(tool.Requirements) || !AreConditionsMet(found.Slot.Slot.UnlockRequirements)) return CommandResult.Fail("Requirements not met.");
        int owned = _bank.Inventory.GetQuantity(item);
        if (owned <= 0) return CommandResult.Fail("Item not in bank.");
        found.Gear.EquipItem(item, tool.CanEquipQuantity ? owned : 1, found.Slot.Slot);
        return EquipResult(item, _bank.Inventory.GetQuantity(item) < owned);
    }

    /// <summary>
    /// Everything that has to be met for each entry of a skill, by entry id, and for each category, by CategoryKey.
    /// The conditions are the same ones CmdStartSkill checks.
    /// </summary>
    private static Dictionary<string, (string Name, ConditionGroup?[] Groups)> ReadRequirements(GameEntity entity, out string? currentId)
    {
        var map = new Dictionary<string, (string Name, ConditionGroup?[] Groups)>(StringComparer.Ordinal);
        string? current = null;

        void Add(string? id, string? name, RecipeCategory? category, bool isCurrent, params ConditionGroup?[] groups)
        {
            if (id == null) return;
            ConditionGroup?[] own = category == null ? [] : [category.DisplayRequirements, category.Requirements];
            if (category != null) map.TryAdd(CategoryKey(category.Id), (category.DisplayName?.Text ?? category.LocalId, own));
            map[id] = (name ?? id, [.. own, .. groups]);
            if (isCurrent) current = id;
        }
        void AddCrafting<TActRec>(IEnumerable<TActRec> recipes, TActRec? creating) where TActRec : class, IActiveCategorizedRecipe
        {
            foreach (var r in recipes)
                Add((r.Recipe as INamespacedObject)?.Id, (r.Recipe as IDescribedObject)?.DisplayName?.Text, r.Category, ReferenceEquals(r, creating), r.Recipe.DisplayRequirements, r.Recipe.Requirements);
        }

        foreach (var comp in entity.Components.Values)
        {
            switch (comp)
            {
                case WoodcuttingActionComponent wc:
                    foreach (var t in wc.Trees.Values) Add(t.Recipe.Id, t.Recipe.DisplayName?.Text, t.Category, wc.IsStarted && wc.CuttingTree == t, t.Recipe.DisplayRequirements, t.Recipe.Requirements);
                    break;
                case MiningActionComponent mn:
                    foreach (var r in mn.Rocks.Values) Add(r.Recipe.Id, r.Recipe.DisplayName?.Text, r.Category, mn.IsStarted && mn.CurrentRock == r, r.Recipe.DisplayRequirements, r.Recipe.Requirements);
                    break;
                case FishingActionComponent fi:
                    foreach (var r in fi.Recipes.Values) Add(r.Recipe.Id, r.Recipe.DisplayName?.Text, r.Location, fi.IsStarted && fi.CurrentRecipe == r, r.Recipe.DisplayRequirements, r.Recipe.Requirements);
                    break;
                case ArtisanActionComponent art: AddCrafting(art.ActiveRecipes.Values, art.IsStarted ? art.CreatingRecipe : null); break;
                case CookingActionComponent ck: AddCrafting(ck.ActiveRecipes.Values, ck.IsStarted ? ck.CreatingRecipe : null); break;
                case FiremakingActionComponent fm: AddCrafting(fm.ActiveRecipes.Values, fm.IsStarted ? fm.CreatingRecipe : null); break;
                case HerbloreActionComponent hb: AddCrafting(hb.ActiveRecipes.Values, hb.IsStarted ? hb.CreatingRecipe : null); break;
                case ThievingActionComponent th:
                    foreach (var r in th.ActiveRecipes.Values)
                        Add(r.Recipe.Id, r.Recipe.DisplayName?.Text, r.Recipe.Category, th.IsStarted && th.CurrentRecipe == r, r.Recipe.DisplayRequirements, r.Recipe.Requirements, r.Recipe.AccessRequirements);
                    break;
                case AgilityActionComponent ag:
                    foreach (var c in ag.Courses.Values) Add(c.Course.Id, c.Course.DisplayName?.Text, c.Course.Location, ag.IsStarted && ag.CurrentCourse == c, c.Course.DisplayRequirements, c.Course.Requirements);
                    break;
                case AstrologyActionComponent ast:
                    foreach (var c in ast.ActiveConstellations.Values)
                        Add(c.Constellation.Id, c.Constellation.DisplayName?.Text, c.Constellation.Category, ast.IsStarted && ast.StudiedConstellation == c, c.Constellation.DisplayRequirements, c.Constellation.Requirements, c.Constellation.SecondaryRequirements);
                    break;
                case HuntingActionComponent hu:
                    foreach (var a in hu.Animals.Values)
                        Add(a.Animal.Id, a.Animal.DisplayName?.Text, a.Animal.Location, hu.IsStarted && hu.CurrentAnimal == a, a.Animal.DisplayRequirements, a.Animal.Requirements);
                    break;
            }
        }
        currentId = current;
        return map;
    }

    /// <summary>An entry and a category may share an id.</summary>
    private static string CategoryKey(string id) => "category " + id;

    private sealed record RequiredGearPlan(string Id, List<GearPlanner.Step> Steps, string? AffectedAction, bool StopsAction);

    private RequiredGearPlan? PlanRequiredGear(ToolbeltComponent toolbelt, Dictionary<string, (string Name, ConditionGroup?[] Groups)> requirements, string? currentId, string targetId)
    {
        if (_bank == null || !requirements.TryGetValue(targetId, out var target)) return null;
        // Almost every locked entry only lacks a level.
        if (!target.Groups.Any(g => g?.Conditions.Any(c => c is ToolbeltItemEquippedCondition && !c.IsMet) == true)) return null;

        var items = new Dictionary<string, Item>(StringComparer.Ordinal);
        List<IReadOnlyList<GearPlanner.Need>> Read(ConditionGroup?[] groups) => groups.Where(g => g != null).Select(g =>
            (IReadOnlyList<GearPlanner.Need>)g!.Conditions.Select(c =>
            {
                if (c is not ToolbeltItemEquippedCondition gear || !ReferenceEquals(gear.Component, toolbelt)) return new GearPlanner.Need(c.IsMet, c.IsOr);
                items[gear.Item.Id] = gear.Item;
                return new GearPlanner.Need(c.IsMet, c.IsOr, gear.Item.Id, gear.Quantity);
            }).ToList()).ToList();
        GearPlanner.Tool? FindTool(string id) =>
            !items.TryGetValue(id, out var item) || !item.Capabilities.TryGet<ToolbeltCapability>(out var tool) ? null
            : new GearPlanner.Tool(tool.FitsInSlot.Id, _bank.Inventory.GetQuantity(item), toolbelt.GetEquippedQuantity(item), tool.CanEquipQuantity, tool.ConsumesOn?.Count > 0, AreConditionsMet(tool.Requirements));

        var slots = EnumerateSkillGearSlots(toolbelt).Where(s => AreConditionsMet(s.Slot.UnlockRequirements))
            .Select(s => new GearPlanner.Slot(s.Slot.Id, s.Slot.FitsType.Id, s.Equipped?.Item.Id)).ToList();
        var steps = GearPlanner.Plan(Read(target.Groups), slots, FindTool);
        if (steps == null) return null;

        bool affects = currentId != null && steps.Any(s => s.ReplacedItemId != null);
        bool stops = affects && !GearPlanner.StaysMet(Read(requirements[currentId!].Groups), steps);
        return new RequiredGearPlan(GearPlanner.Id(steps, affects ? currentId : null, stops), steps, affects ? requirements[currentId!].Name : null, stops);
    }

    private void AddRequiredGear(GameEntity entity, SkillListEntryDto entry)
    {
        if (_boundGame == null || FindSkillGear(entity) is not { } gear) return;
        var requirements = ReadRequirements(entity, out string? currentId);
        foreach (var category in entry.Categories)
        {
            if (category.IsLocked) category.RequiredGear = Build(CategoryKey(category.Id));
            foreach (var recipe in category.Subcategories.SelectMany(s => s.Recipes))
                if (recipe.IsLocked) recipe.RequiredGear = Build(recipe.Id);
        }

        RequiredGearDto? Build(string targetId)
        {
            if (PlanRequiredGear(gear.Toolbelt, requirements, currentId, targetId) is not { } plan) return null;
            return new RequiredGearDto
            {
                PlanId = plan.Id,
                AffectedAction = plan.AffectedAction,
                StopsAction = plan.StopsAction,
                Items = plan.Steps.Select(s =>
                {
                    var (item, old) = (FindItem(_boundGame, s.ItemId), FindItem(_boundGame, s.ReplacedItemId));
                    return new RequiredGearItemDto
                    {
                        Name = SafePlural(item?.DisplayName, 1),
                        IconUrl = item == null ? null : _icons.Register("item_" + item.Id, item.Icon),
                        ReplacedName = old == null ? null : SafePlural(old.DisplayName, 1),
                        ReplacedIconUrl = old == null ? null : _icons.Register("item_" + old.Id, old.Icon)
                    };
                }).ToList()
            };
        }
    }

    private static Item? FindItem(Game game, string? id) =>
        id != null && game.Data.GetDataRegistryOutput<Item>().TryGetObjectById(id, out var item) ? item : null;

    /// <summary>
    /// Puts on what a locked entry or category needs, through the game's own equip step. That step returns nothing and
    /// does nothing when the bank has no room, so every item is counted before and after.
    /// </summary>
    private CommandResult CmdEquipRequired(Game game, string? skillId, string targetId, string? planId)
    {
        bool zh = IsChinese(GetLocale());
        var entity = _skillEntities.FirstOrDefault(e => e.Id == skillId);
        if (_bank == null || entity == null || !IsSkillUnlocked(entity) || FindSkillGear(entity) is not { } gear)
            return CommandResult.Fail(zh ? "找不到項目" : "Entry not found.");
        var plan = PlanRequiredGear(gear.Toolbelt, ReadRequirements(entity, out string? currentId), currentId, targetId);
        if (plan == null || plan.Id != planId)
            return CommandResult.Fail(zh ? "裝備狀態已改變，請再試一次" : "The gear has changed. Please try again.");

        var worn = new List<string>();
        var returned = new List<string>();
        foreach (var step in plan.Steps)
        {
            var item = FindItem(game, step.ItemId);
            var slot = EnumerateSkillGearSlots(gear.Toolbelt).FirstOrDefault(s => s.Slot.Id == step.SlotId);
            if (item == null || slot == null || !item.Capabilities.TryGet<ToolbeltCapability>(out var tool)) return Failed(step.ItemId);
            var old = slot.Equipped?.Item == item ? null : slot.Equipped?.Item;
            if (old?.Id != step.ReplacedItemId) return Failed(SafePlural(item.DisplayName, 1));

            int bank = _bank.Inventory.GetQuantity(item), before = gear.Toolbelt.GetEquippedQuantity(item);
            int amount = tool.CanEquipQuantity ? Math.Min(bank, int.MaxValue - before) : 1;
            int oldWorn = old == null ? 0 : slot.Quantity, oldBank = old == null ? 0 : _bank.Inventory.GetQuantity(old);
            gear.EquipItem(item, amount, slot.Slot);

            bool moved = gear.Toolbelt.GetEquippedQuantity(item) == before + amount && _bank.Inventory.GetQuantity(item) == bank - amount;
            bool oldIsBack = old == null || !gear.Toolbelt.IsItemEquipped(old) && _bank.Inventory.GetQuantity(old) == oldBank + oldWorn;
            if (!moved || !oldIsBack)
            {
                _log($"equip_required: {item.Id} worn {before}->{gear.Toolbelt.GetEquippedQuantity(item)}, bank {bank}->{_bank.Inventory.GetQuantity(item)}; {old?.Id} worn {oldWorn}, bank {oldBank}->{(old == null ? 0 : _bank.Inventory.GetQuantity(old))}");
                return Failed(SafePlural(item.DisplayName, 1));
            }
            worn.Add(SafePlural(item.DisplayName, 1));
            if (old != null) returned.Add(SafePlural(old.DisplayName, 1));
        }

        string message = zh ? $"已裝備：{string.Join("、", worn)}" : $"Equipped: {string.Join(", ", worn)}";
        if (returned.Count > 0) message += zh ? $"，已放回倉庫：{string.Join("、", returned)}" : $". Back in the bank: {string.Join(", ", returned)}";
        return CommandResult.Success(message);

        CommandResult Failed(string name)
        {
            string done = worn.Count == 0 ? "" : zh ? $"已裝備：{string.Join("、", worn)}。" : $"Equipped: {string.Join(", ", worn)}. ";
            return CommandResult.Fail(done + (zh ? $"無法裝備{name}，請確認倉庫有空位。" : $"Could not equip {name}. Check that the bank has room."));
        }
    }

    /// <summary>The item id is what the player saw in the slot. It may have been swapped or used up since.</summary>
    private CommandResult CmdSkillUnequip(string? skillId, string? slotId, string? itemId)
    {
        if (FindSkillGearSlot(skillId, slotId) is not { } found) return CommandResult.Fail("Slot not found.");
        var item = found.Slot.Equipped?.Item;
        if (item == null || item.Id != itemId) return CommandResult.Fail("Item is not equipped.");
        found.Gear.UnequipSlot(found.Slot.Slot);
        return UnequipResult(item, found.Slot.Equipped == null);
    }

    private CommandResult CmdSwapLoadout(string? loadoutId)
    {
        if (_combat == null || string.IsNullOrEmpty(loadoutId)) return CommandResult.Fail("Invalid loadout.");
        var slot = _combat.Loadouts.LoadoutDisplayOrder.FirstOrDefault(l => l.Data.Id == loadoutId);
        if (slot == null) return CommandResult.Fail("Loadout not found.");
        if (!AreConditionsMet(slot.Data.UnlockRequirements)) return CommandResult.Fail("Loadout is locked.");
        _combat.Loadouts.SwapToLoadout(slot.Data);
        return CommandResult.Success($"Switched to {slot.Data.DisplayName?.Text}.");
    }

    private CommandResult CmdToggleBuff(string? buffType, string? buffId)
    {
        if (_combat == null || string.IsNullOrEmpty(buffId)) return CommandResult.Fail("Invalid buff.");
        switch (buffType)
        {
            case "prayer":
                var ap = _combat.Prayer.ActivePrayers.Values.FirstOrDefault(p => p.Data.Id == buffId);
                if (ap == null) return CommandResult.Fail("Prayer not found.");
                if (!AreConditionsMet(ap.UnlockRequirements)) return CommandResult.Fail("Prayer is locked.");
                _combat.Prayer.TogglePrayer(ap.Data);
                return CommandResult.Success($"Toggled {ap.DisplayName?.Text}.");
            case "spell":
                var sp = _combat.MagicSpells.ActiveSpells.Values.FirstOrDefault(s => s.Data.Id == buffId);
                if (sp == null) return CommandResult.Fail("Spell not found.");
                if (!sp.IsAvailable) return CommandResult.Fail("Spell is unavailable.");
                sp.Select();
                return CommandResult.Success($"Selected {sp.Data.DisplayName?.Text}.");
            case "imbuement":
                var im = _combat.MagicSpells.ActiveImbuements.Values.FirstOrDefault(i => i.Data.Id == buffId);
                if (im == null) return CommandResult.Fail("Imbuement not found.");
                if (!im.IsAvailable) return CommandResult.Fail("Imbuement is unavailable.");
                im.Toggle();
                return CommandResult.Success($"Toggled {im.Data.DisplayName?.Text}.");
            default:
                return CommandResult.Fail("Unsupported buff type.");
        }
    }

    private CommandResult CmdSlayerAction(string? masterId, string? action)
    {
        if (_slayer == null || _combat == null || string.IsNullOrEmpty(masterId))
            return CommandResult.Fail("Slayer unavailable.");
        var master = _slayer.Tasks.ActiveMasters.Values.FirstOrDefault(m => m.Data.Id == masterId);
        if (master == null) return CommandResult.Fail("Slayer master not found.");
        if (!AreConditionsMet(master.Data.UnlockRequirements)) return CommandResult.Fail("Slayer master is locked.");

        switch (action)
        {
            case "get": master.StartInitialTask(); return CommandResult.Success("New task assigned.");
            case "reroll": master.RerollTask(); return CommandResult.Success("Task rerolled.");
            case "extend": master.ExtendTask(); return CommandResult.Success("Task extended.");
            case "toggle_auto":
                master.AutoSlayerEnabled = !master.AutoSlayerEnabled;
                return CommandResult.Success(master.AutoSlayerEnabled ? "Auto Slayer ON" : "Auto Slayer OFF");
            case "fight":
                if (master.CurrentTask == null) return CommandResult.Fail("No active task.");
                var area = master.GetCurrentTaskArea(master.CurrentTask);
                if (area == null) return CommandResult.Fail("Task area not found.");
                _combat.Areas.SelectEnemy(area, master.CurrentTask);
                return CommandResult.Success($"Fighting {master.CurrentTask.DisplayName?.Text}.");
            default: return CommandResult.Fail("Invalid slayer action.");
        }
    }

    private CommandResult CmdFarmHarvestAll()
    {
        if (_farming == null) return CommandResult.Fail("Farming unavailable.");
        if (!IsSkillUnlocked(_farming)) return CommandResult.Fail("Skill is locked.");
        bool zh = IsChinese(GetLocale());
        int count = 0, left = 0;
        foreach (var plot in _farming.Passive.ActivePlots.Values.ToList())
        {
            if (!plot.IsPurchased || !plot.CanHarvest) continue;
            // The game leaves the crop standing when the bank has no room for it.
            bool harvested = false;
            void OnHarvested(object? sender, FarmingRecipeHarvestedEventArgs e) => harvested = true;
            plot.RecipeHarvested += OnHarvested;
            try { plot.Harvest(); }
            finally { plot.RecipeHarvested -= OnHarvested; }
            if (harvested) count++; else left++;
        }
        if (left > 0)
            return CommandResult.Fail(zh ? $"倉庫空間不足：已收穫田地 ×{count}，剩餘 ×{left}" : $"Bank is full: harvested {count}, {left} left.");
        return CommandResult.Success(zh ? $"已收穫田地 ×{count}" : $"Harvested {count} plot(s).");
    }

    /// <summary>Watering is free in the game, so nothing is spent here.</summary>
    private CommandResult CmdFarmWaterAll()
    {
        if (_farming == null) return CommandResult.Fail("Farming unavailable.");
        if (!IsSkillUnlocked(_farming)) return CommandResult.Fail("Skill is locked.");
        bool zh = IsChinese(GetLocale());
        int count = 0;
        foreach (var plot in _farming.Passive.ActivePlots.Values.ToList())
        {
            if (!plot.CanWater) continue;
            plot.Water();
            count++;
        }
        if (count == 0) return CommandResult.Success(zh ? "目前沒有可澆水的田地" : "No plot can be watered now.");
        return CommandResult.Success(zh ? $"已澆水的田地 ×{count}" : $"Watered {count} plot(s).");
    }

    private CommandResult CmdRanchPetAll()
    {
        if (_ranching == null) return CommandResult.Fail("Ranching unavailable.");
        if (!IsSkillUnlocked(_ranching)) return CommandResult.Fail("Skill is locked.");
        bool zh = IsChinese(GetLocale());
        int count = _ranching.Passive.GetAnimalsRequiringPets();
        if (count == 0) return CommandResult.Success(zh ? "目前沒有動物想被撫摸" : "No animal wants to be petted.");
        _ranching.Passive.PetAllAnimals();
        return CommandResult.Success(zh ? $"已撫摸動物 ×{count}" : $"Petted {count} animal(s).");
    }

    private CommandResult CmdRanchRepairCritical(string? planId)
    {
        if (_ranching == null) return CommandResult.Fail("Ranching unavailable.");
        if (!IsSkillUnlocked(_ranching)) return CommandResult.Fail("Skill is locked.");
        bool zh = IsChinese(GetLocale());
        var plan = BuildRepair(out var enclosures, out var cost);
        if (plan == null) return CommandResult.Fail(zh ? "目前沒有需要修理的圍欄" : "No enclosure needs a repair yet.");
        if (plan.PlanId != planId)
            return CommandResult.Fail(zh ? "圍欄狀況或費用已改變，請重新確認" : "The enclosures or costs changed. Please check again.");
        // Everything together must be affordable first, so it never pays for some and then runs out.
        if (!plan.CanAfford || cost.Validate() != InventoryWalletTransactionResult.Success)
            return CommandResult.Fail(zh ? "資源不足，沒有修理也沒有扣除資源" : "Not enough resources. Nothing was repaired or spent.");
        foreach (var enclosure in enclosures) enclosure.Repair();
        int done = enclosures.Count(e => e.Maintenance >= 1.0);
        return done == enclosures.Count
            ? CommandResult.Success(zh ? $"已修理圍欄 ×{done}" : $"Repaired {done} enclosure(s).")
            : CommandResult.Fail(zh ? $"圍欄只修好 {done}/{enclosures.Count}，請在遊戲中確認" : $"Repaired only {done} of {enclosures.Count}. Please check in the game.");
    }

    /// <summary>Every enclosure worth repairing, or only the critical ones when there is not enough for all.</summary>
    private RepairPlanDto? BuildRepair(out List<ActiveRanchingEnclosure> enclosures, out InventoryWalletTransaction cost)
    {
        var all = BuildRepair(RepairPlanner.IsWorthRepairing, out enclosures, out cost);
        if (all is null or { CanAfford: true }) return all;
        var critical = BuildRepair(RepairPlanner.IsCritical, out var criticalEnclosures, out var criticalCost);
        if (critical == null) return all;
        (enclosures, cost) = (criticalEnclosures, criticalCost);
        return critical;
    }

    /// <param name="cost">All repairs as one transaction, to check that the whole plan can be paid. Never executed.</param>
    private RepairPlanDto? BuildRepair(Func<double, bool> include, out List<ActiveRanchingEnclosure> enclosures, out InventoryWalletTransaction cost)
    {
        var ranch = _ranching!.Passive;
        enclosures = new List<ActiveRanchingEnclosure>();
        cost = new InventoryWalletTransaction(ranch.Inventory, ranch.Wallet);
        var targets = new List<(string, RepairTargetDto)>();
        var costs = new List<IngredientCostDto>();
        foreach (var land in ranch.ActiveLand.Values)
        {
            // An enclosure without animals does not wear down and nothing in it suffers.
            if (!land.IsPurchased || land.ActiveEnclosure is not { ActiveAnimals.Count: > 0 } enclosure) continue;
            if (!include(enclosure.Maintenance)) continue;
            enclosures.Add(enclosure);
            targets.Add((land.Land.Id, new RepairTargetDto
            {
                Name = enclosure.CurrentEnclosure.DisplayName?.Text ?? "",
                LandName = land.Land.DisplayName?.Text ?? "",
                Maintenance = enclosure.Maintenance
            }));

            var single = ranch.GetRepairCostsTransaction(enclosure.CurrentEnclosure.Costs, enclosure.Maintenance);
            foreach (var item in single.Items.Removals)
            {
                cost.Items.Remove(item.Item, item.Quantity);
                costs.Add(new IngredientCostDto
                {
                    Id = item.Item.Id,
                    Name = SafePlural(item.Item.DisplayName, item.Quantity),
                    IconUrl = _icons.Register("item_" + item.Item.Id, item.Item.Icon),
                    Required = item.Quantity,
                    Available = GetItemQty(item.Item)
                });
            }
            foreach (var (currency, change) in single.Currencies.TotalCurrency)
            {
                cost.Currencies.Remove(currency, -change);
                costs.Add(new IngredientCostDto
                {
                    Id = currency.Id,
                    Name = currency.DisplayName?.Text ?? currency.LocalId,
                    IconUrl = _icons.Register("cur_" + currency.Id, currency.Icon),
                    Required = -change,
                    Available = ranch.Wallet.GetQuantity(currency),
                    IsCurrency = true
                });
            }
        }
        return RepairPlanner.Build(targets, costs);
    }

    private CommandResult CmdFarmPlotAction(string? plotId, string op)
    {
        if (_farming == null || string.IsNullOrEmpty(plotId)) return CommandResult.Fail("Plot not found.");
        if (!IsSkillUnlocked(_farming)) return CommandResult.Fail("Skill is locked.");
        var plot = _farming.Passive.ActivePlots.Values.FirstOrDefault(p => p.Plot.Id == plotId);
        if (plot == null) return CommandResult.Fail("Plot not found.");
        bool zh = IsChinese(GetLocale());
        switch (op)
        {
            case "harvest": if (!plot.CanHarvest) return CommandResult.Fail("Nothing ready to harvest."); plot.Harvest(); return CommandResult.Success("Harvested.");
            case "water": if (!plot.CanWater) return CommandResult.Fail(zh ? "目前不能澆水" : "Cannot water."); plot.Water(); return CommandResult.Success(zh ? "已澆水" : "Watered.");
            case "buy": if (plot.IsPurchased) return CommandResult.Fail("Already purchased."); plot.Purchase(); return CommandResult.Success("Plot purchased.");
            default: return CommandResult.Fail("Invalid plot action.");
        }
    }

    private CommandResult CmdFarmPlant(string? plotId, string? recipeId, string? compostId)
    {
        if (_farming == null || string.IsNullOrEmpty(plotId) || string.IsNullOrEmpty(recipeId))
            return CommandResult.Fail("Invalid plant request.");
        if (!IsSkillUnlocked(_farming)) return CommandResult.Fail("Skill is locked.");
        bool zh = IsChinese(GetLocale());
        var plot = _farming.Passive.ActivePlots.Values.FirstOrDefault(p => p.Plot.Id == plotId);
        if (plot == null) return CommandResult.Fail("Plot not found.");
        if (!plot.State.CanPlant) return CommandResult.Fail(zh ? "田地不是空的" : "The plot is not empty.");
        var cat = _farming.Passive.ActiveCategories.Values.FirstOrDefault(c => c.Data == plot.Plot.Category);
        var recipe = cat?.Recipes.FirstOrDefault(r => r.Id == recipeId);
        if (recipe == null) return CommandResult.Fail("Seed recipe not found.");
        if (!AreConditionsMet(recipe.Requirements)) return CommandResult.Fail("Seed is locked.");

        // Compost is used up at once, so only spend it when the seeds are there. The chance to keep it depends on the seed.
        plot.SelectRecipe(recipe);
        if (!plot.CanAffordSelectedRecipe()) return CommandResult.Fail(zh ? "種子不足，物品未使用" : "Not enough seeds. Nothing was used.");
        if (!string.IsNullOrEmpty(compostId) && ApplyCompost(plot, compostId, zh) is { } problem) return CommandResult.Fail(problem);
        plot.Plant();
        string name = recipe.DisplayName?.Text ?? recipe.LocalId;
        return plot.PlantedRecipe == null
            ? CommandResult.Fail(zh ? $"無法種植{name}" : $"Could not plant {name}.")
            : CommandResult.Success(zh ? $"已種植 {name}" : $"Planted {name}.");
    }

    private CommandResult CmdFarmCompost(string? plotId, string? compostId)
    {
        if (_farming == null || string.IsNullOrEmpty(plotId) || string.IsNullOrEmpty(compostId)) return CommandResult.Fail("Invalid compost request.");
        if (!IsSkillUnlocked(_farming)) return CommandResult.Fail("Skill is locked.");
        bool zh = IsChinese(GetLocale());
        var plot = _farming.Passive.ActivePlots.Values.FirstOrDefault(p => p.Plot.Id == plotId);
        if (plot == null) return CommandResult.Fail("Plot not found.");
        if (ApplyCompost(plot, compostId, zh) is { } problem) return CommandResult.Fail(problem);
        string name = SafePlural(plot.CurrentCompost!.Value.Item1.DisplayName, 1);
        return CommandResult.Success(zh ? $"已施肥：{name}" : $"Applied {name}.");
    }

    private static bool CanTakeCompost(ActiveFarmingPlot plot) =>
        plot.State.CanCompost && plot.Plot.Category.CanCompost && !plot.CurrentCompost.HasValue;

    /// <summary>Uses one compost on an empty plot, as the game's own button does. Returns what went wrong, or null.</summary>
    private string? ApplyCompost(ActiveFarmingPlot plot, string compostId, bool zh)
    {
        if (!CanTakeCompost(plot)) return zh ? "這塊田地目前不能施肥" : "This plot cannot take compost now.";
        var compost = _farming!.Passive.CompostItems.FirstOrDefault(i => i.Id == compostId);
        if (compost == null) return "Compost not found.";
        if (GetItemQty(compost) < 1) return zh ? "堆肥不足，物品未使用" : "Not enough compost. Nothing was used.";
        plot.SelectCompost(compost);
        plot.Compost();
        return plot.CurrentCompost.HasValue ? null : zh ? "無法施肥" : "Could not apply the compost.";
    }

    private CommandResult CmdSellItem(Game game, string? itemId, int quantity)
    {
        if (_bank == null || string.IsNullOrEmpty(itemId) || quantity <= 0)
            return CommandResult.Fail("Invalid sell request.");
        var stack = _bank.Inventory.Stacks.FirstOrDefault(s => s.Item != null && s.Item.Id == itemId);
        if (stack?.Item == null || stack.Quantity <= 0) return CommandResult.Fail("Item not in bank.");
        if (stack.IsLocked) return CommandResult.Fail("Item is locked in bank.");

        int sellQty = Math.Min(quantity, stack.Quantity);
        var stats = _bank.ItemSales.GetItemStats(stack.Item);
        long total = 0;
        try
        {
            total = stats.PricePerItem.Value * sellQty;
            _bank.ItemSales.SellItem(stack.Item, stats, sellQty);
        }
        finally { stats.Destroy(); }

        string name = SafePlural(stack.Item.DisplayName, sellQty);
        bool zh = IsChinese(GetLocale());
        string msg = zh
            ? $"已出售 {name} ×{sellQty:N0}（+{total:N0} 金幣）"
            : $"Sold {sellQty:N0} {name} (+{total:N0} GP)";
        return CommandResult.Success(msg);
    }

    private Item? FindBankItem(string? itemId) =>
        string.IsNullOrEmpty(itemId) ? null : _bank?.Inventory.Stacks.FirstOrDefault(s => s.Quantity > 0 && s.Item?.Id == itemId)?.Item;

    // As in the game, a locked item can be opened, buried and upgraded: the lock only prevents selling.

    /// <summary>The game rolls the contents and swaps them for the opened items in one step. What does not fit stays closed.</summary>
    private CommandResult CmdOpenItem(string? itemId, int quantity)
    {
        bool zh = IsChinese(GetLocale());
        if (quantity <= 0) return CommandResult.Fail("Invalid quantity.");
        if (FindBankItem(itemId) is not { } item) return CommandResult.Fail(zh ? "倉庫沒有這個物品" : "Item not in bank.");
        if (!item.Capabilities.TryGet<OpenableCapability>(out var openable) || openable == null) return CommandResult.Fail("Item cannot be opened.");
        if (!AreConditionsMet(openable.Requirements)) return CommandResult.Fail(zh ? "尚未達成開啟條件" : "Requirements not met.");

        quantity = Math.Min(quantity, _bank!.Inventory.GetQuantity(item));
        var found = new Dictionary<string, ItemFoundDto>(StringComparer.Ordinal);
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        var outcome = ItemOpening.Run(quantity, batch =>
        {
            var opened = _bank.ItemOpening.OpenItem(item, batch);
            foreach (var drop in opened.Drops)
            {
                if (!found.TryGetValue(drop.Item.Id, out var entry))
                    found[drop.Item.Id] = entry = new ItemFoundDto { IconUrl = _icons.Register("item_" + drop.Item.Id, drop.Item.Icon), Name = SafePlural(drop.Item.DisplayName, 1) };
                entry.Quantity += drop.Quantity;
                entry.IsNew |= drop.NewItem;
            }
            return (opened.Count, opened.WasStopped);
        }, () => System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds >= ItemOpening.TimeBudgetMs);

        string name = SafePlural(item.DisplayName, Math.Max(1, outcome.Opened));
        if (outcome.Opened == 0)
            return CommandResult.Fail(outcome.IsBankFull
                ? (zh ? "倉庫空間不足，未開啟" : "Not enough bank space. Nothing was opened.")
                : (zh ? $"無法開啟{name}" : $"Could not open {name}."));
        return CommandResult.Success(zh ? $"已開啟 {name} ×{outcome.Opened:N0}" : $"Opened {outcome.Opened:N0} {name}", new ItemOpenResultDto
        {
            Name = name,
            Opened = outcome.Opened,
            Requested = quantity,
            IsBankFull = outcome.IsBankFull,
            Found = found.Values.ToList()
        });
    }

    private CommandResult CmdBuryItem(string? itemId, int quantity)
    {
        bool zh = IsChinese(GetLocale());
        if (quantity <= 0) return CommandResult.Fail("Invalid quantity.");
        if (FindBankItem(itemId) is not { } item) return CommandResult.Fail(zh ? "倉庫沒有這個物品" : "Item not in bank.");
        if (!item.Capabilities.TryGet<BuryCapability>(out var bury) || bury == null) return CommandResult.Fail("Item cannot be buried.");

        quantity = Math.Min(quantity, _bank!.Inventory.GetQuantity(item));
        var stats = _bank.ItemBurying.GetItemStats(item);
        try
        {
            long gain = stats.RewardPerBury.Value * quantity;
            // The game counts the burial in its statistics even when the exchange fails, so check first.
            var check = new InventoryWalletTransaction(_bank.Inventory, _bank.Wallet);
            check.Items.Remove(item, quantity);
            check.Currencies.Add(new CurrencyQuantity(bury.CurrencyGain.Currency, gain));
            var outcome = check.Validate();
            if (outcome != InventoryWalletTransactionResult.Success) return CommandResult.Fail(DescribeUseFailure(outcome, zh));
            _bank.ItemBurying.BuryItem(item, stats, quantity);
            string name = SafePlural(item.DisplayName, quantity), currency = bury.CurrencyGain.Currency.DisplayName?.Text ?? "";
            return CommandResult.Success(zh ? $"已埋葬 {name} ×{quantity:N0}（+{gain:N0} {currency}）" : $"Buried {quantity:N0} {name} (+{gain:N0} {currency})");
        }
        finally { stats.Destroy(); }
    }

    private CommandResult CmdUpgradeItem(string? itemId, string? upgradeId, int times)
    {
        bool zh = IsChinese(GetLocale());
        if (times <= 0) return CommandResult.Fail("Invalid quantity.");
        if (FindBankItem(itemId) is not { } item) return CommandResult.Fail(zh ? "倉庫沒有這個物品" : "Item not in bank.");
        var upgrade = _bank!.ItemUpgrading.GetUpgradesForItem(item).FirstOrDefault(u => u.Id == upgradeId);
        if (upgrade == null || !AreConditionsMet(upgrade.DisplayRequirements)) return CommandResult.Fail("Upgrade not found.");
        if (!AreConditionsMet(upgrade.Requirements)) return CommandResult.Fail(zh ? "尚未達成升級條件" : "Requirements not met.");
        if (times > MaxUpgradeTimes(upgrade)) return CommandResult.Fail(DescribeUseFailure(InventoryWalletTransactionResult.CantAffordItems, zh));

        int gained = times * upgrade.QuantityPerUpgrade;
        // The game counts the upgrade in its statistics even when the exchange fails, so check first.
        var check = _bank.ItemUpgrading.GetUpgradeCosts(upgrade, times);
        check.Items.Add(upgrade.UpgradedItem, gained);
        var outcome = check.Validate();
        if (outcome != InventoryWalletTransactionResult.Success) return CommandResult.Fail(DescribeUseFailure(outcome, zh));
        if (!_bank.ItemUpgrading.ExecuteUpgrade(upgrade, times)) return CommandResult.Fail(zh ? "升級失敗" : "Upgrade failed.");
        string name = SafePlural(upgrade.UpgradedItem.DisplayName, gained);
        return CommandResult.Success(zh ? $"已升級為 {name} ×{gained:N0}" : $"Upgraded into {gained:N0} {name}");
    }

    private static string DescribeUseFailure(InventoryWalletTransactionResult outcome, bool zh) => outcome switch
    {
        InventoryWalletTransactionResult.CantAffordItems => zh ? "材料不足，物品未使用" : "Not enough materials. Nothing was used.",
        InventoryWalletTransactionResult.CantAffordCurrencies => zh ? "貨幣不足，物品未使用" : "Not enough currency. Nothing was used.",
        InventoryWalletTransactionResult.NotEnoughInventorySpace => zh ? "倉庫空間不足，物品未使用" : "Not enough bank space. Nothing was used.",
        InventoryWalletTransactionResult.NotEnoughCurrencySpace => zh ? "貨幣已達持有上限，物品未使用" : "Currency limit reached. Nothing was used.",
        _ => zh ? "無法使用，物品未消耗" : "Could not use the item. Nothing was used."
    };

    private CommandResult CmdBuyShop(string? purchaseId, int quantity)
    {
        if (_shop == null || string.IsNullOrEmpty(purchaseId) || quantity <= 0)
            return CommandResult.Fail("Invalid purchase request.");
        var purchase = _shop.Shop.Purchases.FirstOrDefault(p => p.Id == purchaseId);
        if (purchase == null) return CommandResult.Fail("Shop item not found.");
        if (!AreConditionsMet(purchase.Category?.Requirements) || !AreConditionsMet(purchase.Requirements))
            return CommandResult.Fail("Shop item is locked.");

        int capped = _shop.Shop.CapPurchaseQuantity(purchase, quantity);
        if (capped <= 0) return CommandResult.Fail("Purchase limit reached.");
        bool zh = IsChinese(GetLocale());
        // CapPurchaseQuantity only applies the buy limit; affordability and bank space are decided here.
        var outcome = _shop.Shop.ProcessPurchase(purchase, capped);
        if (outcome != InventoryWalletTransactionResult.Success)
            return CommandResult.Fail(DescribePurchaseFailure(outcome, zh));

        string name = purchase.DisplayName?.Text ?? purchase.LocalId;
        string msg = zh ? $"已購買 {name} ×{capped:N0}" : $"Bought {capped:N0} {name}";
        return CommandResult.Success(msg);
    }

    private static string DescribePurchaseFailure(InventoryWalletTransactionResult outcome, bool zh) => outcome switch
    {
        InventoryWalletTransactionResult.CantAffordItems => zh ? "材料不足，未購買" : "Not enough materials.",
        InventoryWalletTransactionResult.CantAffordCurrencies => zh ? "貨幣不足，未購買" : "Not enough currency.",
        InventoryWalletTransactionResult.NotEnoughInventorySpace => zh ? "倉庫空間不足，未購買" : "Not enough bank space.",
        InventoryWalletTransactionResult.NotEnoughCurrencySpace => zh ? "貨幣已達持有上限，未購買" : "Currency limit reached.",
        InventoryWalletTransactionResult.RequirementsNotMet => zh ? "尚未達成購買條件" : "Requirements not met.",
        _ => zh ? "購買失敗" : "Purchase failed."
    };

    private CommandResult CmdQuestAccept(string? questId)
    {
        if (_quests == null || string.IsNullOrEmpty(questId)) return CommandResult.Fail("Quest not found.");
        var q = _quests.Quests.ActiveQuests.Values.FirstOrDefault(x => x.Data.Id == questId);
        if (q == null || !q.IsUnlocked) return CommandResult.Fail("Quest is locked.");
        q.Start();
        return CommandResult.Success($"Accepted {q.DisplayName?.Text}.");
    }

    private CommandResult CmdQuestClaim(string? questId)
    {
        if (_quests == null || string.IsNullOrEmpty(questId)) return CommandResult.Fail("Quest not found.");
        var q = _quests.Quests.ActiveQuests.Values.FirstOrDefault(x => x.Data.Id == questId);
        if (q == null || q.State != QuestState.Completed) return CommandResult.Fail("Quest not claimable.");
        bool ok = _quests.Quests.ClaimRewards(q);
        return ok ? CommandResult.Success($"Claimed {q.DisplayName?.Text}.") : CommandResult.Fail("Could not claim rewards (bank full?).");
    }

    private CommandResult CmdQuestDeliver(string? questId, string? taskId)
    {
        if (_quests == null || string.IsNullOrEmpty(questId) || string.IsNullOrEmpty(taskId))
            return CommandResult.Fail("Task not found.");
        var q = _quests.Quests.ActiveQuests.Values.FirstOrDefault(x => x.Data.Id == questId);
        var task = q?.ActiveSteps.SelectMany(s => s.ActiveTasks).FirstOrDefault(t => t.Id == taskId);
        if (task == null) return CommandResult.Fail("Task not found.");
        // The game takes the items again when asked twice; its own button is off once they are handed in.
        if (task.State != QuestStepState.Active || task.CostsMet) return CommandResult.Fail("Nothing to hand in.");
        bool ok = _quests.Quests.ExecuteTaskCosts(task);
        return ok ? CommandResult.Success("Items delivered.") : CommandResult.Fail("Missing required items.");
    }

    private CommandResult CmdQuestConfirm(string? questId, string? taskId)
    {
        if (_quests == null || string.IsNullOrEmpty(questId) || string.IsNullOrEmpty(taskId))
            return CommandResult.Fail("Task not found.");
        var q = _quests.Quests.ActiveQuests.Values.FirstOrDefault(x => x.Data.Id == questId);
        var task = q?.ActiveSteps.SelectMany(s => s.ActiveTasks).FirstOrDefault(t => t.Id == taskId);
        if (task == null) return CommandResult.Fail("Task not found.");
        if (task.State != QuestStepState.Active) return CommandResult.Fail("Task is not active.");
        task.ConfirmConditionGoals();
        if (!task.ConditionGoalsConfirmed) return CommandResult.Fail("Requirements not met.");
        return CommandResult.Success("Task confirmed.");
    }

    private CommandResult CmdGainsWindow(int windowMinutes)
    {
        _config.Update(c => c.GainsWindowMinutes = Math.Clamp(windowMinutes, 1, 1440));
        return CommandResult.Success("Updated gains window.");
    }

    private CommandResult CmdGainsReset()
    {
        _gains.Reset();
        return CommandResult.Success("Gains tracker reset.");
    }

    private CommandResult CmdExtraLevel(int level, bool confirmed)
    {
        var result = ExtraContent.SetLevel(_config, level, confirmed, IsChinese(GetLocale()));
        // Do not wait for the next tick: from here on the game alone decides when to eat.
        if (result.Ok && level < ExtraContent.Features && _boundGame != null) _autoEat.Restore(_boundGame);
        return result;
    }

    // ---- Snapshot helpers ----

    /// <summary>
    /// The rates in the game's footer: everything recorded in the period chosen there, as an hourly rate.
    /// </summary>
    private TrackerDto? BuildTracker(Game game)
    {
        if (game.ActionManager.ActiveActions.Select(a => a.Entity).OfType<ITrackedEntity>().FirstOrDefault()?.Tracker is not { } tracker) return null;
        var period = tracker.Periods[Math.Clamp(tracker.SelectedPeriodIndex, 0, tracker.Periods.Count - 1)];
        var dto = new TrackerDto { PeriodMinutes = (int)Math.Round(period.CycleDuration / 60_000) };
        double hours = period.Items.RecordedCount * period.SamplePeriod / 3_600_000;
        if (hours <= 0) return dto;

        foreach (var (item, samples) in period.Items)
            dto.Rates.Add(new TrackerRateDto
            {
                Id = item.Id,
                Name = SafePlural(item.DisplayName, 1),
                IconUrl = _icons.Register("item_" + item.Id, item.Icon),
                PerHour = samples.Total / hours
            });
        foreach (var (currency, samples) in period.Currencies)
            dto.Rates.Add(new TrackerRateDto
            {
                Id = currency.Id,
                Name = currency.DisplayName?.Text ?? currency.LocalId,
                IconUrl = _icons.Register("currency_" + currency.Id, currency.Icon),
                PerHour = samples.Total / hours
            });
        dto.Rates = dto.Rates.Where(r => r.PerHour != 0).OrderByDescending(r => r.PerHour > 0).ToList();
        return dto;
    }

    private void BuildAlerts(RemoteSnapshot snap, bool zh)
    {
        if (snap.Combat is { IsFighting: true } c)
        {
            if (c.SelectedFood == null || c.SelectedFood.Quantity <= 0)
                snap.Alerts.Add(new AlertDto { Id = "no_food", Severity = "danger", Title = zh ? "食物已耗盡" : "Out of food", Detail = zh ? "戰鬥中沒有可用食物" : "No food equipped during combat", ActionTab = "combat" });
            else if (c.SelectedFood.Quantity < 10 && !HasFoodToSwitchTo(_combat!.Food))
                snap.Alerts.Add(new AlertDto { Id = "low_food", Severity = "warn", Title = zh ? "食物數量偏低" : "Low food", Detail = $"{c.SelectedFood.Name} ×{c.SelectedFood.Quantity}", ActionTab = "combat" });
            if (c.CanBeOneShot)
                snap.Alerts.Add(new AlertDto { Id = "oneshot", Severity = "danger", Title = zh ? "單擊致死警告" : "One-shot risk", Detail = zh ? $"敵人最大傷害 {c.EnemyMaxHitInclCrit} ≥ 最大血量 {c.PlayerMaxHp}" : $"Enemy hit {c.EnemyMaxHitInclCrit} ≥ Max HP {c.PlayerMaxHp}", ActionTab = "combat" });
        }

        if (snap.ActiveActivities.Count == 0 && snap.Alerts.All(a => a.Id != "food_stop"))
            snap.Alerts.Add(new AlertDto { Id = "idle", Severity = "warn", Title = zh ? "角色目前閒置" : "Character is idle", Detail = zh ? "前往技能或戰鬥開始活動" : "Start a skill or fight", ActionTab = "skills" });

        if (snap.BankSummary.MaxSlots > 0 && snap.BankSummary.UsedSlots >= snap.BankSummary.MaxSlots)
            snap.Alerts.Add(new AlertDto { Id = "bank_full", Severity = "danger", Title = zh ? "倉庫已滿" : "Bank is full", Detail = $"{snap.BankSummary.UsedSlots}/{snap.BankSummary.MaxSlots}", ActionTab = "hub" });

        if (snap.FarmingSummary.ReadyCount > 0)
            snap.Alerts.Add(new AlertDto { Id = "crops_ready", Severity = "info", Title = zh ? $"可收穫的田地 ×{snap.FarmingSummary.ReadyCount}" : $"{snap.FarmingSummary.ReadyCount} plots ready", Detail = zh ? "點擊全部收穫" : "Tap to harvest all", ActionTab = "skills", ActionCommand = "farm_harvest_all" });
    }

    private void BuildActiveActivities(Game game, List<ActiveActivityDto> list)
    {
        foreach (var act in game.ActionManager.ActiveActions)
        {
            if (act is CombatActionComponent && _combat != null)
            {
                var enemy = _combat.Enemy.Enemy ?? _combat.Areas.SelectedEnemy;
                list.Add(new ActiveActivityDto
                {
                    Kind = "combat",
                    EntityId = _combat.Id,
                    EntityName = _combat.DisplayName?.Text ?? "Combat",
                    TargetId = enemy?.Id ?? "",
                    TargetName = enemy?.DisplayName?.Text ?? "",
                    IconUrl = enemy != null ? RegisterEnemyIcon(enemy) : null,
                    Progress = 0
                });
                continue;
            }

            var entity = act.Entity;
            var xp = (entity as ILeveledEntity<ExperienceComponent>)?.Experience;
            int level = xp?.Level ?? 0;
            int levelCap = xp?.LevelCap ?? 99;
            double levelProgress = ComputeLevelProgress(xp);
            long xpToNext = ComputeXpToNext(xp);
            bool atCap = xp?.IsAtLevelCap ?? false;
            double progress = act.ActionTimer?.Progress ?? 0;
            double waitSec = (act.ActionTimer?.WaitTime ?? 0) / 1000.0;
            double remSec = Math.Max(0, waitSec * (1.0 - progress));
            var desc = act.CurrentDescription;
            RecipeCountInfoDto? itemInfo = BuildActiveSkillItemInfo(act);

            list.Add(new ActiveActivityDto
            {
                Kind = "skill",
                EntityId = entity.Id,
                EntityName = entity.DisplayName?.Text ?? entity.LocalId,
                TargetId = desc?.Id ?? "",
                TargetName = desc?.DisplayName?.Text ?? "",
                IsSilhouette = act is HuntingActionComponent { CurrentAnimal: { } hunted } && !IsAnimalDiscovered(hunted),
                IconUrl = _icons.Register("act_" + entity.Id + "_" + (desc?.Id ?? ""), desc?.Icon, ActiveSkillStandIns(act, entity)),
                Level = level,
                LevelCap = levelCap,
                LevelProgress = levelProgress,
                XpToNext = xpToNext,
                IsAtLevelCap = atCap,
                Xp = (long)Math.Floor(xp?.Xp ?? 0),
                NextLevelXp = NextLevelXp(xp),
                Progress = Math.Clamp(progress, 0, 1),
                RemainingSeconds = Math.Round(remSec, 1),
                IntervalSeconds = Math.Round(waitSec, 2),
                ItemInfo = itemInfo
            });
        }
    }

    private RecipeCountInfoDto? BuildActiveSkillItemInfo(ActionComponent act)
    {
        if (_bank == null) return null;
        bool zh = IsChinese(GetLocale());
        return act switch
        {
            WoodcuttingActionComponent wc when wc.CuttingTree != null =>
                new RecipeCountInfoDto { Owned = GetItemQty(wc.CuttingTree.Recipe.Product?.Item) },
            MiningActionComponent mn when mn.CurrentRock != null =>
                new RecipeCountInfoDto { Owned = GetItemQty(mn.CurrentRock.Recipe.Product?.Item) },
            FishingActionComponent fi when fi.CurrentRecipe != null =>
                BuildFishingItemInfo(fi.Entity, fi.CurrentRecipe, zh),
            HuntingActionComponent hu when hu.CurrentAnimal != null =>
                BuildHuntingItemInfo(hu.CurrentAnimal, zh),
            ArtisanActionComponent art when art.CreatingRecipe != null =>
                BuildRecipeCountInfo(art.CreatingRecipe.Recipe.Products.FirstOrDefault()?.Item,
                    art.CreatingRecipe.Recipe.Products.FirstOrDefault()?.Quantity ?? 1,
                    art.CreatingRecipe.Stats.ItemCost.Values.Select(n => n.Value),
                    art.CreatingRecipe.Stats.CurrencyCost.Values.Select(n => n.Value)),
            CookingActionComponent ck when ck.CreatingRecipe != null =>
                BuildRecipeCountInfo(ck.CreatingRecipe.Recipe.Products.FirstOrDefault()?.Item,
                    ck.CreatingRecipe.Recipe.Products.FirstOrDefault()?.Quantity ?? 1,
                    ck.CreatingRecipe.Stats.ItemCost.Values.Select(n => n.Value),
                    ck.CreatingRecipe.Stats.CurrencyCost.Values.Select(n => n.Value)),
            FiremakingActionComponent fm when fm.CreatingRecipe != null =>
                BuildRecipeCountInfo(null, 1,
                    fm.CreatingRecipe.Stats.ItemCost.Values.Select(n => n.Value),
                    fm.CreatingRecipe.Stats.CurrencyCost.Values.Select(n => n.Value)),
            HerbloreActionComponent hb when hb.CreatingRecipe != null =>
                BuildRecipeCountInfo(hb.CreatingRecipe.Recipe.Products.FirstOrDefault()?.Item,
                    hb.CreatingRecipe.Recipe.Products.FirstOrDefault()?.Quantity ?? 1,
                    hb.CreatingRecipe.Stats.ItemCost.Values.Select(n => n.Value),
                    hb.CreatingRecipe.Stats.CurrencyCost.Values.Select(n => n.Value)),
            _ => null
        };
    }

    /// <summary>Food in the bank with what it heals for this owner. Combat and each dangerous skill have their own food choice and bonuses.</summary>
    private List<FoodSlotDto> BuildFoods(FoodComponent food, out FoodSlotDto? selected)
    {
        selected = null;
        var foods = new List<FoodSlotDto>();
        if (_bank == null) return foods;
        foreach (var stack in FoodGuard.ListFoods(food))
        {
            if (!stack.Item.Capabilities.TryGet<FoodCapability>(out var fc)) continue;
            var stats = food.CreateStats(new FoodItem(stack.Item, fc));
            int heal, autoHeal;
            try { heal = stats.Healing.Value; autoHeal = stats.AutoEatHealing.Value; }
            finally { stats.Destroy(); }

            var dto = new FoodSlotDto
            {
                ItemId = stack.Item.Id,
                Name = SafePlural(stack.Item.DisplayName, stack.Quantity),
                IconUrl = _icons.Register("item_" + stack.Item.Id, stack.Item.Icon),
                Quantity = stack.Quantity,
                HealAmount = heal,
                AutoEatHealAmount = autoHeal,
                IsHidden = stack.IsHidden,
                Effects = ExtractModifierDescriptions(fc.Bonuses?.Modifiers)
            };
            foods.Add(dto);
            if (food.SelectedFood?.Item == stack.Item) selected = dto;
        }
        return foods;
    }

    private SkillFoodDto? BuildSkillFood(GameEntity entity)
    {
        var food = entity.Components.Values.OfType<FoodComponent>().FirstOrDefault();
        if (food == null || _combat == null) return null;
        var dto = new SkillFoodDto { Options = BuildFoods(food, out var selected), Selected = selected };
        if (selected != null || _config.Read(ExtraContent.ManagesFood)) dto.AutoEatHp = EatingLineHp(food);
        return dto;
    }

    private static ToolbeltEquippingComponent? FindSkillGear(GameEntity? entity) =>
        entity?.Components.Values.OfType<ToolbeltEquippingComponent>().FirstOrDefault();

    /// <summary>In the order of the game's own equipment grid, row by row.</summary>
    private static IEnumerable<IActiveToolbeltSlot> EnumerateSkillGearSlots(ToolbeltComponent tb)
    {
        for (int y = tb.GridRangeY.Item1; y <= tb.GridRangeY.Item2; y++)
            for (int x = tb.GridRangeX.Item1; x <= tb.GridRangeX.Item2; x++)
                if (tb.TryGetSlotAtPosition(x, y, out var slot) && slot != null) yield return slot;
    }

    private List<SkillGearSlotDto> BuildSkillGear(GameEntity entity, bool zh)
    {
        var list = new List<SkillGearSlotDto>();
        if (FindSkillGear(entity) is not { } gear) return list;
        foreach (var slot in EnumerateSkillGearSlots(gear.Toolbelt))
        {
            // The game hides what a locked slot is for.
            if (!AreConditionsMet(slot.Slot.UnlockRequirements))
            {
                list.Add(new SkillGearSlotDto { Name = LockedMask.Name(zh), IsLocked = true });
                continue;
            }
            var item = slot.Equipped?.Item;
            var type = slot.Slot.FitsType;
            list.Add(new SkillGearSlotDto
            {
                Name = item != null ? SafePlural(item.DisplayName, 1) : slot.Slot.DisplayName?.Text ?? slot.Slot.LocalId,
                IconUrl = item != null ? _icons.Register("item_" + item.Id, item.Icon) : _icons.Register("toolslot_" + type.Id, type.Icon),
                IsEquipped = item != null,
                StackQuantity = slot.Equipped?.Toolbelt.CanEquipQuantity == true ? slot.Quantity : null
            });
        }
        return list;
    }

    /// <summary>The mod's own addition to the page, so a failure must not take the page down with it.</summary>
    private List<double>? ReadStanceHitChances(Game game, WeaponType weapon)
    {
        try { return StanceController.ReadHitChances(game, _combat!, weapon); }
        catch (Exception ex)
        {
            if (ex.Message != _lastStanceError) _log($"Stance comparison skipped: {ex.Message}");
            _lastStanceError = ex.Message;
            return null;
        }
    }

    private CombatDetailsDto? ReadCombatDetails()
    {
        try { return _combatDetails.Read(_combat!); }
        catch (Exception ex)
        {
            if (ex.Message != _lastDetailsError) _log($"Combat details skipped: {ex.Message}");
            _lastDetailsError = ex.Message;
            return null;
        }
    }

    private CombatSnapshotDto? BuildCombatSnapshot(Game game, bool zh)
    {
        if (_combat == null) return null;
        var cfg = _config.Snapshot();
        var mode = ParseEatMode(cfg.AutoEatMode);

        bool fighting = _combat.Action.IsStarted && _combat.Areas.CurrentArea != null;
        bool spawning = fighting && (_combat.Action.State == CombatActionState.Spawning || _combat.Enemy.Enemy == null);
        var enemyData = _combat.Enemy.Enemy ?? _combat.Areas.SelectedEnemy;

        int playerHp = _combat.Player.Health.Current;
        int playerMaxHp = Math.Max(1, _combat.Player.Health.Max);
        int playerMaxHit = _combat.Player.Stats?.MaxHit.Value ?? 0;

        int enemyHp = spawning ? 0 : _combat.Enemy.Health.Current;
        int enemyMaxHp = enemyData?.BaseMaxHitpoints ?? _combat.Enemy.Health.Max;
        if (!spawning && _combat.Enemy.Health.Max > 0) enemyMaxHp = _combat.Enemy.Health.Max;

        ReadEnemyDamageProfile(_combat, out int enemyMaxHit, out double critChance, out double critMult);
        bool canCrit = critChance > 0.0001 && critMult > 1.0001;
        // The number on the player's bar is the one the game marks there: after resistance, over all of the enemy's attacks.
        var details = ReadCombatDetails();
        int shownMaxHit = details?.Enemy.MaxHit ?? enemyMaxHit;
        int enemyMaxHitInclCrit = canCrit ? (int)Math.Ceiling(shownMaxHit * critMult) : shownMaxHit;

        var foods = BuildFoods(_combat.Food, out var selectedFood);

        double vanillaThreshold = GameEatingLine(_combat.Food);
        double vanillaLimit = _combat.Food.Stats?.AutoEatLimit.Value ?? _combat.Food.BaseAutoEatLimit;
        double autoEff = _combat.Food.Stats?.AutoEatEfficiency.Value ?? 1.0;

        var plan = AutoEatPlanner.Compute(
            mode,
            cfg.CustomAutoEatPercent,
            playerHp,
            playerMaxHp,
            enemyMaxHit,
            critChance,
            critMult,
            selectedFood?.HealAmount ?? 0,
            vanillaThreshold,
            vanillaLimit,
            autoEff,
            GetLocale());

        var dto = new CombatSnapshotDto
        {
            IsFighting = fighting,
            IsSpawning = spawning,
            StateLabel = spawning ? (zh ? "正在生成……" : "Spawning...") : (fighting ? (zh ? "戰鬥中" : "Fighting") : ""),
            AreaId = _combat.Areas.CurrentArea?.Area.Id ?? "",
            AreaName = _combat.Areas.CurrentArea?.DisplayName?.Text ?? "",
            EnemyId = enemyData?.Id ?? "",
            EnemyName = spawning ? (zh ? "正在生成……" : "Spawning...") : (enemyData?.DisplayName?.Text ?? ""),
            EnemyIconUrl = (!spawning && enemyData != null) ? RegisterEnemyIcon(enemyData) : null,
            EnemyHp = enemyHp,
            EnemyMaxHp = Math.Max(1, enemyMaxHp),
            EnemyMaxHit = shownMaxHit,
            Details = details,
            EnemyMaxHitInclCrit = enemyMaxHitInclCrit,
            EnemyCanCrit = canCrit,
            PlayerHp = playerHp,
            PlayerMaxHp = playerMaxHp,
            PlayerMaxHit = playerMaxHit,
            AutoEatThresholdHp = plan.TriggerHp,
            AutoEatThresholdPercent = Math.Round(plan.TriggerPercent, 1),
            IsAutoEatRisky = fighting && enemyMaxHitInclCrit > plan.TriggerHp,
            CanBeOneShot = fighting && enemyMaxHitInclCrit >= playerMaxHp,
            AutoEat = new AutoEatStatusDto
            {
                Mode = cfg.AutoEatMode,
                CustomPercent = cfg.CustomAutoEatPercent,
                TriggerHp = plan.TriggerHp,
                TriggerPercent = Math.Round(plan.TriggerPercent, 1),
                FoodCountPerTrigger = plan.FoodCountTypical,
                HealTargetHp = plan.ProjectedHpAfterEat,
                IncludesCrit = plan.IncludesCrit,
                BelowVanillaOverride = plan.OverridesVanillaThreshold,
                OneShotWarning = plan.OneShotWarning,
                Summary = plan.Summary
            },
            SelectedFood = selectedFood,
            AvailableFoods = foods,
            IsStanceAutomatic = ExtraContent.PicksStance(cfg),
            IsFoodOptimal = ExtraContent.ManagesFood(cfg),
            SkillFoodIds = _foodOwners.Where(o => o.Value != _combat.Food && o.Value.SelectedFood != null)
                .ToDictionary(o => o.Key.Entity.Id, o => o.Value.SelectedFood!.Item.Id)
        };

        // Stances & Combat Skill XP
        var trainedSkillIds = new HashSet<string>(StringComparer.Ordinal);
        var weaponType = _combat.Equipment.CurrentWeapon?.Weapon?.Type;
        if (weaponType != null)
        {
            var currentStance = _combat.Player.GetSelectedStance(weaponType);
            var hitChances = ReadStanceHitChances(game, weaponType);
            var matchups = StanceAdvisor.Matchups(hitChances ?? new());
            foreach (var st in weaponType.Stances)
            {
                bool isSel = st == currentStance;
                double totalRatio = st.ExperienceGain.Sum(x => Math.Max(0, x.ExperiencePerDamage));
                if (totalRatio <= 0) totalRatio = 1;
                var shares = new List<StanceXpShareDto>();
                foreach (var g in st.ExperienceGain)
                {
                    if (g.ExperiencePerDamage <= 0) continue;
                    var skillEnt = g.Component?.Entity;
                    if (skillEnt != null && isSel) trainedSkillIds.Add(skillEnt.Id);
                    shares.Add(new StanceXpShareDto
                    {
                        SkillId = skillEnt?.Id ?? "",
                        SkillName = skillEnt?.DisplayName?.Text ?? "",
                        IconUrl = skillEnt != null ? _icons.Register("entity_" + skillEnt.Id, skillEnt.Icon) : null,
                        Percent = Math.Round(g.ExperiencePerDamage / totalRatio * 100.0, 1)
                    });
                }

                dto.Stances.Add(new StanceDto
                {
                    Id = st.Id,
                    Name = st.DisplayName?.Text ?? st.LocalId,
                    IsSelected = isSel,
                    XpShares = shares,
                    BonusEffects = ExtractModifierValues(st.Bonuses),
                    HitChance = hitChances != null ? Math.Round(hitChances[dto.Stances.Count] * 100.0, 1) : null,
                    Matchup = hitChances != null ? matchups[dto.Stances.Count] : ""
                });
            }
        }

        bool isSlayerTask = fighting && enemyData != null && _slayer != null && _slayer.Tasks.ActiveMasters.Values.Any(m => m.CurrentTask == enemyData);
        bool isPraying = fighting && _combat.Prayer.ActivatedPrayers.Any();

        // Combat Skill XP list (trained by current stance sorted first!)
        foreach (var comp in _combat.CombatExperienceComponents.Values)
        {
            var ent = comp.Entity;
            double currXp = comp.Xp;
            long curLvXp = comp.Level > 0 ? (long)comp.Table.GetXpForLevel(comp.Level) : 0;
            long nextLvXp = comp.Level < comp.LevelCap ? (long)comp.Table.GetXpForLevel(comp.Level + 1) : (long)currXp;
            double prog = nextLvXp > curLvXp ? (currXp - curLvXp) / (nextLvXp - curLvXp) : 1.0;

            dto.CombatSkills.Add(new CombatSkillXpDto
            {
                Id = ent.Id,
                Name = ent.DisplayName?.Text ?? ent.LocalId,
                IconUrl = _icons.Register("entity_" + ent.Id, ent.Icon),
                Level = comp.Level,
                LevelCap = comp.LevelCap,
                Progress = Math.Clamp(prog, 0, 1),
                XpToNext = Math.Max(0, nextLvXp - (long)currXp),
                IsTrainedByStance = trainedSkillIds.Contains(ent.Id),
                IsGaining = trainedSkillIds.Contains(ent.Id) || (isSlayerTask && ent == _slayer) || (isPraying && ent == _combat.Prayer.Experience.Entity)
            });
        }
        dto.CombatSkills = dto.CombatSkills.OrderByDescending(s => s.IsTrainedByStance).ToList();

        // Loadouts & Equipment slots
        foreach (var lo in _combat.Loadouts.LoadoutDisplayOrder)
        {
            bool unlocked = AreConditionsMet(lo.Data.UnlockRequirements);
            dto.Loadouts.Add(new LoadoutDto
            {
                Id = lo.Data.Id,
                Name = !unlocked ? LockedMask.Name(zh) : string.IsNullOrEmpty(lo.Name) ? (lo.Data.DisplayName?.Text ?? lo.Data.LocalId) : lo.Name,
                IsSelected = lo == _combat.Loadouts.CurrentLoadout,
                IsUnlocked = unlocked,
                UnlockConditions = unlocked ? new() : ExtractConditions(lo.Data.UnlockRequirements)
            });
        }

        foreach (var slot in EnumerateEquipmentSlots(_combat.Equipment))
        {
            var eq = slot.Equipped;
            dto.EquipmentSlots.Add(new EquipmentSlotSummaryDto
            {
                SlotId = slot.Slot.Id,
                SlotName = slot.Slot.DisplayName?.Text ?? slot.Slot.LocalId,
                EquippedItemId = eq?.Item.Id,
                EquippedItemName = eq != null ? SafePlural(eq.Item.DisplayName, slot.Quantity) : null,
                IconUrl = eq != null ? _icons.Register("item_" + eq.Item.Id, eq.Item.Icon) : null,
                Quantity = slot.Quantity,
                // A slot blocked by a two-handed weapon has no quantity of its own.
                IsStack = eq?.Equipment.CanEquipQuantity == true && slot.Quantity > 0,
                IsOccupied = slot.IsOccupied
            });
        }

        // Buffs (Prayers, Spells, Imbuements)
        var prayers = new BuffGroupDto { Type = "prayer", Title = zh ? "祈禱" : "Prayers" };
        foreach (var ap in _combat.Prayer.ActivePrayers.Values)
        {
            bool unlocked = AreConditionsMet(ap.UnlockRequirements);
            var prayer = new BuffEntryDto
            {
                Id = ap.Data.Id,
                Name = ap.DisplayName?.Text ?? ap.Data.LocalId,
                IconUrl = _icons.Register("prayer_" + ap.Data.Id, ap.Icon, _combat.Prayer.Entity.Icon),
                IsActive = _combat.Prayer.IsPrayerActive(ap.Data),
                IsLocked = !unlocked,
                UnlockConditions = unlocked ? new() : ExtractConditions(ap.UnlockRequirements),
                Effects = ExtractModifierValues(ap.Bonuses)
            };
            prayers.Entries.Add(unlocked ? prayer : LockedMask.Apply(prayer, zh));
        }
        if (prayers.Entries.Count > 0) dto.BuffGroups.Add(prayers);

        var spells = new BuffGroupDto { Type = "spell", Title = zh ? "魔法咒語" : "Attack Spells" };
        foreach (var sp in _combat.MagicSpells.ActiveSpells.Values)
        {
            bool unlocked = AreConditionsMet(sp.UnlockRequirements);
            var spell = new BuffEntryDto
            {
                Id = sp.Data.Id,
                Name = sp.Data.DisplayName?.Text ?? sp.Data.LocalId,
                IconUrl = _icons.Register("spell_" + sp.Data.Id, sp.Data.Icon, sp.Data.Element?.Icon),
                IsActive = sp.IsSelected,
                IsLocked = !unlocked || !sp.IsAvailable,
                UnlockConditions = !unlocked ? ExtractConditions(sp.UnlockRequirements) : sp.IsAvailable ? new() : new List<string> { zh ? "條件尚未滿足" : "Requirements not met" }
            };
            spells.Entries.Add(unlocked ? spell : LockedMask.Apply(spell, zh));
        }
        if (spells.Entries.Count > 0) dto.BuffGroups.Add(spells);

        var imbuements = new BuffGroupDto { Type = "imbuement", Title = zh ? "灌注" : "Imbuements" };
        foreach (var im in _combat.MagicSpells.ActiveImbuements.Values)
        {
            bool unlocked = AreConditionsMet(im.UnlockRequirements);
            var imbuement = new BuffEntryDto
            {
                Id = im.Data.Id,
                Name = im.Data.DisplayName?.Text ?? im.Data.LocalId,
                IconUrl = _icons.Register("imb_" + im.Data.Id, im.Data.Icon, im.Data.Element?.Icon),
                IsActive = im.IsSelected,
                IsLocked = !unlocked || !im.IsAvailable,
                UnlockConditions = !unlocked ? ExtractConditions(im.UnlockRequirements) : im.IsAvailable ? new() : new List<string> { zh ? "條件尚未滿足" : "Requirements not met" },
                Effects = ExtractModifierValues(im.Bonuses)
            };
            imbuements.Entries.Add(unlocked ? imbuement : LockedMask.Apply(imbuement, zh));
        }
        if (imbuements.Entries.Count > 0) dto.BuffGroups.Add(imbuements);

        // Slayer masters
        if (_slayer != null)
        {
            foreach (var sm in _slayer.Tasks.ActiveMasters.Values)
            {
                bool unlocked = AreConditionsMet(sm.Data.UnlockRequirements);
                var task = sm.CurrentTask;
                string rerollText = ShortNumber.Format(sm.Data.RerollCost?.Quantity ?? 0);
                long slayerCoins = GetCurrencyQuantity("SlayerCoins");
                long extCost = sm.Stats?.ExtensionCost.Value.Quantity ?? 0;

                dto.SlayerMasters.Add(new SlayerMasterDto
                {
                    Id = sm.Data.Id,
                    Name = sm.Data.DisplayName?.Text ?? sm.Data.LocalId, // The game names a locked master too.
                    IconUrl = unlocked ? _icons.Register("slayer_" + sm.Data.Id, sm.Data.Icon) : null,
                    IsLocked = !unlocked,
                    UnlockConditions = unlocked ? new() : ExtractConditions(sm.Data.UnlockRequirements),
                    AutoSlayerEnabled = sm.AutoSlayerEnabled,
                    TaskEnemyId = task?.Id,
                    TaskEnemyName = task?.DisplayName?.Text,
                    TaskEnemyIconUrl = task != null ? RegisterEnemyIcon(task) : null,
                    TaskAreaId = task != null ? sm.GetCurrentTaskArea(task)?.Id : null,
                    TaskProgress = sm.TaskProgress,
                    TaskLength = sm.TaskLength,
                    IsExtended = sm.IsTaskExtended,
                    RerollCostText = rerollText,
                    ExtendCostText = ShortNumber.Format(extCost),
                    CanAffordReroll = slayerCoins >= (sm.Data.RerollCost?.Quantity ?? 0),
                    CanAffordExtend = !sm.IsTaskExtended && slayerCoins >= extCost
                });
            }
        }

        var monsters = new List<(ActiveCombatArea Area, Enemy Enemy)>();
        var rows = new Dictionary<(string AreaId, string EnemyId), CombatEnemyDto>();
        var advised = MainAreas(_combat.Areas.ActiveCategories.Values);

        // Combat Areas by native categories (excluding Slayer tasks duplicate; honoring locked states)
        foreach (var cat in _combat.Areas.ActiveCategories.Values)
        {
            if (cat.Category.Id.Contains("Slayer", StringComparison.OrdinalIgnoreCase)) continue;
            var catDto = new CombatAreaCategoryDto
            {
                Id = cat.Category.Id,
                Name = cat.Category.DisplayName?.Text ?? cat.Category.LocalId,
                IsAdvised = cat == advised
            };

            foreach (var area in cat.Areas)
            {
                if (!AreConditionsMet(area.DisplayRequirements)) continue;
                bool areaUnlocked = AreConditionsMet(area.UnlockRequirements);
                var areaDto = new CombatAreaDto
                {
                    Id = area.Area.Id,
                    Name = area.DisplayName?.Text ?? area.Area.LocalId,
                    IconUrl = _icons.Register("area_" + area.Area.Id, area.Icon),
                    IsDungeon = area.Area is Dungeon,
                    IsLocked = !areaUnlocked,
                    UnlockConditions = areaUnlocked ? new() : ExtractConditions(area.UnlockRequirements)
                };

                // The game names a locked area but does not open it, so its monsters stay unknown.
                if (areaUnlocked && area.Area is CombatArea ca)
                {
                    foreach (var en in ca.Enemies)
                    {
                        if (!AreConditionsMet(en.DisplayRequirements)) continue;
                        bool enUnlocked = AreConditionsMet(en.Requirements);
                        var enemyDto = new CombatEnemyDto
                        {
                            Id = en.Id,
                            Name = en.DisplayName?.Text ?? en.LocalId,
                            IconUrl = RegisterEnemyIcon(en),
                            CombatLevel = en.CombatLevel,
                            MaxHp = en.BaseMaxHitpoints,
                            IsFighting = fighting && _combat.Areas.CurrentArea?.Area == ca && _combat.Areas.SelectedEnemy == en,
                            IsLocked = !enUnlocked,
                            UnlockConditions = enUnlocked ? new() : ExtractConditions(en.Requirements)
                        };
                        areaDto.Enemies.Add(enUnlocked ? enemyDto : LockedMask.Apply(enemyDto, zh));
                        if (!enUnlocked || cat != advised) continue;
                        monsters.Add((area, en));
                        rows[(ca.Id, en.Id)] = enemyDto;
                    }
                }
                catDto.Areas.Add(areaDto);
            }

            if (catDto.Areas.Count > 0) dto.AreaCategories.Add(catDto);
        }

        if (cfg.ExtraContentLevel >= ExtraContent.Information)
        {
            try { dto.MonsterAdvice = AddMonsterAdvice(game, _combat, cfg, mode, selectedFood, monsters, rows); }
            catch (Exception ex)
            {
                if (ex.Message != _lastAdviceError) _log($"Monster advice skipped: {ex.Message}");
                _lastAdviceError = ex.Message;
                dto.MonsterAdvice = "failed";
            }
            // So the log tells why a player saw no monster marked.
            if (dto.MonsterAdvice != "searching" && dto.MonsterAdvice != _lastAdvice)
                _log($"Monster advice: {((_lastAdvice = dto.MonsterAdvice) == "" ? "found" : dto.MonsterAdvice)}");
        }
        return dto;
    }

    /// <summary>
    /// The game's plain "Combat Areas" tab. Quest areas come and go with the quest, dark areas need light, and dungeons
    /// are not one monster. The game has no flag for this, so it is the tab with the most areas that are none of those.
    /// </summary>
    private static ActiveCombatAreaCategory? MainAreas(IEnumerable<ActiveCombatAreaCategory> categories) => categories
        .Select(c => (Category: c, Plain: c.Areas.Count(a => a.Area is CombatArea { Darkness: 0, Effect: null } && a.DisplayRequirements.Conditions.Count == 0)))
        .Where(c => c.Plain > 0).OrderByDescending(c => c.Plain).FirstOrDefault().Category;

    /// <summary>Marks the best monster for each combat skill. Returns what the player has to know when there is none.</summary>
    private string AddMonsterAdvice(Game game, CombatEntity combat, RemoteConfigData cfg, AutoEatMode mode, FoodSlotDto? food,
        List<(ActiveCombatArea Area, Enemy Enemy)> monsters, Dictionary<(string AreaId, string EnemyId), CombatEnemyDto> rows)
    {
        if (combat.Food.SelectedFood == null || combat.Food.Stats == null) return "no_food";
        if (food is not { Quantity: > 0, HealAmount: > 0 }) return "food_empty";
        var weapon = combat.Equipment.CurrentWeapon.Weapon;
        bool usesSpells = combat.Player.Stats.CombatStyle.Value.UsesSpells;
        if ((weapon.RequiredAmmoType != null && !combat.Equipment.IsAmmoEquipped(weapon.RequiredAmmoType))
            || (usesSpells && combat.MagicSpells.SelectedSpell == null)) return "cannot_attack";

        var gear = new HashCode();
        foreach (var slot in EnumerateEquipmentSlots(combat.Equipment)) gear.Add(slot.Equipped?.Item);
        _monsters.Request(game, combat, new MonsterAdvisor.Setup(weapon, usesSpells ? combat.MagicSpells.SelectedSpell : null,
            combat.Food.SelectedFood, gear.ToHashCode(), _autoEat.GameThreshold(combat.Food.Stats.AutoEatThreshold.Value), mode, cfg.CustomAutoEatPercent), monsters);

        if (_monsters.Picks is not { } picks) return "searching";
        foreach (var pick in picks)
        {
            if (!rows.TryGetValue((pick.Area.Id, pick.Enemy.Id), out var row)) continue;
            row.BestFor.Add(new BestForDto
            {
                SkillId = pick.Skill.Id,
                SkillName = pick.Skill.DisplayName?.Text ?? pick.Skill.LocalId,
                IconUrl = _icons.Register("entity_" + pick.Skill.Id, pick.Skill.Icon),
                StanceName = pick.Stance.DisplayName?.Text ?? pick.Stance.LocalId
            });
        }
        return picks.Count == 0 ? _monsters.NoPickReason : "";
    }

    /// <summary>Farming and Ranching have no action to start. Their own pages come separately.</summary>
    private SkillListEntryDto BuildPassiveSkillEntry(GameEntity entity)
    {
        var xp = (entity as ILeveledEntity<ExperienceComponent>)?.Experience;
        bool unlocked = IsSkillUnlocked(entity);
        return new SkillListEntryDto
        {
            Id = entity.Id,
            Name = entity.DisplayName?.Text ?? entity.LocalId,
            IconUrl = _icons.Register("entity_" + entity.Id, entity.Icon),
            Level = xp?.Level ?? 1,
            LevelCap = xp?.LevelCap ?? 120,
            Progress = ComputeLevelProgress(xp),
            XpToNext = ComputeXpToNext(xp),
            IsAtLevelCap = xp?.IsAtLevelCap ?? false,
            Xp = (long)Math.Floor(xp?.Xp ?? 0),
            NextLevelXp = NextLevelXp(xp),
            IsFarming = entity is FarmingEntity,
            IsRanching = entity is RanchingEntity,
            IsLocked = !unlocked,
            UnlockConditions = unlocked ? new() : GetSkillUnlockConditions(entity)
        };
    }

    private SkillListEntryDto? BuildSkillListEntry(Game game, GameEntity entity, bool zh, bool rate)
    {
        var xp = (entity as ILeveledEntity<ExperienceComponent>)?.Experience;
        bool skillUnlocked = IsSkillUnlocked(entity);
        var entry = new SkillListEntryDto
        {
            Id = entity.Id,
            Name = entity.DisplayName?.Text ?? entity.LocalId,
            IconUrl = _icons.Register("entity_" + entity.Id, entity.Icon),
            Level = xp?.Level ?? 1,
            LevelCap = xp?.LevelCap ?? 120,
            Progress = ComputeLevelProgress(xp),
            XpToNext = ComputeXpToNext(xp),
            IsAtLevelCap = xp?.IsAtLevelCap ?? false,
            Xp = (long)Math.Floor(xp?.Xp ?? 0),
            NextLevelXp = NextLevelXp(xp),
            IsLocked = !skillUnlocked,
            UnlockConditions = skillUnlocked ? new() : GetSkillUnlockConditions(entity)
        };

        foreach (var comp in entity.Components.Values)
        {
            switch (comp)
            {
                case WoodcuttingActionComponent wc:
                    entry.IsActive = wc.IsStarted;
                    BuildSimpleSkillCategories(entry, wc.Trees.Values.Where(t => !t.IsHidden),
                        t => (t.Category, t.Recipe.DisplayRequirements),
                        t => (t.Category?.Id ?? "trees", t.Category?.DisplayName?.Text ?? (zh ? "伐木" : "Trees"), t.Subcategory?.Id ?? "default", t.Subcategory?.DisplayName?.Text ?? ""),
                        t => new SkillRecipeDto
                        {
                            Id = t.Recipe.Id,
                            CategoryId = t.Category?.Id ?? "trees",
                            Name = t.Recipe.DisplayName?.Text ?? t.Recipe.LocalId,
                            IconUrl = _icons.Register("rec_" + t.Recipe.Id, t.Recipe.Icon, entity.Icon),
                            IsActive = wc.IsStarted && wc.CuttingTree == t,
                            IsLocked = !AreConditionsMet(t.Recipe.Requirements),
                            CanStart = AreConditionsMet(t.Recipe.Requirements),
                            UnlockConditions = ExtractConditions(t.Recipe.Requirements),
                            ItemInfo = new RecipeCountInfoDto { Owned = GetItemQty(t.Recipe.Product?.Item) },
                            Details = RecipeDetailsReader.Read(t, rate, _icons)
                        },
                        wc.CuttingTree?.Category?.Id,
                        keepShape: true);
                    return entry;

                case MiningActionComponent mn:
                    entry.IsActive = mn.IsStarted;
                    BuildSimpleSkillCategories(entry, mn.Rocks.Values.Where(r => !r.IsHidden),
                        r => (r.Category, r.Recipe.DisplayRequirements),
                        r => (r.Category?.Id ?? "rocks", r.Category?.DisplayName?.Text ?? (zh ? "採礦" : "Mining"), r.Subcategory?.Id ?? "default", r.Subcategory?.DisplayName?.Text ?? ""),
                        r => new SkillRecipeDto
                        {
                            Id = r.Recipe.Id,
                            CategoryId = r.Category?.Id ?? "rocks",
                            Name = r.Recipe.DisplayName?.Text ?? r.Recipe.LocalId,
                            IconUrl = _icons.Register("rec_" + r.Recipe.Id, r.Recipe.Icon, entity.Icon),
                            IsActive = mn.IsStarted && mn.CurrentRock == r,
                            IsLocked = !AreConditionsMet(r.Recipe.Requirements),
                            CanStart = AreConditionsMet(r.Recipe.Requirements),
                            UnlockConditions = ExtractConditions(r.Recipe.Requirements),
                            ItemInfo = new RecipeCountInfoDto { Owned = GetItemQty(r.Recipe.Product?.Item) },
                            Details = RecipeDetailsReader.Read(r, rate, _icons)
                        },
                        mn.CurrentRock?.Category?.Id,
                        keepShape: true);
                    return entry;

                case FishingActionComponent fi:
                    entry.IsActive = fi.IsStarted;
                    if (skillUnlocked && entity is FishingEntity fishing) entry.Bait = BuildFishingBait(fishing.BaitComponent);
                    BuildSimpleSkillCategories(entry, fi.Recipes.Values,
                        r => (r.Location, r.Recipe.DisplayRequirements),
                        r => (r.Location.Id, r.Location.DisplayName?.Text ?? r.Location.LocalId, r.Subcategory?.Id ?? "default", r.Subcategory?.DisplayName?.Text ?? ""),
                        r => new SkillRecipeDto
                        {
                            Id = r.Recipe.Id,
                            CategoryId = r.Location.Id,
                            Name = r.Recipe.DisplayName?.Text ?? r.Recipe.LocalId,
                            IconUrl = _icons.Register("rec_" + r.Recipe.Id, r.Recipe.Icon, FishingSpotStandIns(r, entity)),
                            IsActive = fi.IsStarted && fi.CurrentRecipe == r,
                            IsLocked = !AreConditionsMet(r.Recipe.Requirements),
                            CanStart = AreConditionsMet(r.Recipe.Requirements),
                            UnlockConditions = ExtractConditions(r.Recipe.Requirements),
                            ItemInfo = BuildFishingItemInfo(entity, r, zh),
                            Fishing = BuildFishingSpot(r),
                            Details = RecipeDetailsReader.Read(r, rate, _icons)
                        },
                        fi.CurrentRecipe?.Location.Id);
                    return entry;

                case ArtisanActionComponent art:
                    entry.IsActive = art.IsStarted;
                    PopulateCategorizedSkill<RecipeCategory, ActiveArtisanCategory, ActiveArtisanRecipe>(entry, art.ActiveCategories.Values, art.CreatingRecipe,
                        r => r.Recipe.Products.FirstOrDefault()?.Item,
                        r => r.Recipe.Products.FirstOrDefault()?.Quantity ?? 1,
                        r => r.Stats.ItemCost.Values.Select(n => n.Value),
                        r => r.Stats.CurrencyCost.Values.Select(n => n.Value),
                        r => RecipeDetailsReader.Read(r, rate, _icons),
                        art.CanCreateRecipe);
                    return entry;

                case CookingActionComponent ck:
                    entry.IsActive = ck.IsStarted;
                    PopulateCategorizedSkill<RecipeCategory, ActiveCookingCategory, ActiveCookingRecipe>(entry, ck.ActiveCategories.Values, ck.CreatingRecipe,
                        r => r.Recipe.Products.FirstOrDefault()?.Item,
                        r => r.Recipe.Products.FirstOrDefault()?.Quantity ?? 1,
                        r => r.Stats.ItemCost.Values.Select(n => n.Value),
                        r => r.Stats.CurrencyCost.Values.Select(n => n.Value),
                        r => RecipeDetailsReader.Read(r, rate, _icons),
                        ck.CanCreateRecipe);
                    return entry;

                case FiremakingActionComponent fm:
                    entry.IsActive = fm.IsStarted;
                    PopulateCategorizedSkill<RecipeCategory, ActiveFiremakingCategory, ActiveFiremakingRecipe>(entry, fm.ActiveCategories.Values, fm.CreatingRecipe,
                        _ => null,
                        _ => 1,
                        r => r.Stats.ItemCost.Values.Select(n => n.Value),
                        r => r.Stats.CurrencyCost.Values.Select(n => n.Value),
                        r => RecipeDetailsReader.Read(r, rate),
                        fm.CanCreateRecipe);
                    return entry;

                case HerbloreActionComponent hb:
                    entry.IsActive = hb.IsStarted;
                    PopulateCategorizedSkill<RecipeCategory, ActiveHerbloreCategory, ActiveHerbloreRecipe>(entry, hb.ActiveCategories.Values, hb.CreatingRecipe,
                        r => r.Recipe.Products.FirstOrDefault()?.Item,
                        r => r.Recipe.Products.FirstOrDefault()?.Quantity ?? 1,
                        r => r.Stats.ItemCost.Values.Select(n => n.Value),
                        r => r.Stats.CurrencyCost.Values.Select(n => n.Value),
                        r => RecipeDetailsReader.Read(r, rate, _icons),
                        hb.CanCreateRecipe);
                    return entry;

                case ThievingActionComponent th:
                    entry.IsActive = th.IsStarted;
                    BuildSimpleSkillCategories(entry, th.ActiveRecipes.Values,
                        r => (r.Recipe.Category, r.Recipe.DisplayRequirements),
                        r => (r.Recipe.Category?.Id ?? "thieving", r.Recipe.Category?.DisplayName?.Text ?? "Thieving", r.Recipe.Subcategory?.Id ?? "default", r.Recipe.Subcategory?.DisplayName?.Text ?? ""),
                        r =>
                        {
                            bool ok = AreConditionsMet(r.Recipe.Requirements) && AreConditionsMet(r.Recipe.AccessRequirements);
                            var conds = ExtractConditions(r.Recipe.Requirements);
                            conds.AddRange(ExtractConditions(r.Recipe.AccessRequirements));
                            var details = ok ? RecipeDetailsReader.Read(r, rate) : null;
                            if (details != null) details.Loot = BuildThievingLoot(r);
                            return new SkillRecipeDto
                            {
                                Id = r.Recipe.Id,
                                CategoryId = r.Recipe.Category?.Id ?? "thieving",
                                Name = r.Recipe.DisplayName?.Text ?? r.Recipe.LocalId,
                                IconUrl = _icons.Register("rec_" + r.Recipe.Id, r.Recipe.Icon, entity.Icon),
                                IsActive = th.IsStarted && th.CurrentRecipe == r,
                                IsLocked = !ok,
                                CanStart = ok,
                                UnlockConditions = conds,
                                Details = details
                            };
                        },
                        th.CurrentRecipe?.Recipe.Category?.Id,
                        keepShape: true,
                        maskName: LockedMask.Unknown,
                        isMasked: r => !AreConditionsMet(r.Recipe.Requirements));
                    return entry;

                case AgilityActionComponent ag:
                    entry.IsActive = ag.IsStarted;
                    BuildSimpleSkillCategories(entry, ag.Courses.Values,
                        c => (c.Course.Location, c.Course.DisplayRequirements),
                        c => (c.Course.Location?.Id ?? "agility", c.Course.Location?.DisplayName?.Text ?? "Agility", "default", ""),
                        c =>
                        {
                            bool ok = AreConditionsMet(c.Course.Requirements);
                            var cost = ok
                                ? BuildRecipeCountInfo(null, 1, c.Course.EntryCost?.Items ?? Enumerable.Empty<ItemQuantity>(), c.Course.EntryCost?.Currencies ?? Enumerable.Empty<CurrencyQuantity>())
                                : new RecipeCountInfoDto();
                            return new SkillRecipeDto
                            {
                                Id = c.Course.Id,
                                CategoryId = c.Course.Location?.Id ?? "agility",
                                Name = c.Course.DisplayName?.Text ?? c.Course.LocalId,
                                IconUrl = _icons.Register("rec_" + c.Course.Id, c.Course.Icon, entity.Icon),
                                IsActive = ag.IsStarted && ag.CurrentCourse == c,
                                IsLocked = !ok,
                                CanStart = ok && c.SelectedPath != null && cost.Ingredients.All(i => !i.Insufficient),
                                UnlockConditions = ExtractConditions(c.Course.Requirements),
                                BlockedReason = ok && c.SelectedPath == null ? (zh ? "先選路徑" : "Choose a path") : null,
                                ItemInfo = cost,
                                Agility = ok ? BuildAgilityCourse(ag, c, zh) : null,
                                Details = ok ? RecipeDetailsReader.Read(c, rate) : null
                            };
                        },
                        ag.CurrentCourse?.Course.Location?.Id,
                        maskName: LockedMask.Unknown);
                    return entry;

                case AstrologyActionComponent ast:
                    entry.IsActive = ast.IsStarted;
                    if (skillUnlocked) entry.AstrologyBonus = BuildAstrologyBonus(ast.ActiveBonuses);
                    BuildSimpleSkillCategories(entry, ast.ActiveConstellations.Values,
                        c => (c.Constellation.Category, c.Constellation.DisplayRequirements),
                        c => (c.Constellation.Category?.Id ?? "astrology", c.Constellation.Category?.DisplayName?.Text ?? "Astrology", "default", ""),
                        c =>
                        {
                            bool ok = AstrologyActionComponent.AreConstellationRequirementsMet(c);
                            return new SkillRecipeDto
                            {
                                Id = c.Constellation.Id,
                                CategoryId = c.Constellation.Category?.Id ?? "astrology",
                                Name = c.Constellation.DisplayName?.Text ?? c.Constellation.LocalId,
                                IconUrl = _icons.Register("rec_" + c.Constellation.Id, c.Constellation.Icon, entity.Icon),
                                IsActive = ast.IsStarted && ast.StudiedConstellation == c,
                                IsLocked = !ok,
                                CanStart = ok,
                                UnlockConditions = [.. ExtractConditions(c.Constellation.Requirements), .. ExtractConditions(c.Constellation.SecondaryRequirements)],
                                IntervalSeconds = Math.Round(c.Stats.Interval.Value / 1000.0, 2),
                                Constellation = ok ? BuildConstellation(c) : null,
                                Details = ok ? RecipeDetailsReader.Read(c, rate) : null
                            };
                        },
                        ast.StudiedConstellation?.Constellation.Category?.Id);
                    return entry;

                case HuntingActionComponent hu:
                    entry.IsActive = hu.IsStarted;
                    if (skillUnlocked)
                        entry.Traps = hu.Animals.Values.Where(HuntingActionComponent.AreAnimalRequirementsMet)
                            .SelectMany(a => a.CompatibleTraps).Distinct().Select(i => BuildTrapOption(i, zh)).ToList();
                    BuildSimpleSkillCategories(entry, hu.Animals.Values,
                        a => (a.Animal.Location, a.Animal.DisplayRequirements),
                        a => (a.Animal.Location?.Id ?? "hunting", a.Animal.Location?.DisplayName?.Text ?? "Hunting", a.Animal.Subcategory?.Id ?? "default", a.Animal.Subcategory?.DisplayName?.Text ?? ""),
                        a =>
                        {
                            bool ok = HuntingActionComponent.AreAnimalRequirementsMet(a);
                            string? trapProblem = ok ? TrapProblem(hu, a, zh) : null;
                            return new SkillRecipeDto
                            {
                                Id = a.Animal.Id,
                                CategoryId = a.Animal.Location?.Id ?? "hunting",
                                Name = a.Animal.DisplayName?.Text ?? a.Animal.LocalId,
                                IconUrl = _icons.Register("rec_" + a.Animal.Id, a.Animal.Icon, a.Animal.Location?.Icon, entity.Icon),
                                IsSilhouette = !IsAnimalDiscovered(a),
                                IsActive = hu.IsStarted && hu.CurrentAnimal == a,
                                IsLocked = !ok,
                                CanStart = ok && trapProblem == null,
                                UnlockConditions = ExtractConditions(a.Animal.Requirements),
                                BlockedReason = trapProblem,
                                // The card shows the trap in its own menu.
                                ItemInfo = new RecipeCountInfoDto { Owned = GetItemQty(a.Animal.Products.FirstOrDefault()?.Item) },
                                Trap = ok ? BuildHuntingTrap(a) : null,
                                Details = ok ? RecipeDetailsReader.Read(a, rate) : null,
                                GameCanStart = () => hu.CanTrackAnimal(a)
                            };
                        },
                        hu.CurrentAnimal?.Animal.Location?.Id);
                    return entry;
            }
        }

        return null;
    }

    private void PopulateCategorizedSkill<TCat, TActCat, TActRec>(
        SkillListEntryDto entry,
        IEnumerable<TActCat> categories,
        TActRec? activeRecipe,
        Func<TActRec, Item?> getProductItem,
        Func<TActRec, int> getOutputQty,
        Func<TActRec, IEnumerable<ItemQuantity>> getItemCosts,
        Func<TActRec, IEnumerable<CurrencyQuantity>> getCurrCosts,
        Func<TActRec, RecipeDetailsDto> getDetails,
        Func<TActRec, bool> canCreate)
        where TCat : RecipeCategory, INamespacedDataClass<TCat>
        where TActCat : ActiveRecipeCategory<TCat, TActRec>
        where TActRec : class, IActiveCategorizedRecipe
    {
        bool zh = IsChinese(GetLocale());
        foreach (var cat in categories)
        {
            if (!AreConditionsMet(cat.Data.DisplayRequirements)) continue;
            bool catUnlocked = AreConditionsMet(cat.Data.Requirements);
            var catDto = new SkillCategoryDto
            {
                Id = cat.Data.Id,
                Name = catUnlocked ? cat.Data.DisplayName?.Text ?? cat.Data.LocalId : LockedMask.Name(zh),
                IconUrl = catUnlocked ? _icons.Register("cat_" + cat.Data.Id, cat.Data.Icon) : null,
                IsLocked = !catUnlocked,
                UnlockConditions = catUnlocked ? new() : ExtractConditions(cat.Data.Requirements)
            };

            var subMap = new Dictionary<string, SkillSubcategoryDto>(StringComparer.Ordinal);
            foreach (var rec in cat.Recipes)
            {
                if (!catUnlocked) break; // The game does not let the player open a locked category.
                if (!AreConditionsMet(rec.Recipe.DisplayRequirements)) continue;
                bool recUnlocked = AreConditionsMet(rec.Recipe.Requirements);
                string subId = rec.Recipe.Subcategory?.Id ?? "default";
                string subName = rec.Recipe.Subcategory?.DisplayName?.Text ?? "";
                if (!subMap.TryGetValue(subId, out var subDto))
                {
                    subDto = new SkillSubcategoryDto { Id = subId, Name = subName };
                    subMap[subId] = subDto;
                    catDto.Subcategories.Add(subDto);
                }

                var info = BuildRecipeCountInfo(getProductItem(rec), getOutputQty(rec), getItemCosts(rec), getCurrCosts(rec));
                bool hasMaterials = info.Ingredients.All(i => !i.Insufficient);
                string? blockedReason = null;
                var conds = recUnlocked ? new List<string>() : ExtractConditions(rec.Recipe.Requirements);
                if (!recUnlocked) blockedReason = string.Join(" · ", conds);
                else if (!hasMaterials) blockedReason = IsChinese(GetLocale()) ? "材料不足" : "Insufficient materials";

                string recId = (rec.Recipe as INamespacedObject)?.Id ?? "";
                var recipe = new SkillRecipeDto
                {
                    Id = recId,
                    CategoryId = catDto.Id,
                    Name = (rec.Recipe as IDescribedObject)?.DisplayName?.Text ?? recId,
                    IconUrl = _icons.Register("rec_" + recId, (rec.Recipe as IDescribedObject)?.Icon, getProductItem(rec)?.Icon, cat.Data.Icon),
                    IsActive = ReferenceEquals(rec, activeRecipe),
                    IsLocked = !recUnlocked,
                    CanStart = recUnlocked && hasMaterials,
                    UnlockConditions = conds,
                    BlockedReason = blockedReason,
                    ItemInfo = info,
                    Details = recUnlocked ? getDetails(rec) : null,
                    GameCanStart = () => canCreate(rec)
                };
                subDto.Recipes.Add(recUnlocked ? recipe : LockedMask.Apply(recipe, LockedMask.Name(zh), keepShape: false));
            }

            if (catDto.Subcategories.Count > 0 || catDto.IsLocked)
                entry.Categories.Add(catDto);
        }

        if (activeRecipe?.Category != null)
            entry.ActiveCategoryId = activeRecipe.Category.Id;
        else
            entry.ActiveCategoryId = entry.Categories.FirstOrDefault(c => !c.IsLocked)?.Id ?? entry.Categories.FirstOrDefault()?.Id ?? "";
    }

    /// <summary>
    /// Every caller must pass the game's display requirements. Quest recipes only meet them during their quest
    /// step, so skipping them shows finished and upcoming quest content. IsHidden on trees and rocks is not a
    /// substitute: it is only the player's own eye toggle.
    /// Locked items are masked with <paramref name="maskName"/>. <paramref name="isMasked"/> is for skills where
    /// an item can be locked while the game already shows what it is.
    /// </summary>
    private static void BuildSimpleSkillCategories<T>(
        SkillListEntryDto entry,
        IEnumerable<T> items,
        Func<T, (RecipeCategory? Category, ConditionGroup? DisplayRequirements)> visibility,
        Func<T, (string CatId, string CatName, string SubId, string SubName)> keys,
        Func<T, SkillRecipeDto> map,
        string? activeCatId,
        bool keepShape = false,
        string? maskName = null,
        Func<T, bool>? isMasked = null)
    {
        bool zh = IsChinese(GetLocale());
        var catMap = new Dictionary<string, (SkillCategoryDto Dto, Dictionary<string, SkillSubcategoryDto> Subs)>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            var (category, displayRequirements) = visibility(item);
            if (!AreConditionsMet(category?.DisplayRequirements) || !AreConditionsMet(displayRequirements)) continue;
            var (catId, catName, subId, subName) = keys(item);
            if (!catMap.TryGetValue(catId, out var c))
            {
                bool catUnlocked = AreConditionsMet(category?.Requirements);
                c = (new SkillCategoryDto
                {
                    Id = catId,
                    Name = catUnlocked ? catName : LockedMask.Name(zh),
                    IsLocked = !catUnlocked,
                    UnlockConditions = catUnlocked ? new() : ExtractConditions(category?.Requirements)
                }, new());
                catMap[catId] = c;
                entry.Categories.Add(c.Dto);
            }
            if (c.Dto.IsLocked) continue; // The game does not let the player open a locked category.
            if (!c.Subs.TryGetValue(subId, out var s))
            {
                s = new SkillSubcategoryDto { Id = subId, Name = subName };
                c.Subs[subId] = s;
                c.Dto.Subcategories.Add(s);
            }
            var recipe = map(item);
            s.Recipes.Add((isMasked?.Invoke(item) ?? recipe.IsLocked) ? LockedMask.Apply(recipe, maskName ?? LockedMask.Name(zh), keepShape) : recipe);
        }

        entry.ActiveCategoryId = !string.IsNullOrEmpty(activeCatId)
            ? activeCatId
            : entry.Categories.FirstOrDefault()?.Id ?? "";
    }

    private RecipeCountInfoDto BuildRecipeCountInfo(
        Item? productItem,
        int outputQty,
        IEnumerable<ItemQuantity> itemCosts,
        IEnumerable<CurrencyQuantity> currencyCosts)
    {
        var info = new RecipeCountInfoDto
        {
            Owned = GetItemQty(productItem),
            OutputQuantity = Math.Max(1, outputQty)
        };

        int? minTimes = null;
        bool missingNonGold = false;
        bool missingGold = false;

        foreach (var ic in itemCosts)
        {
            if (ic.Item == null || ic.Quantity <= 0) continue;
            int have = GetItemQty(ic.Item);
            int times = have / ic.Quantity;
            minTimes = minTimes.HasValue ? Math.Min(minTimes.Value, times) : times;
            bool ins = have < ic.Quantity;
            if (ins) missingNonGold = true;
            info.Ingredients.Add(new IngredientCostDto
            {
                Id = ic.Item.Id,
                Name = SafePlural(ic.Item.DisplayName, ic.Quantity),
                IconUrl = _icons.Register("item_" + ic.Item.Id, ic.Item.Icon),
                Required = ic.Quantity,
                Available = have,
                IsCurrency = false,
                Insufficient = ins
            });
        }

        foreach (var cc in currencyCosts)
        {
            if (cc.Currency == null || cc.Quantity <= 0) continue;
            long have = _bank?.Wallet.GetQuantity(cc.Currency) ?? 0;
            bool ins = have < cc.Quantity;
            if (ins) missingGold = true;
            else
            {
                int times = (int)Math.Min(int.MaxValue, have / cc.Quantity);
                minTimes = minTimes.HasValue ? Math.Min(minTimes.Value, times) : times;
            }
            info.Ingredients.Add(new IngredientCostDto
            {
                Id = cc.Currency.Id,
                Name = cc.Currency.DisplayName?.Text ?? cc.Currency.LocalId,
                IconUrl = _icons.Register("cur_" + cc.Currency.Id, cc.Currency.Icon),
                Required = cc.Quantity,
                Available = have,
                IsCurrency = true,
                Insufficient = ins
            });
        }

        info.MissingGoldOnly = missingGold && !missingNonGold;
        info.CraftableTimes = info.MissingGoldOnly ? null : minTimes;
        return info;
    }

    private void FillPassiveSkill(PassiveSkillSummaryDto s, GameEntity entity, ExperienceComponent xp)
    {
        s.IsVisible = IsSkillDisplayed(entity);
        s.Name = entity.DisplayName?.Text ?? entity.LocalId;
        s.IconUrl = _icons.Register("entity_" + entity.Id, entity.Icon);
        s.Level = xp.Level;
        s.IsLocked = !IsSkillUnlocked(entity);
        if (s.IsLocked) s.UnlockConditions = GetSkillUnlockConditions(entity);
    }

    private static double TicksToSeconds(int ticks) => Math.Max(0, Math.Round(ticks * GamesByMalcs.Melvor2.Core.Constants.TickInterval / 1000.0));

    private FarmingSummaryDto BuildFarmingSummary()
    {
        var s = new FarmingSummaryDto();
        if (_farming == null) return s;
        FillPassiveSkill(s, _farming, _farming.Experience);
        ActiveFarmingPlot? next = null;
        foreach (var p in _farming.Passive.ActivePlots.Values)
        {
            if (!p.IsPurchased) continue;
            s.TotalPlots++;
            if (p.CanWater) s.WaterableCount++;
            if (p.CanHarvest) s.ReadyCount++;
            else if (p.PlantedRecipe == null) s.EmptyCount++;
            // Growing crops may give part of their bonus too, but only a finished one can no longer take water.
            else if (!p.State.CanWater) s.BonusCount++;
            else
            {
                s.GrowingCount++;
                if (p.State.Timer != null && (next == null || p.State.Timer.TicksLeft < next.State.Timer!.TicksLeft)) next = p;
            }
        }
        if (next is { PlantedRecipe: { } crop, State.Timer: { } timer })
        {
            s.NextCropName = crop.DisplayName?.Text;
            s.NextCropIconUrl = _icons.Register("rec_" + crop.Recipe.Id, crop.Icon);
            s.NextCropSeconds = TicksToSeconds(timer.TicksLeft);
            s.NextCropProgress = Math.Clamp(timer.Progress, 0, 1);
        }
        return s;
    }

    private RanchingSummaryDto BuildRanchingSummary()
    {
        // The game marks an enclosure for attention at or below this value.
        const double AttentionLevel = 0.75;

        var s = new RanchingSummaryDto();
        if (_ranching == null) return s;
        FillPassiveSkill(s, _ranching, _ranching.Experience);
        var ranch = _ranching.Passive;
        s.RequiresAttention = ranch.RequiresAttention;
        s.AnimalsWantingPets = ranch.GetAnimalsRequiringPets();

        double happiness = 1;
        var feed = new Dictionary<Item, long>();
        foreach (var land in ranch.ActiveLand.Values)
        {
            if (!land.IsPurchased || land.ActiveEnclosure is not { } enclosure) continue;
            s.EnclosureCount++;
            if (enclosure.ActiveAnimals.Count == 0) continue;
            foreach (var animal in enclosure.ActiveAnimals)
            {
                s.AnimalCount++;
                foreach (var food in animal.Recipe.Eats)
                    feed[food.Item] = feed.GetValueOrDefault(food.Item) + food.Quantity;
            }

            happiness = Math.Min(happiness, enclosure.AvgHappiness);
            string name = enclosure.CurrentEnclosure.DisplayName?.Text ?? "";
            bool worn = enclosure.Maintenance <= AttentionLevel, hungry = enclosure.AvgHunger <= AttentionLevel;
            if (worn) s.Issues.Add(new EnclosureIssueDto { Name = name, Kind = RepairPlanner.IsCritical(enclosure.Maintenance) ? "critical" : "repair", Value = enclosure.Maintenance });
            else if (RepairPlanner.IsWorthRepairing(enclosure.Maintenance)) s.Issues.Add(new EnclosureIssueDto { Name = name, Kind = "repair_best", Value = enclosure.Maintenance });
            if (hungry) s.Issues.Add(new EnclosureIssueDto { Name = name, Kind = "hungry", Value = enclosure.AvgHunger });
            // Low happiness follows from the two above; name it only when it has another cause.
            if (!worn && !hungry && (enclosure.AvgHappiness <= AttentionLevel || enclosure.AvgSatisfaction <= AttentionLevel))
                s.Issues.Add(new EnclosureIssueDto { Name = name, Kind = "unhappy", Value = Math.Min(enclosure.AvgHappiness, enclosure.AvgSatisfaction) });
        }
        if (s.AnimalCount == 0) return s;

        s.Happiness = Math.Clamp(happiness, 0, 1);
        s.NextProductSeconds = TicksToSeconds(ranch.ProductTimer.TicksLeft);
        var supply = FeedSupply.Compute(
            feed.Select(f => ((long)GetItemQty(f.Key), f.Value)),
            TicksToSeconds(ranch.FoodConsumptionTimer.TicksLeft),
            ranch.FoodConsumptionTimer.WaitTime / 1000.0);
        s.FeedSeconds = supply?.Seconds;
        s.IsFeedShort = supply?.NextMealShort ?? false;
        s.CriticalRepair = BuildRepair(out _, out _);
        return s;
    }

    private FarmingDetailDto BuildFarmingDetail(bool zh)
    {
        var dto = new FarmingDetailDto();
        if (_farming == null) return dto;
        dto.Level = _farming.Experience.Level;
        bool farmUnlocked = IsSkillUnlocked(_farming);
        dto.IsLocked = !farmUnlocked;
        dto.UnlockConditions = farmUnlocked ? new() : GetSkillUnlockConditions(_farming);

        foreach (var item in _farming.Passive.CompostItems)
        {
            int qty = GetItemQty(item);
            if (qty <= 0) continue;
            dto.Composts.Add(new ItemChoiceDto
            {
                Id = item.Id,
                Name = SafePlural(item.DisplayName, qty),
                IconUrl = _icons.Register("item_" + item.Id, item.Icon),
                Quantity = qty
            });
        }

        foreach (var cat in _farming.Passive.ActiveCategories.Values)
        {
            bool catUnlocked = AreConditionsMet(cat.Data.Requirements);
            var catDto = new FarmingCategoryDto
            {
                Id = cat.Data.Id,
                Name = catUnlocked ? cat.Data.DisplayName?.Text ?? cat.Data.LocalId : LockedMask.Name(zh),
                IsLocked = !catUnlocked,
                UnlockConditions = catUnlocked ? new() : ExtractConditions(cat.Data.Requirements)
            };
            if (!catUnlocked)
            {
                dto.Categories.Add(catDto);
                continue;
            }

            foreach (var p in cat.Plots)
            {
                bool unlocked = AreConditionsMet(p.Plot.Requirements);
                string state = !p.IsPurchased ? "locked"
                    : p.CanHarvest ? "ready"
                    : p.PlantedRecipe != null ? "growing"
                    : "empty";
                double rem = p.State?.Timer?.TicksLeft / 60.0 ?? 0;
                double prog = p.State?.Timer?.Progress ?? 0;

                catDto.Plots.Add(new FarmingPlotDto
                {
                    Id = p.Plot.Id,
                    Name = p.Plot.DisplayName?.Text ?? p.Plot.LocalId,
                    IsPurchased = p.IsPurchased,
                    CanPurchase = !p.IsPurchased && unlocked,
                    PurchaseCostText = p.Plot.Costs != null ? string.Join(", ", ExtractCosts(p.Plot.Costs).Select(c => $"{ShortNumber.Format(c.Required)} {c.Name}")) : null,
                    IsLocked = !p.IsPurchased && !unlocked,
                    UnlockConditions = unlocked ? new() : ExtractConditions(p.Plot.Requirements),
                    State = state,
                    RecipeName = p.PlantedRecipe?.DisplayName?.Text,
                    RecipeIconUrl = p.PlantedRecipe != null ? _icons.Register("rec_" + p.PlantedRecipe.Recipe.Id, p.PlantedRecipe.Icon) : null,
                    RemainingSeconds = Math.Max(0, Math.Round(rem, 0)),
                    Progress = Math.Clamp(prog, 0, 1),
                    CompostName = p.CurrentCompost?.Item1 != null ? SafePlural(p.CurrentCompost.Value.Item1.DisplayName, 1) : null,
                    CanHarvest = p.CanHarvest,
                    // The plot's own CanPlant stays false until a seed has been chosen once, which the phone does while planting.
                    CanPlant = p.State?.CanPlant ?? false,
                    CanWater = p.CanWater,
                    IsWatered = p.IsWatered && p.State?.CanWater == true,
                    CanCompost = CanTakeCompost(p)
                });
            }

            foreach (var r in cat.Recipes)
            {
                if (!AreConditionsMet(r.DisplayRequirements)) continue;
                bool rUnlocked = AreConditionsMet(r.Requirements);
                var seedCost = r.Ingredients?.Items.FirstOrDefault();
                catDto.Seeds.Add(new FarmingSeedDto
                {
                    Id = r.Id,
                    Name = r.DisplayName?.Text ?? r.LocalId,
                    IconUrl = _icons.Register("rec_" + r.Id, r.Icon),
                    Owned = seedCost?.Item != null ? GetItemQty(seedCost.Item) : 0,
                    SeedCost = seedCost?.Quantity ?? 1,
                    IsLocked = !rUnlocked,
                    UnlockConditions = rUnlocked ? new() : ExtractConditions(r.Requirements)
                });
            }

            dto.Categories.Add(catDto);
        }

        return dto;
    }

    private RanchingDetailDto BuildRanchingDetail(bool zh)
    {
        var dto = new RanchingDetailDto();
        if (_ranching == null || !IsSkillUnlocked(_ranching)) return dto;
        foreach (var land in _ranching.Passive.CustomLandDisplayOrder)
        {
            if (!AreConditionsMet(land.Land.DisplayRequirements)) continue;
            bool unlocked = land.IsPurchased || AreConditionsMet(land.Land.Requirements);
            var item = new RanchingLandDto
            {
                Id = land.Land.Id,
                Name = unlocked ? land.Land.DisplayName?.Text ?? land.Land.LocalId : LockedMask.Name(zh),
                IsLocked = !unlocked,
                UnlockConditions = unlocked ? new() : ExtractConditions(land.Land.Requirements),
                IsPurchased = land.IsPurchased
            };
            dto.Lands.Add(item);
            if (unlocked && !land.IsPurchased)
                item.PurchaseCostText = string.Join(", ", ExtractCosts(land.Land.Costs).Select(c => $"{ShortNumber.Format(c.Required)} {c.Name}"));
            if (!land.IsPurchased || land.ActiveEnclosure is not { } enclosure) continue;

            item.EnclosureName = enclosure.CurrentEnclosure.DisplayName?.Text ?? enclosure.CurrentEnclosure.LocalId;
            item.EnclosureIconUrl = _icons.Register("enclosure_" + enclosure.CurrentEnclosure.Id, enclosure.CurrentEnclosure.Icon);
            item.AnimalCount = enclosure.ActiveAnimals.Count;
            item.AnimalLimit = enclosure.CurrentEnclosure.AnimalLimit;
            item.Maintenance = enclosure.Maintenance;
            if (item.AnimalCount == 0) continue;
            item.Happiness = enclosure.AvgHappiness;
            item.Hunger = enclosure.AvgHunger;
            item.Satisfaction = enclosure.AvgSatisfaction;
            item.AnimalsWantingPets = enclosure.AnimalsWantingPets;
            item.Animals = enclosure.ActiveAnimals.GroupBy(a => a.Recipe).Select(g => new RanchingAnimalCountDto
            {
                Name = SafePlural(g.Key.DisplayName, g.Count()),
                IconUrl = _icons.Register("animal_" + g.Key.Id, g.Key.Icon),
                Count = g.Count()
            }).ToList();
        }
        return dto;
    }

    private BankSummaryDto BuildBankSummary()
    {
        if (_bank == null) return new BankSummaryDto();
        return new BankSummaryDto
        {
            Gold = GetCurrencyQuantity("GoldPieces"),
            SlayerCoins = GetCurrencyQuantity("SlayerCoins"),
            UsedSlots = _bank.Inventory.StackCount,
            MaxSlots = _bank.Inventory.MaxStacks
        };
    }

    private void EnsureRecipeClassIndex(string locale, bool zh)
    {
        if (_itemClassIndex != null && _cachedIndexLocale == locale) return;
        _cachedIndexLocale = locale;
        var entries = new List<BankClassificationInput>();

        var producedBy = new Dictionary<string, (string SkillId, string SkillName, string SubId, string SubName)>(StringComparer.Ordinal);
        var bonusBy = new Dictionary<string, (string SkillId, string SkillName)>(StringComparer.Ordinal);

        foreach (var entity in _skillEntities)
        {
            string sName = entity.DisplayName?.Text ?? entity.LocalId;
            foreach (var comp in entity.Components.Values)
            {
                switch (comp)
                {
                    case WoodcuttingActionComponent wc:
                        foreach (var t in wc.Trees.Values)
                        {
                            if (t.Recipe.Product?.Item != null)
                                producedBy.TryAdd(t.Recipe.Product.Item.Id, (entity.Id, sName, t.Subcategory?.Id ?? "logs", t.Subcategory?.DisplayName?.Text ?? sName));
                            foreach (var r in t.Recipe.RandomProductsPerCut.Concat(t.Recipe.RandomProductsPerHit))
                                if (r.Item != null) bonusBy.TryAdd(r.Item.Id, (entity.Id, sName));
                        }
                        break;
                    case MiningActionComponent mn:
                        foreach (var rk in mn.Rocks.Values)
                        {
                            if (rk.Recipe.Product?.Item != null)
                                producedBy.TryAdd(rk.Recipe.Product.Item.Id, (entity.Id, sName, rk.Subcategory?.Id ?? "ore", rk.Subcategory?.DisplayName?.Text ?? sName));
                            foreach (var r in rk.Recipe.RandomProductsPerHit)
                                if (r.Item != null) bonusBy.TryAdd(r.Item.Id, (entity.Id, sName));
                        }
                        break;
                    case FishingActionComponent fi:
                        foreach (var fr in fi.Recipes.Values)
                        {
                            if (fr.Recipe.JunkItem != null) bonusBy.TryAdd(fr.Recipe.JunkItem.Id, (entity.Id, sName));
                            foreach (var sp in fr.Recipe.SpecialProducts)
                                if (sp.Item != null) bonusBy.TryAdd(sp.Item.Id, (entity.Id, sName));
                            if (fr.Recipe.RandomProducts != null)
                            {
                                foreach (var wp in fr.Recipe.RandomProducts.Items)
                                    if (wp.Item != null) producedBy.TryAdd(wp.Item.Id, (entity.Id, sName, fr.Subcategory?.Id ?? "fish", fr.Subcategory?.DisplayName?.Text ?? sName));
                            }
                        }
                        break;
                    case ArtisanActionComponent art:
                        foreach (var ar in art.ActiveRecipes.Values)
                            foreach (var p in ar.Recipe.Products)
                                if (p.Item != null) producedBy.TryAdd(p.Item.Id, (entity.Id, sName, ar.Subcategory?.Id ?? "crafted", ar.Subcategory?.DisplayName?.Text ?? ar.Category?.DisplayName?.Text ?? sName));
                        break;
                    case CookingActionComponent ck:
                        foreach (var cr in ck.ActiveRecipes.Values)
                            foreach (var p in cr.Recipe.Products)
                                if (p.Item != null) producedBy.TryAdd(p.Item.Id, (entity.Id, sName, cr.Subcategory?.Id ?? "cooked", cr.Subcategory?.DisplayName?.Text ?? cr.Category?.DisplayName?.Text ?? sName));
                        break;
                    case HerbloreActionComponent hb:
                        foreach (var hr in hb.ActiveRecipes.Values)
                            foreach (var p in hr.Recipe.Products)
                                if (p.Item != null) producedBy.TryAdd(p.Item.Id, (entity.Id, sName, hr.Subcategory?.Id ?? "potions", hr.Subcategory?.DisplayName?.Text ?? hr.Category?.DisplayName?.Text ?? sName));
                        break;
                }
            }
        }

        if (_farming != null)
        {
            string fName = _farming.DisplayName?.Text ?? (zh ? "農耕" : "Farming");
            foreach (var cat in _farming.Passive.ActiveCategories.Values)
            {
                foreach (var r in cat.Recipes)
                    if (r.Product?.Item != null)
                        producedBy.TryAdd(r.Product.Item.Id, (_farming.Id, fName, cat.Data.Id, cat.Data.DisplayName?.Text ?? fName));
            }
        }

        if (_boundGame != null)
        {
            foreach (var item in _boundGame.Data.GetDataRegistryOutput<Item>().GetAllObjects())
            {
                producedBy.TryGetValue(item.Id, out var prod);
                bonusBy.TryGetValue(item.Id, out var bonus);
                bool isEq = item.Capabilities.TryGet<EquipmentCapability>(out var eqCap) && eqCap != null;
                string? slotName = isEq && eqCap?.OccupiesSlots != null ? eqCap.OccupiesSlots.FirstOrDefault()?.DisplayName?.Text : null;
                string? otherSub = null;
                if (string.IsNullOrEmpty(prod.SkillId) && string.IsNullOrEmpty(bonus.SkillId) && !isEq)
                {
                    if (item.Capabilities.TryGet<ToolbeltCapability>(out _)) otherSub = zh ? "工具與道具" : "Tools";
                    else if (item.Capabilities.TryGet<FoodCapability>(out _)) otherSub = zh ? "食物" : "Food";
                    else otherSub = zh ? "道具與其他" : "Misc & Openables";
                }

                entries.Add(new BankClassificationInput(
                    item.Id,
                    prod.SkillId,
                    prod.SkillName,
                    prod.SubId,
                    prod.SubName,
                    !string.IsNullOrEmpty(bonus.SkillId),
                    bonus.SkillId,
                    bonus.SkillName,
                    isEq,
                    slotName,
                    false,
                    otherSub));
            }
        }

        _itemClassIndex = RecipeClassifier.IndexFromMetadata(entries, zh);
    }

    private static List<RequirementLineDto> BuildRequirementLines(ConditionGroup? group) =>
        group == null ? new() : group.Conditions.Select(c => new RequirementLineDto
        {
            Text = StripBbCode(c.GetDescription(false, false)),
            IsMet = c.IsMet
        }).ToList();

    private GearCandidateDto BuildToolCandidate(ToolbeltComponent toolbelt, Item item, ToolbeltCapability tool, int qty, bool isEquipped) => new()
    {
        ItemId = item.Id,
        Name = SafePlural(item.DisplayName, qty),
        IconUrl = _icons.Register("item_" + item.Id, item.Icon),
        Quantity = qty,
        IsStack = tool.CanEquipQuantity,
        IsEquipped = isEquipped,
        RequirementsMet = AreConditionsMet(tool.Requirements),
        Requirements = BuildRequirementLines(tool.Requirements),
        Effects = ExtractModifierValues(tool.Bonuses),
        SetBonuses = toolbelt.GetSetBonusesForItem(item).Select(b => b.DisplayName?.Text ?? b.LocalId).ToList()
    };

    private GearCandidateDto BuildGearCandidate(Item item, EquipmentCapability eqCap, int qty, bool isEquipped, EquipmentCapability? compared)
    {
        var stats = new List<StatComparisonDto>();
        if (eqCap.Stats != null && _combat != null)
        {
            foreach (var sv in eqCap.Stats.Stats)
            {
                if (sv.Stat == null) continue;
                double val = sv.Value;
                double prev = compared?.Stats?.GetCombatStatTotal(sv.Stat) ?? 0;
                double diff = isEquipped ? 0 : val - prev;
                stats.Add(new StatComparisonDto
                {
                    Label = sv.Stat.DisplayName?.Text ?? sv.Stat.LocalId,
                    Value = $"{val:0.#}",
                    Delta = diff,
                    DeltaText = (!isEquipped && Math.Abs(diff) > 0.001) ? (diff > 0 ? $"+{diff:0.#}" : $"{diff:0.#}") : null
                });
            }
        }

        var attacks = eqCap.Attacks?.Select(a => $"{a.Attack?.DisplayName?.Text} ({a.Chance * 100:0.#}%)").ToList() ?? new List<string>();
        var setBonuses = new List<string>();
        if (_combat != null && _combat.Equipment.TryGetSetBonusesForItem(item, out var sbl) && sbl != null)
        {
            foreach (var sb in sbl) setBonuses.Add(sb.DisplayName?.Text ?? sb.LocalId);
        }

        return new GearCandidateDto
        {
            ItemId = item.Id,
            Name = SafePlural(item.DisplayName, qty),
            IconUrl = _icons.Register("item_" + item.Id, item.Icon),
            Quantity = qty,
            IsStack = eqCap.CanEquipQuantity && qty > 0,
            IsEquipped = isEquipped,
            RequirementsMet = AreConditionsMet(eqCap.Requirements),
            Requirements = BuildRequirementLines(eqCap.Requirements),
            Stats = stats,
            Effects = ExtractModifierValues(eqCap.Bonuses),
            SpecialAttacks = attacks,
            SetBonuses = setBonuses
        };
    }

    private static void ReadEnemyDamageProfile(CombatEntity combat, out int maxHit, out double critChance, out double critMult)
    {
        maxHit = 0;
        critChance = 0;
        critMult = 1.0;
        var st = combat.Enemy.Stats;
        if (st == null) return;
        int? overAllAttacks = null;
        // Also runs on the thread that catches up offline, where the enemy can change in between. The basic hit still counts then.
        try { overAllAttacks = CombatDetailsReader.ReadMaxHit(combat.Enemy); } catch { }
        maxHit = AutoEatPlanner.EnemyHitToPlanFor(st.MaxHit.Value, overAllAttacks);
        critChance = Math.Max(0, st.CriticalHitChance.Value);
        critMult = Math.Max(1.0, st.CriticalHitMultiplier.Value);
    }

    private static IEnumerable<ActiveEquipmentSlot> EnumerateEquipmentSlots(EquipmentComponent eq)
    {
        var seen = new HashSet<EquipmentSlot>();
        for (int x = eq.GridRangeX.Item1; x <= eq.GridRangeX.Item2; x++)
        {
            for (int y = eq.GridRangeY.Item1; y <= eq.GridRangeY.Item2; y++)
            {
                if (eq.TryGetSlotAtPosition(x, y, out var iface) && iface is ActiveEquipmentSlot active && seen.Add(active.Slot))
                    yield return active;
            }
        }
    }

    private static ActiveEquipmentSlot? FindEquipmentSlot(EquipmentComponent eq, string slotId) =>
        EnumerateEquipmentSlots(eq).FirstOrDefault(s => s.Slot.Id == slotId);

    private List<IngredientCostDto> ExtractCosts(RecipeIngredients? costs)
    {
        var list = new List<IngredientCostDto>();
        if (costs == null) return list;
        foreach (var ic in costs.Items)
        {
            if (ic.Item == null) continue;
            int have = GetItemQty(ic.Item);
            list.Add(new IngredientCostDto
            {
                Id = ic.Item.Id,
                Name = SafePlural(ic.Item.DisplayName, ic.Quantity),
                IconUrl = _icons.Register("item_" + ic.Item.Id, ic.Item.Icon),
                Required = ic.Quantity,
                Available = have,
                IsCurrency = false,
                Insufficient = have < ic.Quantity
            });
        }
        foreach (var cc in costs.Currencies)
        {
            if (cc.Currency == null) continue;
            long have = _bank?.Wallet.GetQuantity(cc.Currency) ?? 0;
            list.Add(new IngredientCostDto
            {
                Id = cc.Currency.Id,
                Name = cc.Currency.DisplayName?.Text ?? cc.Currency.LocalId,
                IconUrl = _icons.Register("cur_" + cc.Currency.Id, cc.Currency.Icon),
                Required = cc.Quantity,
                Available = have,
                IsCurrency = true,
                Insufficient = have < cc.Quantity
            });
        }
        return list;
    }

    private static List<string> ExtractRewards(Rewards? r)
    {
        var list = new List<string>();
        if (r == null) return list;
        foreach (var i in r.Items) if (i.Item != null) list.Add($"{ShortNumber.Format(i.Quantity)} {SafePlural(i.Item.DisplayName, i.Quantity)}");
        foreach (var c in r.Currency) if (c.Currency != null) list.Add($"{ShortNumber.Format(c.Quantity)} {c.Currency.DisplayName?.Text ?? c.Currency.LocalId}");
        if (!string.IsNullOrWhiteSpace(r.CustomRewards?.Text)) list.Add(StripBbCode(r.CustomRewards.Text));
        return list;
    }

    /// <summary>
    /// The game writes when a bonus applies, and what it grows with, on lines of their own. Without them a small
    /// bonus per level reads as the whole bonus, and a conditional one as permanent.
    /// </summary>
    private static string DescribeModifier(string text, Condition? condition, ScalingFactor? scaling)
    {
        var notes = new List<string>();
        if (condition != null) notes.Add(condition.GetDescription(false, false));
        if (scaling != null) notes.Add(scaling.PerDescription);
        return StripBbCode(notes.Count == 0 ? text : $"{text} ({string.Join(" · ", notes)})");
    }

    private static List<string> ExtractModifierValues(ModifierValues? mv)
    {
        var list = new List<string>();
        if (mv == null) return list;
        foreach (var cm in mv.Component)
        {
            try { list.Add(DescribeModifier(cm.GetDescription(1.0), cm.Condition, cm.Scaling)); } catch { }
        }
        foreach (var gm in mv.Global)
        {
            try { list.Add(DescribeModifier(gm.GetDescription(1.0), gm.Condition, gm.Scaling)); } catch { }
        }
        foreach (var ce in mv.CombatEffect)
        {
            try
            {
                string effect = ce.Modifier.Effect.GetDescription(ce.Modifier.AppliesTo, ce.Chance).Replace("[effectIcon/]", "");
                list.Add(DescribeModifier($"{ce.Modifier.Trigger.Description} {effect}", ce.Condition, ce.Scaling));
            }
            catch { }
        }
        return list.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
    }

    private static List<string> ExtractModifierDescriptions(ModifierValues? mv) => ExtractModifierValues(mv);

    private int GetItemQty(Item? item) => (item != null && _bank != null) ? _bank.Inventory.GetQuantity(item) : 0;

    private long GetCurrencyQuantity(string localId)
    {
        if (_bank == null || _boundGame == null) return 0;
        var cur = _boundGame.Data.GetDataRegistryOutput<Currency>().GetAllObjects()
            .FirstOrDefault(c => c.LocalId == localId || c.Id.EndsWith(":" + localId, StringComparison.Ordinal));
        return cur != null ? _bank.Wallet.GetQuantity(cur) : 0;
    }

    private static bool AreConditionsMet(ConditionGroup? cg) => cg == null || cg.AreMet;

    private static List<string> ExtractConditions(ConditionGroup? cg)
    {
        var list = new List<string>();
        if (cg == null) return list;
        foreach (var c in cg.Conditions)
        {
            if (c.IsMet) continue;
            string txt = StripBbCode(c.GetDescription(false, false));
            if (!string.IsNullOrWhiteSpace(txt)) list.Add(txt);
        }
        return list;
    }

    private static double ComputeLevelProgress(ExperienceComponent? xp)
    {
        if (xp == null) return 0;
        if (xp.Level >= xp.LevelCap) return 1;
        double cur = xp.Table.GetXpForLevel(xp.Level);
        double next = xp.Table.GetXpForLevel(xp.Level + 1);
        return next > cur ? Math.Clamp((xp.Xp - cur) / (next - cur), 0, 1) : 1;
    }

    // As the game's own experience label: at the level cap it shows what the cap took.
    private static long NextLevelXp(ExperienceComponent? xp) =>
        xp == null ? 0 : (long)xp.Table.GetXpForLevel(xp.IsAtLevelCap ? xp.LevelCap : xp.Level + 1);

    private static long ComputeXpToNext(ExperienceComponent? xp)
    {
        if (xp == null || xp.IsAtLevelCap || xp.Level >= xp.LevelCap) return 0;
        if (xp.XpToNextLevel > 0) return (long)Math.Ceiling(xp.XpToNextLevel);
        double next = xp.Table.GetXpForLevel(xp.Level + 1);
        return Math.Max(0L, (long)Math.Ceiling(next - xp.Xp));
    }

    private Texture2D?[] ActiveSkillStandIns(ActionComponent act, GameEntity entity) => act switch
    {
        FishingActionComponent { CurrentRecipe: { } spot } => FishingSpotStandIns(spot, entity),
        WoodcuttingActionComponent { CuttingTree: { } tree } => [tree.Recipe.Product?.Item?.Icon, entity.Icon],
        MiningActionComponent { CurrentRock: { } rock } => [rock.Recipe.Product?.Item?.Icon, entity.Icon],
        HuntingActionComponent { CurrentAnimal: { } animal } => [animal.Animal.Icon, animal.Animal.Location?.Icon, entity.Icon],
        ArtisanActionComponent { CreatingRecipe: { } made } => [made.Recipe.Products.FirstOrDefault()?.Item?.Icon, entity.Icon],
        CookingActionComponent { CreatingRecipe: { } dish } => [dish.Recipe.Products.FirstOrDefault()?.Item?.Icon, entity.Icon],
        HerbloreActionComponent { CreatingRecipe: { } potion } => [potion.Recipe.Products.FirstOrDefault()?.Item?.Icon, entity.Icon],
        _ => [entity.Icon]
    };

    private static bool HasActiveSkillAction(GameEntity entity) =>
        entity.Components.Values.Any(c => c is ActionComponent && c is not CombatActionComponent);

    private static string SafePlural(GamesByMalcs.Melvor2.Localization.PluralString? ps, int count) =>
        ps?.GetPluralText(count) ?? "";

    private static string StripBbCode(string s) => ShortNumber.UseCommonUnits(BbCode.Strip(s));

    private static string GetLocale()
    {
        try { return TranslationServer.GetLocale() ?? "en"; }
        catch { return "en"; }
    }

    private static bool IsChinese(string locale) =>
        locale.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    private bool IsSkillDisplayed(GameEntity entity) =>
        !_skillNavOptions.TryGetValue(entity.Id, out var opt) || AreConditionsMet(opt.DisplayRequirements);

    private bool IsSkillUnlocked(GameEntity entity) =>
        !_skillNavOptions.TryGetValue(entity.Id, out var opt) || AreConditionsMet(opt.Requirements);

    private List<string> GetSkillUnlockConditions(GameEntity entity) =>
        _skillNavOptions.TryGetValue(entity.Id, out var opt) ? ExtractConditions(opt.Requirements) : new List<string>();

    private FishingBaitDto BuildFishingBait(FishingBaitComponent bait) => new()
    {
        SelectedItemId = bait.SelectedBait?.Id,
        Options = bait.BaitItems.Select(i => new SupplyOptionDto
        {
            Id = i.Id,
            Name = SafePlural(i.DisplayName, 1),
            IconUrl = _icons.Register("item_" + i.Id, i.Icon),
            Quantity = GetItemQty(i),
            Effects = i.Capabilities.TryGet<FishingBaitCapability>(out var cap) ? ExtractModifierValues(cap?.Bonuses) : new()
        }).ToList()
    };

    /// <summary>
    /// Null while the spot is locked, because the game shows "???" for its fish until then.
    /// The game lists each fish's share among the fish; times the fish chance it is comparable with junk and other spots.
    /// </summary>
    private FishingSpotDto? BuildFishingSpot(ActiveFishingRecipe spot)
    {
        if (!AreConditionsMet(spot.Recipe.Requirements)) return null;

        ItemChanceDto Chance(Item item, double chance) => new()
        {
            Id = item.Id,
            Name = SafePlural(item.DisplayName, 1),
            IconUrl = _icons.Register("item_" + item.Id, item.Icon),
            Chance = chance
        };

        var products = spot.Recipe.RandomProducts;
        double fishChance = spot.Stats.FishChance.Value;
        double junkChance = spot.Stats.JunkChance.Value;
        return new FishingSpotDto
        {
            Fish = products.Items.Select(p => Chance(p.Item, fishChance * products.GetItemChance(p))).ToList(),
            Junk = junkChance > 0 && spot.Recipe.JunkItem != null ? Chance(spot.Recipe.JunkItem, junkChance) : null,
            Specials = spot.Stats.SpecialProductChances.Values.Select(n => Chance(n.Value.Item, n.Value.Chance)).ToList(),
            PriorityItemId = spot.PriorityProduct?.Id,
            PriorityUnlocked = AreConditionsMet(spot.Location.PriorityRequirements),
            PriorityConditions = ExtractConditions(spot.Location.PriorityRequirements)
        };
    }

    private ItemAmountDto ItemAmount(Item item, long quantity, double chance = 1) => new()
    {
        Name = SafePlural(item.DisplayName, (int)Math.Min(int.MaxValue, quantity)),
        IconUrl = _icons.Register("item_" + item.Id, item.Icon),
        Quantity = quantity,
        Chance = chance
    };

    private AgilityCourseDto BuildAgilityCourse(AgilityActionComponent ag, ActiveAgilityCourse course, bool zh)
    {
        var dto = new AgilityCourseDto
        {
            SelectedPathId = course.SelectedPath?.Path.Id,
            RunningPathId = ag.IsStarted && ag.CurrentCourse == course ? ag.CurrentPath?.Path.Id : null,
            PlayerHp = ag.Health.Current,
            Paths = course.Course.Paths.Select(p => course.ActivePaths[p]).Select(p => new AgilityPathDto
            {
                Id = p.Path.Id,
                Name = p.Path.DisplayName?.Text ?? p.Path.LocalId,
                SuccessChance = p.GetTotalSuccessChance(),
                Seconds = Math.Round(p.GetTotalInterval() / 1000.0, 2),
                Xp = p.Stats.Experience.XpToAdd.Value,
                MaxDamage = p.GetMaxDamageOnFail()
            }).ToList()
        };
        if (course.SelectedPath is not { } path) return dto;

        // Obstacles with a shortcut are always passed, so they say nothing about what to train.
        dto.Techniques = path.Obstacles.Where(o => !o.ShortcutCreated)
            .GroupBy(o => (o.Obstacle.IsTrap, Technique: o.Obstacle.IsTrap ? null : o.Obstacle.Technique))
            .Select(g => new AgilityTechniqueDto
            {
                Name = g.Key.IsTrap ? (zh ? "陷阱" : "Trap") : g.Key.Technique?.DisplayName?.Text ?? (zh ? "無技巧" : "No technique"),
                IconUrl = g.Key.Technique is { } t ? _icons.Register("tech_" + t.Id, t.Icon) : null,
                IsTrap = g.Key.IsTrap,
                Level = g.Key.Technique is { } lt && ag.TechniquesComponent.ActiveTechniques.TryGetValue(lt, out var active) ? active.Experience.Level : 0,
                Count = g.Count(),
                Difficulty = g.Key.Technique == null ? 0 : (int)g.Max(o => o.Stats.ObstacleDifficulty.Value),
                LowestChance = g.Min(o => o.GetSuccessChance())
            }).OrderBy(t => t.LowestChance).ToList();
        dto.Rewards = path.Stats.ItemRewards.Values.Select(n => ItemAmount(n.Value.Item, n.Value.Quantity))
            .Concat(path.Stats.CurrencyRewards.Values.Select(n => new ItemAmountDto
            {
                Name = n.Value.Currency.DisplayName?.Text ?? n.Value.Currency.LocalId,
                IconUrl = _icons.Register("cur_" + n.Value.Currency.Id, n.Value.Currency.Icon),
                Quantity = n.Value.Quantity
            })).ToList();
        dto.TimedRewards = (course.Course.TimedCompletionRewards ?? Enumerable.Empty<TimedItemCurrencyRewards>())
            .OrderBy(r => r.TimeInMS)
            .Select(r => new TimedRewardDto
            {
                WithinSeconds = r.TimeInMS / 1000.0,
                Chance = r.Chance,
                Items = r.Items.Select(i => ItemAmount(i.Item, i.Quantity)).ToList()
            }).ToList();
        dto.Finds = path.Stats.ObstacleRewards.Values.Select(n => ItemAmount(n.Value.Item, n.Value.Quantity, n.Value.Chance)).ToList();
        return dto;
    }

    private AstrologyBonusDto? BuildAstrologyBonus(ActiveBonusesEvent? bonus) => bonus == null ? null : new()
    {
        Id = bonus.Event.Id,
        Name = SafePlural(bonus.Event.DisplayName, 1),
        IconUrl = _icons.Register("astro_" + bonus.Event.Id, bonus.Event.Icon),
        Effects = ExtractModifierValues(bonus.Event.Bonuses),
        ChargesLeft = bonus.ChargesLeft,
        IsActivated = bonus.IsActivated
    };

    private ConstellationDto BuildConstellation(ActiveAstrologyConstellation c)
    {
        var data = c.Constellation;
        var steps = data.MinorNodeUnlockKnowledge;
        int reached = c.AvailableMinorNodeCount;
        bool moreMajor = c.AvailableMajorNodeCount < data.MajorNodes.Count && c.MinorNodeUnlockCount < data.MinorNodes.Count;
        return new ConstellationDto
        {
            Xp = c.Stats.Experience.XpToAdd.Value,
            KnowledgePerStudy = c.Stats.Knowledge.Value,
            Knowledge = c.Knowledge,
            PreviousNodeKnowledge = reached > 0 && reached <= steps.Count ? steps[reached - 1] : 0,
            NextNodeKnowledge = reached < steps.Count ? steps[reached] : null,
            MinorNodes = new() { Unlocked = c.MinorNodeUnlockCount, Total = data.MinorNodes.Count, Available = c.UnlockableMinorNodeCount, CanUnlock = c.CanUnlockAnyMinorNode },
            MajorNodes = new() { Unlocked = c.MajorNodeUnlockCount, Total = data.MajorNodes.Count, Available = c.UnlockableMajorNodeCount, CanUnlock = c.CanUnlockAnyMajorNode },
            MinorNodesUntilMajor = moreMajor ? data.MinorNodesPerMajorNode - c.MinorNodeUnlockCount % data.MinorNodesPerMajorNode : null,
            // A skill the game does not list yet would be a spoiler.
            Skills = data.Entities.Where(IsSkillDisplayed).Select(e => new ItemAmountDto
            {
                Name = e.DisplayName?.Text ?? e.LocalId,
                IconUrl = _icons.Register("entity_" + e.Id, e.Icon)
            }).ToList()
        };
    }

    private RecipeCountInfoDto BuildFishingItemInfo(GameEntity entity, ActiveFishingRecipe rec, bool zh)
    {
        long owned = 0;
        if (rec.PriorityProduct != null)
        {
            owned = GetItemQty(rec.PriorityProduct);
        }
        else if (rec.Recipe.RandomProducts != null)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var wp in rec.Recipe.RandomProducts.Items)
            {
                if (wp.Item != null && seen.Add(wp.Item.Id))
                    owned += GetItemQty(wp.Item);
            }
        }

        var info = new RecipeCountInfoDto { Owned = owned };
        if (entity is FishingEntity fe && fe.BaitComponent?.SelectedBait != null)
        {
            int qty = GetItemQty(fe.BaitComponent.SelectedBait);
            if (qty > 0)
            {
                info.EquippedSupplyLabel = zh ? $"誘餌 ({SafePlural(fe.BaitComponent.SelectedBait.DisplayName, qty)})" : $"Bait ({SafePlural(fe.BaitComponent.SelectedBait.DisplayName, qty)})";
                info.EquippedSupplyCount = qty;
            }
        }
        else if (entity is FishingEntity fe2)
        {
            var tbBait = FindToolbeltSupply(fe2.Toolbelt, cap => cap != null && cap.FitsInSlot?.Id?.Contains("Bait", StringComparison.OrdinalIgnoreCase) == true);
            if (tbBait.HasValue && tbBait.Value.Quantity > 0)
            {
                info.EquippedSupplyLabel = zh ? $"誘餌 ({tbBait.Value.Name})" : $"Bait ({tbBait.Value.Name})";
                info.EquippedSupplyCount = tbBait.Value.Quantity;
            }
        }
        return info;
    }

    /// <summary>The game names an unlocked animal but blackens its picture until the first one is trapped.</summary>
    private static bool IsAnimalDiscovered(ActiveHuntingAnimal animal) =>
        animal.JournalEntry.JournalComponent.AnimalTrapped?.GetValue(animal.Animal) > 0;

    private RecipeCountInfoDto BuildHuntingItemInfo(ActiveHuntingAnimal animal, bool zh)
    {
        var info = new RecipeCountInfoDto { Owned = GetItemQty(animal.Animal.Products.FirstOrDefault()?.Item) };
        if (!animal.TraplessEnabled && animal.SelectedTrap is { } trap && GetItemQty(trap) is > 0 and var qty)
        {
            info.EquippedSupplyLabel = zh ? $"陷阱 ({SafePlural(trap.DisplayName, qty)})" : $"Trap ({SafePlural(trap.DisplayName, qty)})";
            info.EquippedSupplyCount = qty;
        }
        return info;
    }

    /// <summary>Why the game would refuse to hunt this animal now. Null when it can start.</summary>
    private static string? TrapProblem(HuntingActionComponent hu, ActiveHuntingAnimal animal, bool zh)
    {
        if (hu.CanTrackAnimal(animal)) return null;
        return animal.SelectedTrap == null ? (zh ? "未選擇陷阱" : "No Trap selected") : (zh ? "陷阱不足" : "Not enough Traps");
    }

    private SupplyOptionDto BuildTrapOption(Item trap, bool zh)
    {
        var option = new SupplyOptionDto
        {
            Id = trap.Id,
            Name = SafePlural(trap.DisplayName, 1),
            IconUrl = _icons.Register("item_" + trap.Id, trap.Icon),
            Quantity = GetItemQty(trap)
        };
        option.Effects.AddRange(DescribeTrapEffects(trap, zh));
        return option;
    }

    private static List<string> DescribeTrapEffects(Item trap, bool zh)
    {
        if (!trap.Capabilities.TryGet<HuntingTrapCapability>(out var cap) || cap == null) return new();
        var list = ExtractModifierValues(cap.TrapBonuses?.CreateModifiers(null));
        list.AddRange(ExtractModifierValues(cap.FailBonuses?.CreateModifiers(null))
            .Select(e => (zh ? "每連續失敗一次誘捕：" : "For each consecutive Trapping fail: ") + e));
        return list;
    }

    private HuntingTrapDto BuildHuntingTrap(ActiveHuntingAnimal animal) => new()
    {
        SelectedItemId = animal.SelectedTrap?.Id,
        OptionIds = animal.CompatibleTraps.Select(i => i.Id).ToList(),
        Trapless = !animal.Animal.EnableTrapless ? null : new TraplessHuntingDto
        {
            IsEnabled = animal.TraplessEnabled,
            IsUnlocked = AreConditionsMet(animal.Animal.TraplessRequirements),
            UnlockConditions = ExtractConditions(animal.Animal.TraplessRequirements),
            Effects = ExtractModifierValues(animal.TraplessBonuses)
        }
    };

    private static (string Name, int Quantity)? FindToolbeltSupply(ToolbeltComponent? tb, Func<ToolbeltCapability?, bool> predicate)
    {
        if (tb == null) return null;
        for (int x = tb.GridRangeX.Item1; x <= tb.GridRangeX.Item2; x++)
        {
            for (int y = tb.GridRangeY.Item1; y <= tb.GridRangeY.Item2; y++)
            {
                if (tb.TryGetSlotAtPosition(x, y, out var iface) && iface is ActiveToolbeltSlot active && active.Equipped != null && active.Quantity > 0)
                {
                    if (predicate(active.Equipped.Toolbelt))
                        return (SafePlural(active.Equipped.Item.DisplayName, active.Quantity), active.Quantity);
                }
            }
        }
        return null;
    }

    private static AutoEatMode ParseEatMode(string s) => s.ToLowerInvariant() switch
    {
        "optimal" => AutoEatMode.Optimal,
        "custom" => AutoEatMode.Custom,
        _ => AutoEatMode.Default
    };
}
