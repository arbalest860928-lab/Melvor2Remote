using System.Runtime.CompilerServices;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components;
using GamesByMalcs.Melvor2.Components.Characters;
using GamesByMalcs.Melvor2.Components.Characters.Conditions;
using GamesByMalcs.Melvor2.Components.CombatAreas;
using GamesByMalcs.Melvor2.Components.CombatAreas.Conditions;
using GamesByMalcs.Melvor2.Components.CombatEffects;
using GamesByMalcs.Melvor2.Components.CombatPassives;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Components.SlayerTasks.Conditions;
using GamesByMalcs.Melvor2.Conditions;
using GamesByMalcs.Melvor2.Data;
using GamesByMalcs.Melvor2.Entities.Combat;
using GamesByMalcs.Melvor2.Modifiers;
using GamesByMalcs.Melvor2.ScalingFactors;
using GamesByMalcs.Melvor2.Stats;

namespace Melvor2Remote.GameBridge;

/// <summary>
/// A private copy of the bonuses that decide a fight, for working out fights that are not going on. The game's own
/// bonuses are only read, never changed. Leaves out what belongs to the current fight: its area, enemy and stance.
/// </summary>
public sealed class ModifierSandbox : IDisposable
{
    /// <summary>The fight to work out. Conditions about a fight are checked against this one, not the one going on.</summary>
    public sealed record Fight(BaseCombatArea Area, Enemy Enemy, CharacterStats Player, CharacterStats EnemyStats);

    /// <summary>The part of a set of bonuses that matters here.</summary>
    public sealed class Part
    {
        public ModifierValues? Always;
        public List<(ModifierValues Values, Condition Condition)> ByFight = new();
        public List<CombatEffectModifierValue> Effects = new();
        public bool IsEmpty => Always == null && ByFight.Count == 0 && Effects.Count == 0;
    }

    private static readonly HashSet<ModifiableStat> Stats = new(
        CharacterStats.DefaultModifiable.StatsByName.Values
            .Concat(TargetCharacterStats.DefaultModifiable.StatsByName.Values)
            .Concat(ExperienceStats.DefaultModifiable.StatsByName.Values)
            .Concat(CombatEffectStats.DefaultModifiable.StatsByName.Values));

    private static readonly HashSet<string> Groups = new(Stats.SelectMany(s => s.StatGroups), StringComparer.Ordinal);

    // The game keeps one instance of each set of bonuses, so each is taken apart once.
    private static readonly ConditionalWeakTable<ModifierValues, Part> Parts = new();

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_Modifiers")]
    private static extern ModifierSystem GetModifiers(Game game);
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_Values")]
    private static extern Dictionary<INamedObject, Dictionary<ModifierValues, double>> GetValues(ModifierSystem modifiers);
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_StatClasses")]
    private static extern IDataRegistryOutput<IRegisteredStatsClass> GetStatClasses(ModifierSystem modifiers);
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern ComponentModifierValue NewComponentValue(ModifiableStat stat, ComponentModifierContext localContext,
        ComponentModifierContext? fromContext, double value, Condition? condition, ScalingFactor? scaling,
        ModifierDescriptionKey descriptionKey, ComponentModifierDescription? description);
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern GlobalModifierValue NewGlobalValue(string statGroup, double value, Condition? condition,
        ScalingFactor? scaling, GlobalModifierDescription? description);

    private readonly Dictionary<ModifierValues, (INamedObject Source, double Multiplier, Condition Condition)> _byFight = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<ModifierValues> _on = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<INamedObject, HashSet<ModifierValues>> _added = new();

    public ModifierSystem System { get; }
    /// <summary>Effects that bonuses can cause during a fight, such as burning the target.</summary>
    public List<CombatEffectModifierValue> Effects { get; } = new();

    public ModifierSandbox(Game game)
    {
        var live = GetModifiers(game);
        System = new ModifierSystem(GetStatClasses(live));
        System.OnDataLoaded();
        foreach (var (source, values, multiplier) in Relevant(live)) Add(source, values, multiplier);
    }

    /// <summary>Changes when a bonus that matters here is gained, lost or changed.</summary>
    public static int Signature(Game game)
    {
        int sum = 0; // Order does not matter, as the game's dictionary has none.
        foreach (var (source, values, multiplier) in Relevant(GetModifiers(game)))
            sum += HashCode.Combine(RuntimeHelpers.GetHashCode(source), RuntimeHelpers.GetHashCode(values), multiplier);
        return sum;
    }

    private static IEnumerable<(INamedObject Source, ModifierValues Values, double Multiplier)> Relevant(ModifierSystem live)
    {
        foreach (var (source, sets) in GetValues(live))
        {
            if (source is AttackStance or CombatPassive or CombatEffect or BaseCombatArea or CombatAreaCategory or CombatTriangleBonus or ElementalBonus) continue;
            foreach (var (values, multiplier) in sets)
                if (!Take(values).IsEmpty) yield return (source, values, multiplier);
        }
    }

    public static Part Take(ModifierValues values) => Parts.GetValue(values, static all =>
    {
        var part = new Part { Effects = all.CombatEffect.ToList() };
        var globals = new List<GlobalModifierValue>();
        var components = new List<ComponentModifierValue>();
        foreach (var v in all.Global)
        {
            if (!Groups.Contains(v.StatGroup)) continue;
            if (v.Condition == null || !IsAboutFight(v.Condition)) globals.Add(v);
            else part.ByFight.Add((Wrap(NewGlobalValue(v.StatGroup, v.Value, null, v.Scaling, null)), v.Condition));
        }
        foreach (var v in all.Component)
        {
            if (!Stats.Contains(v.Stat)) continue;
            if (v.Condition == null || !IsAboutFight(v.Condition)) components.Add(v);
            else part.ByFight.Add((Wrap(NewComponentValue(v.Stat, v.LocalContext, v.FromContext, v.Value, null, v.Scaling, v.DescriptionKey, null)), v.Condition));
        }
        if (globals.Count + components.Count > 0) part.Always = new ModifierValues(globals, components, new());
        return part;
    });

    private static ModifierValues Wrap(GlobalModifierValue v) => new(new() { v }, new(), new());
    private static ModifierValues Wrap(ComponentModifierValue v) => new(new(), new() { v }, new());

    private static bool IsAboutFight(Condition condition) => condition is HasWardCondition or HasArmourCondition or EnemyCombatLevelCondition
        or UsingElementCondition or LightCondition or UsingAttackStanceCondition or UsingCombatStyleCondition or InAreaCondition or FightingSlayerTaskCondition;

    private static bool IsMet(Condition condition, Fight fight)
    {
        CharacterStats Of(CharacterComponent c) => c.IsEnemy ? fight.EnemyStats : fight.Player;
        static bool Within(int value, int? min, int? max) =>
            min == null && max == null ? value > 0 : (min == null || value >= min) && (max == null || value <= max);
        return condition switch
        {
            HasWardCondition c => Within(Of(c.Component).BaseMaxWard.Value, c.MinWard, c.MaxWard),
            HasArmourCondition c => Within(Of(c.Component).BaseArmour.Value, c.MinArmour, c.MaxArmour),
            EnemyCombatLevelCondition c => (c.MinCombatLevel == null || fight.Enemy.CombatLevel >= c.MinCombatLevel)
                                           && (c.MaxCombatLevel == null || fight.Enemy.CombatLevel <= c.MaxCombatLevel),
            UsingElementCondition c => Of(c.Component).Element.Value == c.Element,
            LightCondition c => Of(c.Component).FlatLight.Total.Value >= c.Amount,
            UsingAttackStanceCondition c => Of(c.Component).AttackStance.Value == c.Stance,
            UsingCombatStyleCondition c => Of(c.Component).CombatStyle.Value == c.Style,
            InAreaCondition c => (c.Area == null || c.Area == fight.Area) && (c.Category == null || c.Category == fight.Area.Category),
            FightingSlayerTaskCondition c => c.Component.HasTaskForEnemy(fight.Enemy) && (c.PlayerStyle == null || c.PlayerStyle == fight.Player.CombatStyle.Value),
            _ => condition.IsMet
        };
    }

    public void Add(INamedObject source, ModifierValues? values, double multiplier = 1)
    {
        if (values == null) return;
        var part = Take(values);
        if (part.IsEmpty) return;
        if (!_added.TryGetValue(source, out var sets)) _added[source] = sets = new(ReferenceEqualityComparer.Instance);
        if (!sets.Add(values)) return;
        if (part.Always != null) System.Add(source, part.Always, multiplier);
        foreach (var (set, condition) in part.ByFight) _byFight[set] = (source, multiplier, condition);
        Effects.AddRange(part.Effects);
    }

    public void Remove(INamedObject source, ModifierValues? values)
    {
        if (values == null || !_added.TryGetValue(source, out var sets) || !sets.Remove(values)) return;
        if (sets.Count == 0) _added.Remove(source);
        var part = Take(values);
        if (part.Always != null) System.Remove(source, part.Always);
        foreach (var (set, _) in part.ByFight)
        {
            if (_on.Remove(set)) System.Remove(source, set);
            _byFight.Remove(set);
        }
        foreach (var effect in part.Effects) Effects.Remove(effect);
    }

    /// <summary>Switches the bonuses that depend on the fight on or off. Twice, as one can change what another looks at.</summary>
    public void Settle(Fight fight)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            bool changed = false;
            foreach (var (set, (source, multiplier, condition)) in _byFight)
            {
                bool met = IsMet(condition, fight);
                if (met == _on.Contains(set)) continue;
                changed = true;
                if (met) { System.Add(source, set, multiplier); _on.Add(set); }
                else { System.Remove(source, set); _on.Remove(set); }
            }
            if (!changed) return;
        }
    }

    /// <summary>Lets go of the game's conditions, which would otherwise keep telling this copy about changes.</summary>
    public void Dispose()
    {
        foreach (var (source, sets) in _added.ToList())
            foreach (var values in sets.ToList())
                try { Remove(source, values); } catch { }
    }
}
