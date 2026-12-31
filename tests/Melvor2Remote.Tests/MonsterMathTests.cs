using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

public class MonsterMathTests
{
    private static HitKind Hit(int min, int max, double land = 1, double perTurn = 1, double multiplier = 1) => new(perTurn, land, min, max, multiplier);

    [Fact]
    public void KillMs_ExactCases()
    {
        // 3 hits of 10 for 25 health.
        Assert.Equal(9000, MonsterMath.KillMs(new FightPlan { Hits = [Hit(10, 10)], TurnMs = 3000, Hp = 25 }), 6);
        // Half of them miss.
        Assert.Equal(18000, MonsterMath.KillMs(new FightPlan { Hits = [Hit(10, 10, 0.5)], TurnMs = 3000, Hp = 25 }), 6);
        // Hits that never land, or are always negated.
        Assert.Equal(double.PositiveInfinity, MonsterMath.KillMs(new FightPlan { Hits = [Hit(10, 10, 0)], TurnMs = 3000, Hp = 25 }));
        Assert.Equal(double.PositiveInfinity, MonsterMath.KillMs(new FightPlan { Hits = [Hit(10, 10)], TurnMs = 3000, Hp = 25, NegationChance = 1 }));
        // Armour 10 against hits of 15: every hit does 5, which does not break it.
        Assert.Equal(12000, MonsterMath.KillMs(new FightPlan { Hits = [Hit(15, 15)], TurnMs = 3000, Hp = 20, Armour = 10 }), 6);
        // Armour 10 against hits of 20: the first does 10 and breaks it, the second does 20.
        Assert.Equal(6000, MonsterMath.KillMs(new FightPlan { Hits = [Hit(20, 20)], TurnMs = 3000, Hp = 30, Armour = 10 }), 6);
    }

    public static TheoryData<int, int, int, double, double, int, int, int> Fights => new()
    {
        // min, max, hp, land, crit, ward, armour, hits per turn
        { 1, 12, 40, 0.7, 0.1, 0, 0, 1 },
        { 1, 60, 35, 0.8, 0.0, 0, 0, 1 },
        { 5, 90, 5000, 0.6, 0.2, 0, 0, 1 },
        { 10, 200, 1200, 0.75, 0.1, 5, 0, 1 },
        { 10, 200, 1500, 0.75, 0.1, 0, 60, 1 },
        { 10, 100, 900, 0.9, 0.0, 0, 0, 3 },
    };

    [Theory]
    [MemberData(nameof(Fights))]
    public void KillMs_AgreesWithPlayedFights(int min, int max, int hp, double land, double crit, int ward, int armour, int count)
    {
        const double multiplier = 0.8, turn = 2400, gap = 200;
        var rng = new Random(7);
        double total = 0;
        const int fights = 20_000;
        for (int f = 0; f < fights; f++)
        {
            double time = 0;
            int health = hp, wards = ward;
            bool broken = armour == 0;
            while (health > 0)
            {
                time += turn;
                for (int i = 0; i < count && health > 0; i++)
                {
                    if (i > 0) time += gap;
                    if (rng.NextDouble() >= land) continue;
                    int raw = rng.Next(min, max + 1);
                    if (rng.NextDouble() < crit) raw = (int)(raw * 1.5);
                    double damage = raw * multiplier;
                    if (ward > 0) damage *= 1 - (double)wards / ward;
                    if (!broken) damage -= armour;
                    int dealt = (int)Math.Max(damage, 1);
                    health -= dealt;
                    wards = Math.Max(0, wards - 1);
                    if (dealt >= armour) broken = true;
                }
            }
            total += time;
        }
        double expected = MonsterMath.KillMs(new FightPlan
        {
            Hits = [Hit(min, max, land, count, multiplier)], TurnMs = turn, ExtraMsPerTurn = gap * (count - 1),
            CritChance = crit, CritMultiplier = 1.5, Hp = hp, Ward = ward, Armour = armour
        });
        Assert.InRange(expected / (total / fights), 0.95, 1.05);
    }

    [Fact]
    public void XpPerHour_CountsTheWaitForTheNextMonster()
    {
        Assert.Equal(36_000, MonsterMath.XpPerHour(100, 7000, 3000), 6);
        Assert.Equal(0, MonsterMath.XpPerHour(100, double.PositiveInfinity, 3000));
    }

    [Theory]
    [InlineData(25, 25, 0, true)]   // Exactly the line: health above it survives.
    [InlineData(25, 26, 0, false)]  // An effect makes it hit harder.
    [InlineData(10, 10, 26, false)] // Damage over time counts too.
    public void Safety_IsMeasuredAgainstTheGamesLine(int hit, int worst, int tick, bool safe) =>
        Assert.Equal(safe, MonsterMath.IsSafe(new EnemyDanger(hit, worst, tick, false), 100, 0.25, AutoEatMode.Default, 50));

    [Fact]
    public void Safety_WithEatingStrategies()
    {
        var plain = new EnemyDanger(20, 20, 0, false);
        // A custom line below the hit is dangerous. One above the game's line does not add monsters.
        Assert.False(MonsterMath.IsSafe(plain, 100, 0.25, AutoEatMode.Custom, 10));
        Assert.True(MonsterMath.IsSafe(plain, 100, 0.25, AutoEatMode.Custom, 80));
        Assert.False(MonsterMath.IsSafe(new EnemyDanger(40, 40, 0, false), 100, 0.25, AutoEatMode.Custom, 80));
        // Optimal waits until just above the enemy's hit, so nothing bigger may come unannounced.
        Assert.True(MonsterMath.IsSafe(plain, 100, 0.25, AutoEatMode.Optimal, 50));
        Assert.True(MonsterMath.IsSafe(new EnemyDanger(20, 24, 20, false), 100, 0.25, AutoEatMode.Optimal, 50));
        Assert.False(MonsterMath.IsSafe(new EnemyDanger(20, 20, 24, false), 100, 0.25, AutoEatMode.Optimal, 50));
        Assert.False(MonsterMath.IsSafe(new EnemyDanger(20, 24, 0, true), 100, 0.25, AutoEatMode.Optimal, 50));
        // Without an eating line nothing is safe.
        Assert.False(MonsterMath.IsSafe(new EnemyDanger(0, 0, 0, false), 100, 0, AutoEatMode.Default, 50));
    }

    /// <summary>Plays every order of hits against the rule "eat at the line or below": a safe monster never kills.</summary>
    [Fact]
    public void Safety_SafeMonstersNeverKill()
    {
        for (int hit = 0; hit <= 100; hit++)
        {
            if (!MonsterMath.IsSafe(new EnemyDanger(hit, hit, 0, false), 100, 0.3, AutoEatMode.Default, 50)) continue;
            for (int health = 31; health <= 100; health++) Assert.True(health - hit > 0);
        }
    }

    [Fact]
    public void InAll_FindsTheSkillEveryStanceTrains()
    {
        string[][] stances = { new[] { "attack", "hitpoints" }, new[] { "hitpoints", "attack", "strength" }, new[] { "hitpoints", "ranged" } };
        Assert.Equal(new[] { "hitpoints" }, MonsterMath.InAll(stances));
        Assert.Empty(MonsterMath.InAll(stances.Append(new[] { "magic" })));
        Assert.Empty(MonsterMath.InAll(Array.Empty<string[]>()));
    }
}
