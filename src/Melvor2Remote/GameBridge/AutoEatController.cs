using System.Runtime.CompilerServices;
using System.Text.Json;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.CombatEffects;
using GamesByMalcs.Melvor2.Data;
using GamesByMalcs.Melvor2.Entities.Combat;
using GamesByMalcs.Melvor2.Localization;
using GamesByMalcs.Melvor2.Modifiers;
using Melvor2Remote.Core;

namespace Melvor2Remote.GameBridge;

public sealed record AutoEatPlan(
    AutoEatMode Mode,
    int TriggerHp,
    double TriggerPercent,
    int FoodsToEatNow,
    int FoodCountTypical,
    int ProjectedHpAfterEat,
    bool IncludesCrit,
    bool OneShotWarning,
    bool OverridesVanillaThreshold,
    string Summary);

/// <summary>
/// Pure math engine for Default / Optimal / Custom auto-eat decisions.
/// Decoupled from Godot so thousands of randomized combat states can be unit-tested.
/// </summary>
public static class AutoEatPlanner
{
    public const double MinimumSafetyFloorRatio = 0.05;

    /// <summary>
    /// The enemy hit to plan for. The basic max hit misses special attacks that hit harder, and the game's own figure
    /// is lower with resistance. The higher one never makes the player eat later than the basic max hit alone.
    /// </summary>
    public static int EnemyHitToPlanFor(int basicMaxHit, int? maxHitOverAllAttacks) =>
        Math.Max(0, Math.Max(basicMaxHit, maxHitOverAllAttacks ?? 0));

    public static AutoEatPlan Compute(
        AutoEatMode mode,
        int customPercent,
        int playerHp,
        int playerMaxHp,
        int enemyMaxHit,
        double enemyCritChance,
        double enemyCritMultiplier,
        int foodHealAmount,
        double vanillaThresholdRatio,
        double vanillaLimitRatio,
        double autoEatEfficiency,
        string locale = "en")
    {
        bool zh = locale.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        playerMaxHp = Math.Max(1, playerMaxHp);
        playerHp = Math.Clamp(playerHp, 0, playerMaxHp);
        foodHealAmount = Math.Max(0, foodHealAmount);
        vanillaThresholdRatio = Math.Clamp(vanillaThresholdRatio, 0.0, 0.99);
        vanillaLimitRatio = Math.Clamp(vanillaLimitRatio, vanillaThresholdRatio, 1.0);
        int effAutoHeal = Math.Max(0, (int)Math.Floor(foodHealAmount * Math.Max(0.0, autoEatEfficiency)));

        bool includesCrit = enemyCritChance > 0.0001 && enemyCritMultiplier > 1.0001;
        int enemyMaxHitInclCrit = includesCrit
            ? (int)Math.Ceiling(enemyMaxHit * enemyCritMultiplier)
            : Math.Max(0, enemyMaxHit);

        int floorHp = (int)Math.Ceiling(playerMaxHp * MinimumSafetyFloorRatio);

        if (mode == AutoEatMode.Default)
        {
            int triggerHp = (int)Math.Ceiling(playerMaxHp * vanillaThresholdRatio);
            int limitHp = (int)Math.Ceiling(playerMaxHp * vanillaLimitRatio);
            int eatCount = 0;
            int typicalCount = 0;
            if (effAutoHeal > 0)
            {
                if (playerHp <= triggerHp && playerHp > 0)
                    eatCount = Math.Max(1, (int)Math.Ceiling((double)Math.Max(0, limitHp - playerHp) / effAutoHeal));
                typicalCount = Math.Max(1, (int)Math.Ceiling((double)Math.Max(0, limitHp - triggerHp) / effAutoHeal));
            }
            int projected = Math.Min(playerMaxHp, playerHp + eatCount * effAutoHeal);
            bool oneShot = enemyMaxHitInclCrit >= playerMaxHp;
            string msg = zh
                ? $"≤{triggerHp} 補血（遊戲預設 {(vanillaThresholdRatio * 100):0.#}%）"
                : $"Eat at ≤{triggerHp} HP (default {(vanillaThresholdRatio * 100):0.#}%)";
            return new AutoEatPlan(mode, triggerHp, vanillaThresholdRatio * 100.0, eatCount, typicalCount, projected, includesCrit, oneShot, false, msg);
        }

        if (mode == AutoEatMode.Optimal)
        {
            // Trigger at max(enemyMaxHitInclCrit, 5% of maxHP)
            int triggerHp = Math.Max(enemyMaxHitInclCrit, floorHp);
            triggerHp = Math.Clamp(triggerHp, floorHp, playerMaxHp);
            double triggerPct = (double)triggerHp / playerMaxHp * 100.0;
            bool oneShot = enemyMaxHitInclCrit >= playerMaxHp;

            int eatNow = 0;
            int typical = 1;
            if (foodHealAmount > 0)
            {
                // Eat only enough food to exceed triggerHp (normally 1 food).
                int deficitNow = Math.Max(0, triggerHp + 1 - playerHp);
                if (playerHp <= triggerHp && playerHp > 0)
                {
                    eatNow = Math.Max(1, (int)Math.Ceiling((double)deficitNow / foodHealAmount));
                }
                // Typical from exactly at triggerHp: how many foods to exceed triggerHp.
                int typicalDeficit = 1; // at triggerHp, need at least +1 HP above trigger
                typical = Math.Max(1, (int)Math.Ceiling((double)typicalDeficit / foodHealAmount));
                // Guard: if player has been hit below trigger by a full max hit, count could be > 1.
                int worstDropHp = Math.Max(1, triggerHp - enemyMaxHitInclCrit);
                if (worstDropHp + foodHealAmount <= triggerHp)
                    typical = Math.Max(1, (int)Math.Ceiling((double)(triggerHp + 1 - worstDropHp) / foodHealAmount));
            }
            else
            {
                typical = 0;
            }

            int projected = Math.Min(playerMaxHp, (playerHp <= triggerHp ? playerHp : triggerHp) + (playerHp <= triggerHp ? eatNow : typical) * foodHealAmount);
            string critTag = includesCrit ? (zh ? "・含爆擊" : " incl. crit") : "";
            string msg = oneShot
                ? (zh ? $"警告：單擊 {enemyMaxHitInclCrit} ≥ 血量上限{critTag}" : $"Warning: hit {enemyMaxHitInclCrit} ≥ max HP{critTag}")
                : (zh
                    ? $"≤{triggerHp} 進食 ×{typical}（補到 {projected}{critTag}）"
                    : $"At ≤{triggerHp} HP eat {typical} (→ {projected}{critTag})");

            bool overridesVanilla = (double)triggerHp / playerMaxHp < vanillaThresholdRatio - 0.0001 ||
                                    (double)triggerHp / playerMaxHp > vanillaThresholdRatio + 0.0001;

            return new AutoEatPlan(mode, triggerHp, triggerPct, eatNow, typical, projected, includesCrit, oneShot, overridesVanilla, msg);
        }

        // Custom mode: slider 5..95%, eat as many as fit without overflowing maxHp (at least 1).
        double customRatio = Math.Clamp(customPercent, 5, 95) / 100.0;
        int customTriggerHp = Math.Clamp((int)Math.Ceiling(playerMaxHp * customRatio), floorHp, playerMaxHp);
        int customEatNow = 0;
        int customTypical = 0;
        if (foodHealAmount > 0)
        {
            if (playerHp <= customTriggerHp && playerHp > 0)
            {
                int fit = (playerMaxHp - playerHp) / foodHealAmount;
                customEatNow = Math.Max(1, fit);
            }
            int fitTypical = (playerMaxHp - customTriggerHp) / foodHealAmount;
            customTypical = Math.Max(1, fitTypical);
        }
        int customProjected = Math.Min(playerMaxHp, (playerHp <= customTriggerHp ? playerHp : customTriggerHp) + (playerHp <= customTriggerHp ? customEatNow : customTypical) * foodHealAmount);
        bool customOneShot = enemyMaxHitInclCrit >= playerMaxHp;
        string customMsg = zh
            ? $"≤{customTriggerHp}（{customPercent}%）進食 ×{customTypical}（補到 {customProjected}）"
            : $"At ≤{customTriggerHp} ({customPercent}%) eat {customTypical} (→ {customProjected})";

        return new AutoEatPlan(
            mode,
            customTriggerHp,
            customRatio * 100.0,
            customEatNow,
            customTypical,
            customProjected,
            includesCrit,
            customOneShot,
            Math.Abs(customRatio - vanillaThresholdRatio) > 0.0001,
            customMsg);
    }
}

/// <summary>
/// Runtime controller applying Optimal / Custom auto-eat threshold adjustments via
/// the game's ModifierSystem (non-persistent, cleanly removed on combat stop or Default mode).
/// </summary>
public sealed class AutoEatController
{
    private sealed class ModifierSource : INamedObject
    {
        public ILocalizedString DisplayName { get; } = new LocalizedString("Melvor2Remote Auto-Eat");
    }

    private static readonly ModifierSource Source = new();
    private Game? _boundGame;
    private ModifierValues? _thresholdValues;
    private bool _modifierApplied;
    private double _lastDelta;

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_Modifiers")]
    private static extern ModifierSystem GetModifiers(Game game);

    /// <summary>The game's own eating line, with the shop's upgrades but without what this class changed.</summary>
    public double GameThreshold(double current) => Math.Clamp(current - (_modifierApplied ? _lastDelta : 0.0), 0.0, 0.99);

    public void Restore(Game? game)
    {
        if (game != null && _modifierApplied)
        {
            try { GetModifiers(game).Remove(Source); } catch { }
        }
        _modifierApplied = false;
        _lastDelta = 0;
    }

    public void Tick(Game game, CombatEntity combat, AutoEatMode mode, int customPercent, int enemyMaxHit, double enemyCritChance, double enemyCritMultiplier, int foodHealAmount, bool isFighting)
    {
        if (!ReferenceEquals(_boundGame, game))
        {
            _boundGame = game;
            _thresholdValues = null;
            _modifierApplied = false;
            _lastDelta = 0;
        }

        if (!isFighting || mode == AutoEatMode.Default)
        {
            Restore(game);
            return;
        }

        var food = combat.Food;
        if (food.Stats == null) return;
        double baseThreshold = food.BaseAutoEatThreshold;
        int playerHp = combat.Player.Health.Current;
        int playerMaxHp = Math.Max(1, combat.Player.Health.Max);

        // Vanilla threshold without our own modifier.
        double currentVanilla = GameThreshold(food.Stats.AutoEatThreshold.Value);
        if (currentVanilla <= 0.0) currentVanilla = baseThreshold;

        var plan = AutoEatPlanner.Compute(
            mode,
            customPercent,
            playerHp,
            playerMaxHp,
            enemyMaxHit,
            enemyCritChance,
            enemyCritMultiplier,
            foodHealAmount,
            currentVanilla,
            food.Stats.AutoEatLimit.Value,
            food.Stats.AutoEatEfficiency.Value,
            locale: "en"); // Only the summary text is localized, and it is not used here.

        // Lower (or adjust) the in-game threshold modifier to 0 while fighting in Optimal/Custom
        // so the game's built-in 25% auto-eat never fires before our target line (we keep a 5% floor safety).
        double desiredGameThresholdRatio = Math.Clamp(AutoEatPlanner.MinimumSafetyFloorRatio, 0.0, currentVanilla);
        double delta = desiredGameThresholdRatio - currentVanilla;

        try
        {
            if (Math.Abs(delta) > 0.0005 && EnsureThresholdModifier(game))
            {
                if (!_modifierApplied || Math.Abs(delta - _lastDelta) > 0.0005)
                {
                    GetModifiers(game).AddOrUpdate(Source, _thresholdValues!, delta);
                    _modifierApplied = true;
                    _lastDelta = delta;
                }
            }
            else if (_modifierApplied && Math.Abs(delta) <= 0.0005)
            {
                Restore(game);
            }
        }
        catch
        {
            // Never crash combat loop if game internals change in future patches.
        }

        // Trigger manual eat immediately if HP dropped to or below plan.TriggerHp.
        if (playerHp > 0 && plan.FoodsToEatNow > 0 && food.SelectedFood != null)
        {
            int maxEats = Math.Min(plan.FoodsToEatNow, 16);
            for (int i = 0; i < maxEats; i++)
            {
                if (combat.Player.Health.Current >= playerMaxHp) break;
                if (mode == AutoEatMode.Optimal && combat.Player.Health.Current > plan.TriggerHp) break;
                food.ManualEat();
            }
        }
    }

    private bool EnsureThresholdModifier(Game game)
    {
        if (_thresholdValues != null) return true;
        try
        {
            const string json = """
                {
                  "Stat": { "StatsType": "MelvorBase:CombatFood", "Name": "FlatAutoEatThreshold" },
                  "Value": 1,
                  "LocalContext": { "Component": { "Entity": "MelvorBase:Combat", "Component": "Food" } },
                  "FromContext": null,
                  "Condition": null,
                  "Scaling": null
                }
                """;
            using var doc = JsonDocument.Parse(json);
            var val = new ComponentModifierValue(game.Data, doc.RootElement);
            _thresholdValues = new ModifierValues(
                new List<GlobalModifierValue>(),
                new List<ComponentModifierValue> { val },
                new List<CombatEffectModifierValue>());
            return true;
        }
        catch
        {
            return false;
        }
    }
}
