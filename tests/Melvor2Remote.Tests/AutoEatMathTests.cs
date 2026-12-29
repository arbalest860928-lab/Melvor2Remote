using Melvor2Remote.Core;
using Melvor2Remote.GameBridge;
using Xunit;

namespace Melvor2Remote.Tests;

public class AutoEatMathTests
{
    [Theory]
    [InlineData(null, "default")] // new install, no settings file
    [InlineData("{}", "default")]
    [InlineData("{\"autoEatMode\":null}", "default")]
    [InlineData("{\"autoEatMode\":\"unknown\"}", "default")]
    [InlineData("{\"autoEatMode\":\"optimal\"}", "optimal")] // explicit choices survive an update
    [InlineData("{\"autoEatMode\":\"custom\"}", "custom")]
    public void EatMode_FollowsGameUnlessChosen(string? savedJson, string expected)
    {
        string dir = Directory.CreateTempSubdirectory("melvor2remote_eat_").FullName;
        try
        {
            if (savedJson != null) File.WriteAllText(Path.Combine(dir, "remote-config.json"), savedJson);
            Assert.Equal(expected, new RemoteConfig(dir).Snapshot().AutoEatMode);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Optimal_Example400HpHit48Food60Curr40_EatsExactlyOneTo100()
    {
        var plan = AutoEatPlanner.Compute(
            AutoEatMode.Optimal,
            customPercent: 25,
            playerHp: 40,
            playerMaxHp: 400,
            enemyMaxHit: 48,
            enemyCritChance: 0.0,
            enemyCritMultiplier: 1.0,
            foodHealAmount: 60,
            vanillaThresholdRatio: 0.40,
            vanillaLimitRatio: 0.80,
            autoEatEfficiency: 1.0,
            locale: "zh-TW");

        Assert.Equal(48, plan.TriggerHp);
        Assert.Equal(1, plan.FoodsToEatNow);
        Assert.Equal(100, plan.ProjectedHpAfterEat);
        Assert.False(plan.IncludesCrit);
        Assert.False(plan.OneShotWarning);
        Assert.True(plan.OverridesVanillaThreshold);
    }

    [Fact]
    public void Optimal_CritScalingAndOneShotDetection()
    {
        var plan = AutoEatPlanner.Compute(
            AutoEatMode.Optimal,
            customPercent: 25,
            playerHp: 120,
            playerMaxHp: 300,
            enemyMaxHit: 180,
            enemyCritChance: 0.15,
            enemyCritMultiplier: 1.75, // 315 >= 300
            foodHealAmount: 50,
            vanillaThresholdRatio: 0.40,
            vanillaLimitRatio: 0.80,
            autoEatEfficiency: 1.0,
            locale: "zh-TW");

        Assert.True(plan.IncludesCrit);
        Assert.True(plan.OneShotWarning);
        Assert.Equal(300, plan.TriggerHp);
        Assert.Contains("警告", plan.Summary);
    }

    [Fact]
    public void RandomizedFuzz_10000Cases_SatisfiesAllInvariants()
    {
        var rng = new Random(20261228);

        for (int i = 0; i < 10_000; i++)
        {
            int maxHp = rng.Next(10, 2500);
            int hp = rng.Next(0, maxHp + 1);
            int maxHit = rng.Next(0, maxHp + 300);
            double critChance = rng.NextDouble() < 0.45 ? rng.NextDouble() * 0.5 : 0.0;
            double critMult = rng.NextDouble() < 0.6 ? 1.5 + rng.NextDouble() * 1.0 : 1.0;
            int foodHeal = rng.Next(0, 400);
            double vanillaThresh = 0.20 + rng.NextDouble() * 0.40;
            double vanillaLimit = Math.Min(1.0, vanillaThresh + 0.10 + rng.NextDouble() * 0.30);
            double efficiency = 0.40 + rng.NextDouble() * 0.60;
            int customPct = rng.Next(-10, 110); // test out-of-range clamping too
            string locale = (i % 2 == 0) ? "zh-TW" : "en";

            bool hasCrit = critChance > 0.0001 && critMult > 1.0001;
            int maxHitInclCrit = hasCrit ? (int)Math.Ceiling(maxHit * critMult) : Math.Max(0, maxHit);
            int floorHp = (int)Math.Ceiling(maxHp * AutoEatPlanner.MinimumSafetyFloorRatio);

            // Default mode
            var def = AutoEatPlanner.Compute(AutoEatMode.Default, customPct, hp, maxHp, maxHit, critChance, critMult, foodHeal, vanillaThresh, vanillaLimit, efficiency, locale);
            Assert.Equal((int)Math.Ceiling(maxHp * vanillaThresh), def.TriggerHp);
            Assert.Equal(maxHitInclCrit >= maxHp, def.OneShotWarning);
            Assert.False(def.OverridesVanillaThreshold);
            Assert.InRange(def.ProjectedHpAfterEat, 0, maxHp);

            // Optimal mode
            var opt = AutoEatPlanner.Compute(AutoEatMode.Optimal, customPct, hp, maxHp, maxHit, critChance, critMult, foodHeal, vanillaThresh, vanillaLimit, efficiency, locale);
            int expectedOptTrigger = Math.Clamp(Math.Max(maxHitInclCrit, floorHp), floorHp, maxHp);
            Assert.Equal(expectedOptTrigger, opt.TriggerHp);
            Assert.Equal(hasCrit, opt.IncludesCrit);
            Assert.Equal(maxHitInclCrit >= maxHp, opt.OneShotWarning);
            Assert.InRange(opt.ProjectedHpAfterEat, 0, maxHp);

            if (foodHeal > 0 && hp > 0 && hp <= opt.TriggerHp)
            {
                Assert.True(opt.FoodsToEatNow >= 1);
                Assert.True(hp + opt.FoodsToEatNow * foodHeal >= opt.TriggerHp + 1);
                Assert.True(hp + (opt.FoodsToEatNow - 1) * foodHeal < opt.TriggerHp + 1);
            }
            else
            {
                Assert.Equal(0, opt.FoodsToEatNow);
            }

            // Custom mode
            var cus = AutoEatPlanner.Compute(AutoEatMode.Custom, customPct, hp, maxHp, maxHit, critChance, critMult, foodHeal, vanillaThresh, vanillaLimit, efficiency, locale);
            int clampedPct = Math.Clamp(customPct, 5, 95);
            int expectedCusTrigger = Math.Clamp((int)Math.Ceiling(maxHp * (clampedPct / 100.0)), floorHp, maxHp);
            Assert.Equal(expectedCusTrigger, cus.TriggerHp);
            Assert.InRange(cus.ProjectedHpAfterEat, 0, maxHp);

            if (foodHeal > 0 && hp > 0 && hp <= cus.TriggerHp)
            {
                Assert.True(cus.FoodsToEatNow >= 1);
                int headroom = maxHp - hp;
                if (headroom >= foodHeal)
                {
                    Assert.True(hp + cus.FoodsToEatNow * foodHeal <= maxHp);
                    Assert.True(hp + (cus.FoodsToEatNow + 1) * foodHeal > maxHp);
                }
                else
                {
                    Assert.Equal(1, cus.FoodsToEatNow);
                }
            }
            else
            {
                Assert.Equal(0, cus.FoodsToEatNow);
            }
        }
    }
}
