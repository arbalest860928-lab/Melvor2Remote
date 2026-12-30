using Melvor2Remote.Core;
using Xunit;

namespace Melvor2Remote.Tests;

/// <summary>
/// Plays the game's own rules (read from v0.11.9) many times and compares the average with the formula.
/// </summary>
public class XpRateTests
{
    private readonly Random _rng = new(2);

    private bool Roll(double chance) => _rng.NextDouble() < chance;

    private void AssertSimulated(double expected, Func<double> playOnce, int rounds = 200_000)
    {
        double sum = 0;
        for (int i = 0; i < rounds; i++) sum += playOnce();
        double average = sum / rounds;
        Assert.True(Math.Abs(average - expected) < expected * 0.01, $"formula {expected}, simulated {average}");
    }

    [Theory]
    [InlineData(1, 0.5)]
    [InlineData(8, 0)]
    [InlineData(8, 0.15)]
    [InlineData(50, 0.3)]
    public void CraftingSteps(int steps, double skip) => AssertSimulated(XpRate.AverageActions(steps, skip), () =>
    {
        int left = steps, actions = 0;
        for (; left > 0; actions++) left -= left > 1 && Roll(skip) ? 2 : 1;
        return actions;
    });

    [Theory]
    [InlineData(3, 0, 0, 0)]
    [InlineData(14, 0.02, 0.05, 0.1)]
    [InlineData(100, 0.01, 0.2, 0.3)]
    public void CuttingATree(int health, double instant, double weak, double twice)
    {
        int weakDamage = 3 + (int)(0.1 * health);
        AssertSimulated(XpRate.AverageTreeHits(health, weakDamage, instant, weak, twice), () =>
        {
            int left = health, hits = 0;
            for (; left > 0; hits++)
            {
                int damage = 1;
                if (left > 1)
                {
                    if (Roll(instant)) damage = left;
                    else
                    {
                        if (Roll(weak)) damage = weakDamage;
                        if (Roll(twice)) damage *= 2;
                    }
                }
                left -= damage;
            }
            return hits;
        });
    }

    [Theory]
    [InlineData(0.4, 0)]
    [InlineData(0.24, 0.1)]
    [InlineData(0.02, 0)]
    [InlineData(1, 0)]
    public void BreakingARock(double chance, double barStart) => AssertSimulated(XpRate.AverageRockHits(chance, barStart), () =>
    {
        double bar = barStart;
        for (int hits = 1; ; hits++)
        {
            if (Roll(chance)) return hits;
            bar += chance;
            if (bar >= 0.9999) return hits;
        }
    });

    [Theory]
    [InlineData(1, 0, 0.75, 0)]
    [InlineData(10, 0.1, 0.6, 0.25)]
    public void Stealing(int stages, double skip, double success, double avoidStun) => AssertSimulated(XpRate.AverageTheftMs(stages, skip, success, 3000, 2000, avoidStun), () =>
    {
        double ms = 0;
        for (int stage = 1; stage <= stages;)
        {
            ms += 3000;
            if (Roll(success)) stage += Roll(skip) ? 2 : 1;
            else if (!Roll(avoidStun)) ms += 2000;
        }
        return ms;
    });

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.2, 0.3)]
    public void RunningACourse(double skip, double repeat)
    {
        XpRate.Obstacle[] path = [new(2000, 0.9, skip, repeat, false), new(3000, 1, skip, repeat, true), new(4000, 0.8, skip, repeat, false), new(2500, 0.7, skip, repeat, false), new(1000, 0.95, skip, repeat, false)];
        AssertSimulated(XpRate.AverageCourseMs(path), () =>
        {
            double ms = 0;
            for (int i = 0; i < path.Length;)
            {
                var o = path[i];
                if (!o.IsShortcut)
                {
                    ms += o.Ms;
                    if (!Roll(o.SuccessChance))
                    {
                        if (!Roll(o.RepeatChance)) i = 0;
                        continue;
                    }
                }
                i++;
                if (i < path.Length && Roll(path[i].SkipChance)) i++;
            }
            return ms;
        });
    }

    [Theory]
    [InlineData(0.02, 0.0, 0.0)]
    [InlineData(0.05, 0.3, 0.2)]
    [InlineData(0.0, 1.0, 0.1)]
    public void Hunting(double perFail, double retryAtOnce, double skip) => AssertSimulated(
        XpRate.AverageHuntMs(4000, 0.5, 3, 6, skip, 5000, 12000, 0.4, perFail, retryAtOnce, 3), () =>
        {
            double ms = 4000;
            for (int fails = 0; fails < 2 && !Roll(0.5); fails++) ms += 4000;
            int step = 0, required = _rng.Next(3, 7);
            for (int escapes = 0; ;)
            {
                while (step < required)
                {
                    ms += 5000;
                    step += required - step > 1 && Roll(skip) ? 2 : 1;
                }
                ms += 12000;
                if (Roll(0.4 + escapes * perFail)) return ms;
                escapes++;
                if (!Roll(retryAtOnce)) required += 3;
            }
        });

    [Fact]
    public void WhatCannotSucceed_GivesNothing_InsteadOfAnError()
    {
        Assert.Equal(0, XpRate.PerSecond(50, XpRate.AverageRockHits(0, 0)));
        Assert.Equal(0, XpRate.PerSecond(50, XpRate.AverageTheftMs(1, 0, 0, 3000, 2000, 0)));
        Assert.Equal(0, XpRate.PerSecond(50, XpRate.AverageCourseMs([new(2000, 0, 0, 0, false)])));
        Assert.Equal(0, XpRate.PerSecond(50, XpRate.AverageCourseMs([])));
        Assert.Equal(0, XpRate.PerSecond(50, XpRate.AverageHuntMs(4000, 0.5, 3, 6, 0, 5000, 12000, 0, 0, 0, 3)));
        Assert.True(double.IsFinite(XpRate.AverageHuntMs(4000, 0.5, 3, 6, 0, 5000, 12000, 0, 0.02, 0, 3)));
    }

    private static SkillRecipeDto Entry(string id, double? rate, bool locked = false, bool canStart = true, Func<bool>? game = null) =>
        new() { Id = id, IsLocked = locked, CanStart = canStart, GameCanStart = game, Details = rate == null ? null : new() { XpPerSecond = rate } };

    private static SkillListEntryDto Marked(params SkillRecipeDto[][] categories)
    {
        var skill = new SkillListEntryDto { Categories = categories.Select(c => new SkillCategoryDto { Subcategories = new() { new() { Recipes = c.ToList() } } }).ToList() };
        XpRate.MarkBest(skill);
        return skill;
    }

    private static IEnumerable<string> MarkedIds(SkillListEntryDto skill) =>
        skill.Categories.SelectMany(c => c.Subcategories).SelectMany(s => s.Recipes).Where(r => r.IsBestXp).Select(r => r.Id);

    [Fact]
    public void OnlyTheBestUnlockedEntryIsMarked_AcrossCategories()
    {
        var skill = Marked([Entry("a", 1), Entry("no_numbers", null)], [Entry("b", 3), Entry("same", 3), Entry("locked", 9, locked: true)]);
        Assert.Equal(["b"], MarkedIds(skill));
        Assert.Equal([false, true], skill.Categories.Select(c => c.HasBestXp));
    }

    [Fact]
    public void EntriesThatCannotStartNow_AreSkipped()
    {
        int asked = 0;
        var skill = Marked([
            Entry("no_materials", 9, canStart: false, game: () => throw new InvalidOperationException("Known without asking the game.")),
            Entry("bank_full", 8, game: () => { asked++; return false; }),
            Entry("best", 7, game: () => { asked++; return true; }),
            Entry("slower", 6, game: () => { asked++; return true; })]);
        Assert.Equal(["best"], MarkedIds(skill));
        Assert.Equal(2, asked);
    }

    [Fact]
    public void NothingIsMarked_WhenNothingCanStart_OrWithoutAverages()
    {
        var skill = Marked([Entry("a", 5, canStart: false), Entry("b", null)]);
        Assert.Empty(MarkedIds(skill));
        Assert.False(skill.Categories[0].HasBestXp);
    }

    [Fact]
    public void LockedEntries_DoNotSendTheirNumbers()
    {
        var masked = LockedMask.Apply(new SkillRecipeDto { Id = "a", Details = new() { Xp = 5 } }, "???", keepShape: true);
        Assert.Null(masked.Details);
    }
}
