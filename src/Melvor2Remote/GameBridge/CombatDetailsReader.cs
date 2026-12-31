using GamesByMalcs.Melvor2.Components.Characters;
using GamesByMalcs.Melvor2.Entities.Combat;
using GamesByMalcs.Melvor2.Modifiers;
using Melvor2Remote.Core;

namespace Melvor2Remote.GameBridge;

/// <summary>Reads the numbers the game's own combat screen shows for both sides, worked out the way it does.</summary>
public sealed class CombatDetailsReader(Func<string, Godot.Texture2D?, string?> registerIcon, Func<ModifierValues, List<string>> describe)
{
    private (Enemy Enemy, object? Weapon, CombatDetailsDto Details)? _last;

    public CombatDetailsDto? Read(CombatEntity combat)
    {
        var enemy = combat.Enemy;
        if (!combat.Action.IsStarted || enemy.Enemy == null) return null;
        var weapon = combat.Equipment.CurrentWeapon?.Weapon;

        // Neither side has a target while the next enemy spawns. The same enemy keeps its numbers, so they do not blink after every kill.
        if (!combat.Player.HasTarget && _last is { } last && last.Enemy == enemy.Enemy && ReferenceEquals(last.Weapon, weapon)) return last.Details;

        var details = new CombatDetailsDto { Player = ReadSide(combat.Player), Enemy = ReadSide(enemy) };
        CombatDetailsDto.HideWithoutEffect(details);
        AddMatchups(combat.Action, combat.Player.Stats, enemy.Stats, details);
        if (combat.Player.HasTarget) _last = (enemy.Enemy, weapon, details);
        return details;
    }

    /// <summary>The biggest hit over every attack the side can use on its target. Null without a target.</summary>
    public static int? ReadMaxHit(CharacterComponent side) => side.HasTarget ? ReadDamage(side)?.Max : null;

    private static CombatantDto ReadSide(CharacterComponent side)
    {
        var dto = new CombatantDto { TurnSeconds = side.Stats.AttackInterval.Value / 1000.0 };
        if (!side.HasTarget) return dto;
        dto.HitChance = Math.Round(side.TargetStats!.HitChance.Value * 100, 1);
        if (ReadDamage(side) is { } damage) (dto.MinHit, dto.MaxHit) = damage;
        // This side's own resistance is part of what its opponent faces.
        var opponent = side.Target!;
        if (opponent.TargetStats?.DefenderResistances.Dict.TryGetValue(opponent.DamageType, out var resistance) == true)
            dto.Resistance = Math.Round(resistance.Value * 100, 1);
        return dto;
    }

    /// <summary>
    /// Smallest and biggest hit over every attack the side can use, after the target's resistance and armour. Same sums as
    /// the game's AllAttacksDamageWatcher, without subscribing to events on every read.
    /// </summary>
    private static (int Min, int Max)? ReadDamage(CharacterComponent side)
    {
        int min = int.MaxValue, max = -1;
        foreach (var available in side.AvailableAttacks)
        {
            var attack = available.Attack;
            var type = attack.DamageType ?? side.DamageType;
            foreach (var hit in attack.Hits)
            {
                int low = 0, high = 0;
                foreach (var part in hit.Damage)
                {
                    var source = part.Character == AttackCharacter.Defender ? side.Target! : side;
                    int most = part.Formula.ComputeMaximum(source);
                    high += most;
                    low += part.Formula.HasMinimum ? part.Formula.ComputeMinimum(source) : most;
                }
                min = Math.Min(min, side.ModifyAttackDamage(low, type).Modified);
                max = Math.Max(max, side.ModifyAttackDamage(high, type).Modified);
            }
        }
        return max < 0 ? null : (min, max);
    }

    // The game lists a bonus only for pairs that have one. Every other pair is left out.
    private void AddMatchups(CombatActionComponent action, CharacterStats player, CharacterStats enemy, CombatDetailsDto details)
    {
        var (style, enemyStyle) = (player.CombatStyle.Value, enemy.CombatStyle.Value);
        var styleBonuses = action.GetCombatTriangleBonuses(style, enemyStyle, true);
        if (styleBonuses.Count > 0)
            details.Matchups.Add(new CombatMatchupDto
            {
                Kind = "style",
                PlayerName = style.DisplayName.Text,
                PlayerIconUrl = registerIcon("style_" + style.Id, style.Icon),
                EnemyName = enemyStyle.DisplayName.Text,
                EnemyIconUrl = registerIcon("style_" + enemyStyle.Id, enemyStyle.Icon),
                Advantage = Side(action.GetCombatTriangleKind(style, enemyStyle, true)),
                Effects = styleBonuses.SelectMany(b => describe(b.Bonuses)).ToList()
            });

        var (element, enemyElement) = (player.Element.Value, enemy.Element.Value);
        var elementBonuses = action.GetElementalBonuses(element, enemyElement, true);
        if (elementBonuses.Count > 0)
            details.Matchups.Add(new CombatMatchupDto
            {
                Kind = "element",
                PlayerName = element.DisplayName.Text,
                PlayerIconUrl = registerIcon("element_" + element.Id, element.Icon),
                EnemyName = enemyElement.DisplayName.Text,
                EnemyIconUrl = registerIcon("element_" + enemyElement.Id, enemyElement.Icon),
                Advantage = Side(action.GetElementalBonusKind(element, enemyElement, true)),
                Effects = elementBonuses.SelectMany(b => describe(b.Bonuses)).ToList()
            });
    }

    private static string Side(BonusKind kind) => kind switch
    {
        BonusKind.Positive => "player",
        BonusKind.Negative => "enemy",
        _ => ""
    };
}
