using System.Diagnostics;
using GamesByMalcs.Melvor2;
using GamesByMalcs.Melvor2.Components.Characters;
using GamesByMalcs.Melvor2.Components.CombatAreas;
using GamesByMalcs.Melvor2.Components.CombatEffects;
using GamesByMalcs.Melvor2.Components.CombatExperience;
using GamesByMalcs.Melvor2.Components.CombatLevels;
using GamesByMalcs.Melvor2.Components.CombatStats;
using GamesByMalcs.Melvor2.Components.Equipment;
using GamesByMalcs.Melvor2.Components.Experience;
using GamesByMalcs.Melvor2.Data;
using GamesByMalcs.Melvor2.Entities;
using GamesByMalcs.Melvor2.Entities.Combat;
using GamesByMalcs.Melvor2.Modifiers;
using Melvor2Remote.Core;

namespace Melvor2Remote.GameBridge;

/// <summary>
/// Finds, for every combat skill the current weapon can train, the monster and stance with the most XP per hour among
/// the monsters that cannot kill the player. Works in small steps between frames, on a copy of the player's bonuses.
/// </summary>
public sealed class MonsterAdvisor(Action<string> log)
{
    public sealed record Pick(GameEntity Skill, CombatArea Area, Enemy Enemy, AttackStance Stance, double XpPerHour);

    /// <summary>What the player has set outside of bonuses. A change makes an earlier answer wrong at once.</summary>
    public sealed record Setup(object? Weapon, object? Spell, object? Food, int Gear, double EatingLine, AutoEatMode EatMode, int CustomPercent);

    private const double FrameBudgetMs = 2;

    private Setup? _setup;
    private int _signature;
    private Job? _job;
    private Dictionary<GameEntity, Pick>? _picks;
    private long _lastRequestMs = long.MinValue / 2;
    private string _lastError = "";
    private bool _isLogged;

    /// <summary>Null while there is no answer for the current setup yet.</summary>
    public IReadOnlyCollection<Pick>? Picks => _picks?.Values;
    /// <summary>Why there is no pick: unsafe, no_match or failed.</summary>
    public string NoPickReason { get; private set; } = "";

    /// <summary>Called whenever a phone asks. Starts over when something that matters has changed.</summary>
    public void Request(Game game, CombatEntity combat, Setup setup, IReadOnlyList<(ActiveCombatArea Area, Enemy Enemy)> monsters)
    {
        _lastRequestMs = System.Environment.TickCount64;
        var hash = new HashCode();
        hash.Add(ModifierSandbox.Signature(game));
        foreach (var level in combat.Player.CombatLevels.ActiveLevels.Values) hash.Add(level.Level);
        foreach (var xp in combat.CombatExperienceComponents.Values) hash.Add(xp.Level >= xp.LevelCap);
        foreach (var (area, enemy) in monsters) hash.Add(HashCode.Combine(area.Area, enemy));
        hash.Add(combat.Action.Stats.SpawnInterval.Value);
        int signature = hash.ToHashCode();

        bool isNewSetup = setup != _setup;
        if (isNewSetup)
        {
            Stop();
            _picks = null;
        }
        // Levels and buffs change often: the running search finishes first, so there is always an answer in the end.
        if (_job != null || (!isNewSetup && signature == _signature)) return;
        _setup = setup;
        _signature = signature;
        _job = new Job(game, combat, setup, monsters);
    }

    public void Tick()
    {
        if (_job == null || System.Environment.TickCount64 - _lastRequestMs > 10_000) return;
        long started = Stopwatch.GetTimestamp();
        try
        {
            do
            {
                if (_job.Step()) continue;
                _picks = _job.Best;
                NoPickReason = _job.FoundUnsafe ? "unsafe" : _job.Error != "" ? "failed" : "no_match";
                if (_job.Error != "" && _job.Error != _lastError) log($"Monster advice left some monsters out: {_lastError = _job.Error}");
                if (!_isLogged) log($"Monster advice: {_job.Steps} steps, {_job.TotalMs:0} ms in all, {_job.LongestMs:0.0} ms at most.");
                _isLogged = true;
                Stop();
                return;
            } while (Stopwatch.GetElapsedTime(started).TotalMilliseconds < FrameBudgetMs);
        }
        catch (Exception ex)
        {
            if (ex.Message != _lastError) log($"Monster advice skipped: {ex}");
            _lastError = ex.Message;
            _picks = new();
            NoPickReason = "failed";
            Stop();
        }
    }

    public void Reset()
    {
        Stop();
        _setup = null;
        _picks = null;
    }

    private void Stop()
    {
        _job?.Dispose();
        _job = null;
    }

    private sealed class Job(Game game, CombatEntity combat, Setup setup, IReadOnlyList<(ActiveCombatArea Area, Enemy Enemy)> monsters) : IDisposable
    {
        private sealed record StanceStats(AttackStance Stance, CharacterStats Player, TargetCharacterStats Attack, TargetCharacterStats Defence, CombatExperienceStats Xp);

        private readonly List<StanceStats> _stances = new();
        /// <summary>Hitpoints in v0.11.9. A skill that every stance of every weapon trains needs no advice.</summary>
        private readonly HashSet<ExperienceComponent> _alwaysTrained = MonsterMath.InAll(game.Data.GetDataRegistryOutput<WeaponType>().GetAllObjects()
            .SelectMany(w => w.Stances).Where(s => s.ExperienceGain.Count > 0).Select(s => s.ExperienceGain.Select(g => g.Component)));
        private readonly SetCombatStats _enemyBase = new();
        private readonly double _spawnMs = combat.Action.Stats.SpawnInterval.Value;
        private ModifierSandbox? _box;
        private SetCombatLevels? _enemyLevels;
        private CharacterStats? _enemy;
        private ActiveCombatArea? _area;
        private int _monster = -1, _stance;

        public Dictionary<GameEntity, Pick> Best { get; } = new();
        public string Error { get; private set; } = "";
        public bool FoundUnsafe { get; private set; }
        public int Steps { get; private set; }
        public double TotalMs { get; private set; }
        public double LongestMs { get; private set; }

        /// <summary>False when done.</summary>
        public bool Step()
        {
            long started = Stopwatch.GetTimestamp();
            bool more = Next();
            double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            Steps++;
            TotalMs += ms;
            LongestMs = Math.Max(LongestMs, ms);
            return more;
        }

        private bool Next()
        {
            if (_box == null) { _box = new ModifierSandbox(game); return true; }
            if (_enemy == null) { CreateEnemy(); return true; }
            var weapon = combat.Equipment.CurrentWeapon.Weapon;
            if (_stance < weapon.Type.Stances.Count && _monster < 0) { AddStance(weapon.Type.Stances[_stance++]); return true; }
            if (_monster < 0 || _stance >= _stances.Count)
            {
                if (_monster >= 0) LeaveMonster(monsters[_monster].Enemy);
                if (++_monster >= monsters.Count || _stances.Count == 0) return false;
                _stance = 0;
                EnterMonster(monsters[_monster]);
                return true;
            }
            var now = _stances[_stance++];
            try { Evaluate(monsters[_monster], now); }
            catch (Exception ex) { Error = $"{monsters[_monster].Enemy.Id}: {ex.Message}"; }
            return true;
        }

        private void CreateEnemy()
        {
            _enemyBase.Setup(combat.CombatStats, combat.DamageTypes);
            _enemyLevels = new SetCombatLevels(combat.CombatLevels);
            var live = combat.Enemy.Stats;
            _enemy = new CharacterStats(_box!.System, combat.Enemy, _enemyBase, _enemyLevels, live.AttackStance.Value, live.Element.Value, AllStances(), 0);
        }

        private List<AttackStance> AllStances() => game.Data.GetDataRegistryOutput<AttackStance>().GetAllObjects().ToList();

        private void AddStance(AttackStance stance)
        {
            var live = combat.Player.Stats;
            // The game picks another element and other attacks when a weapon goes from spells to no spells.
            if (stance.CombatStyle.UsesSpells != live.CombatStyle.Value.UsesSpells) return;
            var player = new CharacterStats(_box!.System, combat.Player, combat.PlayerCombatStats, combat.Player.CombatLevels, stance, live.Element.Value, AllStances(), 0);
            _stances.Add(new StanceStats(stance, player, Against(player, _enemy!), Against(_enemy!, player),
                new CombatExperienceStats(_box.System, combat.ExperienceGain, stance, 1, 0, 0)));
        }

        private TargetCharacterStats Against(CharacterStats attacker, CharacterStats defender) => new(_box!.System,
            attacker.Component, attacker.CombatStyle, attacker.AttackStance, attacker.Element, attacker.AccuracyRating, attacker.PowerRatings,
            defender.Component, defender.EvasionRatings, defender.ProtectionRatings, defender.CombatStyle, defender.AttackStance, defender.Element);

        private void EnterMonster((ActiveCombatArea Area, Enemy Enemy) monster)
        {
            var (area, enemy) = monster;
            if (area != _area)
            {
                if (_area != null)
                {
                    foreach (var passive in _area.Passives) _box!.Remove(passive, passive.Modifiers);
                    _box!.Remove(_area.Area, _area.Effect?.Modifiers);
                    _box.Remove(_area.Category, _area.Category.Bonuses);
                }
                _area = area;
                foreach (var passive in area.Passives) _box!.Add(passive, passive.Modifiers);
                if (area.Effect != null) _box!.Add(area.Area, area.Effect.Modifiers, area.Stats.AreaEffectMagnitude.Value);
                _box!.Add(area.Category, area.Category.Bonuses);
                foreach (var s in _stances) s.Player.SetInput("AreaDarkness", area.Darkness);
            }
            foreach (var passive in enemy.Passives) _box!.Add(passive, passive.Modifiers);
            _enemyLevels!.SetLevels(enemy.Levels);
            _enemyBase.Add(enemy, enemy.Stats);
            _enemy!.SetInput("Element", enemy.Element);
        }

        private void LeaveMonster(Enemy enemy)
        {
            _enemyBase.Remove(enemy);
            foreach (var passive in enemy.Passives)
                if (_area?.Passives.Contains(passive) != true) _box!.Remove(passive, passive.Modifiers);
        }

        private void Evaluate((ActiveCombatArea Area, Enemy Enemy) monster, StanceStats now)
        {
            var (area, enemy) = monster;
            var box = _box!;
            var fight = new ModifierSandbox.Fight(area.Area, enemy, now.Player, _enemy!);
            var attacks = combat.Enemy.ComputeAttacksForEnemy(enemy);
            var added = new List<(INamedObject Source, ModifierValues Values)>();
            void Add(INamedObject source, ModifierValues values, double multiplier = 1)
            {
                box.Add(source, values, multiplier);
                added.Add((source, values));
            }
            void Undo(int keep)
            {
                for (int i = added.Count - 1; i >= keep; i--) box.Remove(added[i].Source, added[i].Values);
                added.RemoveRange(keep, added.Count - keep);
            }

            double killMs = 0;
            var xp = new Dictionary<GameEntity, double>();
            try
            {
                Add(now.Stance, now.Stance.Bonuses);
                int common = added.Count;
                foreach (var option in enemy.Stances.Items)
                {
                    double chance = enemy.Stances.GetItemChance(option);
                    if (chance <= 0) continue;
                    _enemy!.SetInput("AttackStance", option.Stance);
                    foreach (var bonus in combat.Action.GetCombatTriangleBonuses(now.Player.CombatStyle.Value, _enemy.CombatStyle.Value, true)) Add(bonus, bonus.Bonuses);
                    foreach (var bonus in combat.Action.GetElementalBonuses(now.Player.Element.Value, _enemy.Element.Value, true)) Add(bonus, bonus.Bonuses);
                    box.Settle(fight);

                    killMs += chance * KillMs(now);
                    if (!double.IsFinite(killMs)) return;
                    foreach (var (skill, amount) in XpPerKill(now)) xp[skill] = xp.GetValueOrDefault(skill) + chance * amount;

                    int hit = MaxHit(attacks, enemy, now);
                    var effects = Effects(attacks);
                    if (effects == null) { FoundUnsafe = true; return; } // An effect this mod does not know.
                    bool isInstant = false;
                    foreach (var e in effects)
                    {
                        if (e.Template == null) continue;
                        Add(e.Effect, e.Template.CreateModifiers(e.OnPlayer ? combat.Player : combat.Enemy), e.Stacks);
                        isInstant |= e.IsBeforeHit;
                    }
                    box.Settle(fight);
                    int worst = Math.Max(hit, MaxHit(attacks, enemy, now));
                    int tick = effects.Where(e => e.OnPlayer && e.Damage != null).Select(e => TickDamage(e, enemy, now)).DefaultIfEmpty(0).Max();
                    if (!MonsterMath.IsSafe(new EnemyDanger(hit, worst, tick, isInstant), now.Player.MaxHitpoints.Value, setup.EatingLine, setup.EatMode, setup.CustomPercent)) { FoundUnsafe = true; return; }
                    Undo(common);
                }
            }
            finally { Undo(0); }

            foreach (var (skill, amount) in xp)
            {
                double rate = MonsterMath.XpPerHour(amount, killMs, _spawnMs);
                if (rate > 0 && (!Best.TryGetValue(skill, out var best) || rate > best.XpPerHour))
                    Best[skill] = new Pick(skill, (CombatArea)area.Area, enemy, now.Stance, rate);
            }
        }

        private double KillMs(StanceStats now)
        {
            if (now.Attack.ImmunityFrom.Total.Value > 0) return double.PositiveInfinity;
            var hits = new List<HitKind>();
            double extraMs = 0;
            foreach (var available in combat.Player.AvailableAttacks)
            {
                var attack = available.Attack;
                double taken = _enemy!.PercentDamageTaken.Total.Value + now.Attack.PercentDamageTakenFrom.Total.Value + now.Attack.PercentDamageTakenFromAttacks.Total.Value;
                double multiplier = (1 + now.Player.PercentDamageDealt.Total.Value) * (1 + taken)
                                    * (1 - now.Attack.DefenderResistances.Dict[attack.DamageType ?? combat.Player.DamageType].Value);
                for (int i = 0; i < attack.Hits.Count; i++)
                {
                    var hit = attack.Hits[i];
                    int min = 0, max = 0;
                    foreach (var part in hit.Damage)
                    {
                        var source = part.Character == AttackCharacter.Defender ? _enemy : now.Player;
                        int most = part.Formula.ComputeMaximum(source);
                        max += most;
                        min += part.Formula.HasMinimum ? part.Formula.ComputeMinimum(source) : part.Formula is CurrentHitpointsDamageFormula ? 0 : most;
                    }
                    hits.Add(new HitKind(available.Chance * hit.Count, attack.IsAvoidable ? now.Attack.HitChance.Value : 1, min, max, multiplier));
                    extraMs += available.Chance * hit.Interval * (hit.Count - (i == 0 ? 1 : 0));
                }
            }
            return MonsterMath.KillMs(new FightPlan
            {
                Hits = hits,
                TurnMs = now.Player.AttackInterval.Value,
                ExtraMsPerTurn = extraMs,
                CritChance = now.Player.CriticalHitChance.Value,
                CritMultiplier = now.Player.CriticalHitMultiplier.Value,
                NegationChance = _enemy!.AttackDamageNegationChance.Total.Value,
                Hp = _enemy.MaxHitpoints.Value,
                Ward = _enemy.MaxWard.Value,
                WardPerHit = 1 + Math.Clamp(now.Player.DoubleWardDamageChance.Total.Value, 0, 1),
                Armour = _enemy.Armour.Value
            });
        }

        private IEnumerable<(GameEntity Skill, double Xp)> XpPerKill(StanceStats now)
        {
            now.Xp.SetInput("EnemyBaseArmour", _enemy!.BaseArmour.Value);
            now.Xp.SetInput("EnemyBaseWard", _enemy.BaseMaxWard.Value);
            foreach (var gain in now.Xp.ExperienceStats.List)
                if (gain.ExperienceComponent.Value is { } skill && skill.Level < skill.LevelCap && !_alwaysTrained.Contains(skill))
                    yield return (skill.Entity, gain.ExperienceStats.XpToAdd.Value * _enemy.MaxHitpoints.Value);
            foreach (var gain in now.Xp.BonusKilledExperience.List)
                if (gain.ExperienceComponent.Value is { } skill && skill.Level < skill.LevelCap && !_alwaysTrained.Contains(skill))
                    yield return (skill.Entity, gain.ExperienceStats.XpToAdd.Value);
        }

        /// <summary>The enemy's biggest hit after resistance, with critical hits. Without the player's ward and armour, as those can be gone.</summary>
        private int MaxHit(List<AttackChance> attacks, Enemy enemy, StanceStats now)
        {
            double taken = now.Player.PercentDamageTaken.Total.Value + now.Defence.PercentDamageTakenFrom.Total.Value + now.Defence.PercentDamageTakenFromAttacks.Total.Value;
            double always = (1 + _enemy!.PercentDamageDealt.Total.Value) * (1 + taken) * (_enemy.CriticalHitChance.Value > 0 ? _enemy.CriticalHitMultiplier.Value : 1);
            double biggest = 0, repeated = 0;
            foreach (var attack in attacks.Select(a => a.Attack))
                foreach (var hit in attack.Hits)
                {
                    double raw = 0, ofLast = 0;
                    foreach (var part in hit.Damage)
                    {
                        if (part.Formula is DamageDealtDamageFormula last) ofLast += last.Percent;
                        else raw += part.Formula.ComputeMaximum(part.Character == AttackCharacter.Defender ? now.Player : _enemy);
                    }
                    double left = always * (1 - now.Defence.DefenderResistances.Dict[attack.DamageType ?? enemy.DamageType].Value);
                    biggest = Math.Max(biggest, raw * left);
                    repeated = Math.Max(repeated, ofLast * left);
                }
            return (int)Math.Ceiling(biggest * Math.Max(1, repeated));
        }

        private int TickDamage(HarmfulEffect e, Enemy enemy, StanceStats now)
        {
            var source = e.Damage!.Character == EffectCharacter.Source && e.FromEnemy ? _enemy! : now.Player;
            double raw = Math.Max(1, e.Damage.Formula.ComputeMaximum(source)) * e.Stacks;
            var stats = new CombatEffectStats(_box!.System, combat.Player, e.FromEnemy ? combat.Enemy : combat.Player, e.Effect);
            try
            {
                double taken = now.Player.PercentDamageTaken.Total.Value + stats.PercentDamageTaken.Total.Value + now.Defence.PercentDamageTakenFrom.Total.Value;
                return (int)Math.Ceiling(raw * (1 + _enemy!.PercentDamageDealt.Total.Value) * (1 + taken)
                                         * (e.FromEnemy ? 1 - now.Defence.DefenderResistances.Dict[enemy.DamageType].Value : 1));
            }
            finally { stats.Destroy(); }
        }

        private sealed record HarmfulEffect(CombatEffect Effect, bool OnPlayer, bool FromEnemy, bool IsBeforeHit, int Stacks,
            CombatEffectModifierTemplate? Template = null, EffectDamage? Damage = null);

        /// <summary>Everything that can weaken the player or strengthen the enemy, at its strongest. Null when there is one of an unknown kind.</summary>
        private List<HarmfulEffect>? Effects(List<AttackChance> attacks)
        {
            var found = new List<HarmfulEffect>();
            var seen = new HashSet<(CombatEffect, bool)>();
            bool Collect(ConfiguredCombatEffect? configured, bool onPlayer, bool fromEnemy, bool isBeforeHit)
            {
                if (configured is null or PlaceholderConfiguredCombatEffect || !seen.Add((configured.Data, onPlayer))) return true;
                bool harms = onPlayer != configured.Data.IsPositive;
                void Found(int stacks, CombatEffectModifierTemplate? template, EffectDamage? damage = null)
                {
                    if (harms) found.Add(new HarmfulEffect(configured.Data, onPlayer, fromEnemy, isBeforeHit, stacks, template, damage));
                }
                switch (configured)
                {
                    case ConfiguredStackingEffect c: Found(c.Effect.MaxStacks, c.Effect.Modifiers); return true;
                    case ConfiguredRandomMagnitudeEffect c: Found(c.Configuration?.MaxStacks ?? c.Effect.DefaultMaxStacks, c.Effect.Modifiers); return true;
                    case ConfiguredAttackCountingEffect c: Found(1, c.Effect.Modifiers); return true;
                    case ConfiguredAttackChargingEffect c: Found(1, c.Effect.Modifiers); return true;
                    case ConfiguredDamageOverTimeEffect c: Found(c.Effect.MaxStacks, c.Effect.Modifiers, c.Effect.DamagePerProc); return true;
                    case ConfiguredEndOfTurnDamageEffect c: Found(1, null, c.Effect.DamagePerTurn); return true;
                    case ConfiguredEndOfTurnHealingEffect: return true;
                    case ConfiguredStunEffect c: Found(1, c.Effect.Modifiers); return Collect(c.Effect.RemovalEffect, onPlayer, fromEnemy, isBeforeHit);
                    case ConfiguredTurnCountingEffect c: Found(1, c.Effect.Modifiers); return Collect(c.Effect.RemovalEffect, onPlayer, fromEnemy, isBeforeHit);
                    default: return !harms;
                }
            }

            foreach (var attack in attacks.Select(a => a.Attack))
            {
                foreach (var e in attack.PreHitEffects)
                    if (!Collect(e.Effect, e.AppliesTo == RelativeCharacter.Target, true, true)) return null;
                foreach (var e in attack.OnHitEffects)
                    if (!Collect(e.Effect, e.AppliesTo == RelativeCharacter.Target, true, false)) return null;
            }
            // These can come from anything that happens in a fight, so also together with a hit.
            foreach (var e in _box!.Effects)
                if (!Collect(e.Modifier.Effect, e.Character.IsEnemy == (e.Modifier.AppliesTo == RelativeCharacter.Target), e.Character.IsEnemy, true)) return null;
            return found;
        }

        public void Dispose()
        {
            foreach (var s in _stances)
            {
                try { s.Xp.Destroy(); } catch { }
                try { s.Attack.Destroy(); } catch { }
                try { s.Defence.Destroy(); } catch { }
                try { s.Player.Destroy(); } catch { }
            }
            try { _enemy?.Destroy(); } catch { }
            _box?.Dispose();
        }
    }
}
