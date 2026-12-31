using System.Runtime.CompilerServices;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Characters;
using GamesByMalcs.Melvor2.Components.CombatLevels;
using GamesByMalcs.Melvor2.Components.Equipment;
using GamesByMalcs.Melvor2.Entities.Combat;
using GamesByMalcs.Melvor2.Modifiers;
using GamesByMalcs.Melvor2.Stats;
using Melvor2Remote.Core;

namespace Melvor2Remote.GameBridge;

/// <summary>Reads how each stance of the current weapon does against the current enemy, and can pick the best one.</summary>
public sealed class StanceController
{
    private (Enemy? Enemy, WeaponType? Weapon, CombatActionState State) _picked;

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_Modifiers")]
    private static extern ModifierSystem GetModifiers(Game game);

    /// <summary>
    /// The chance to hit with each stance, in the weapon's order. The game only works it out for the stance in use.
    /// Null when there is no enemy. The enemy is known from when it starts spawning.
    /// </summary>
    public static List<double>? ReadHitChances(Game game, CombatEntity combat, WeaponType weapon)
    {
        if (!combat.Action.IsStarted || combat.Enemy.Enemy == null) return null;
        var player = combat.Player;
        var stats = player.Stats;
        var modifiers = GetModifiers(game);
        var chances = new List<double>();
        foreach (var stance in weapon.Stances)
        {
            if (!stats.ModifiedCombatStatTotals.Dict.TryGetValue(stance.AccuracyStat, out var bonus)
                || !combat.Enemy.Stats.EvasionRatings.Dict.TryGetValue(stance, out var evasion)) return null;
            var context = new CharacterModifierContext(player, stance.CombatStyle, stance, null, null, null, null, stats.Element.Value);
            int accuracy = StanceAdvisor.Accuracy(
                CombatLevelRatio.ComputeLevel(stance.CombatStyle.AccuracyRatingLevels, stats.ModifiedCombatLevels.Dict),
                bonus.Value,
                Total(modifiers, CharacterStats.DefaultModifiable.PercentAccuracyRating, context),
                stats.DarknessPenalty.Value);
            chances.Add(StanceAdvisor.HitChance(accuracy, evasion.Value, Total(modifiers, TargetCharacterStats.DefaultModifiable.FlatHitChance, context)));
        }
        return chances;
    }

    /// <summary>
    /// Picks once per enemy and per weapon. Between those the choice stays, so a change made in the game is not
    /// undone in the middle of a fight.
    /// </summary>
    public void Tick(Game game, CombatEntity combat)
    {
        var weapon = combat.Equipment.CurrentWeapon?.Weapon?.Type;
        var enemy = combat.Action.IsStarted ? combat.Enemy.Enemy : null;
        var now = (enemy, weapon, combat.Action.State);
        if (now == _picked) return;
        _picked = now;
        if (enemy == null || weapon == null || weapon.Stances.Count < 2) return;

        var chances = ReadHitChances(game, combat, weapon);
        if (chances == null) return;
        int current = weapon.Stances.IndexOf(combat.Player.GetSelectedStance(weapon));
        int best = StanceAdvisor.Pick(chances, current);
        if (best != current && best >= 0) combat.Player.SetSelectedStance(weapon, weapon.Stances[best]);
    }

    /// <summary>Forgets the last pick, so the next tick picks again.</summary>
    public void Reset() => _picked = default;

    private static double Total(ModifierSystem modifiers, ModifiableStat stat, CharacterModifierContext context)
    {
        var query = modifiers.CreateQueryForStat(stat, context);
        try { return query.Total; }
        finally { query.Destroy(); }
    }
}
