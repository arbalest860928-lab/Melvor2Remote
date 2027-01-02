using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Melvor2Remote.Core;
using Melvor2Remote.Server;
using Xunit;

namespace Melvor2Remote.Tests;

public class ExtraContentTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "melvor2remote_test_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private RemoteConfig Saved(string json)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "remote-config.json"), json);
        return new RemoteConfig(_dir);
    }

    [Fact]
    public void NewInstallation_StartsWithTheGameOnly()
    {
        Assert.Equal(ExtraContent.GameOnly, new RemoteConfig(_dir).Snapshot().ExtraContentLevel);
    }

    [Theory]
    [InlineData("optimal")]
    [InlineData("custom")]
    [InlineData("default")]
    public void UpdateFromAVersionWithoutLevels_KeepsEverythingOn(string mode)
    {
        var config = Saved($$"""{ "autoEatMode": "{{mode}}" }""");
        Assert.Equal(ExtraContent.Features, config.Snapshot().ExtraContentLevel);
        Assert.Equal(mode, config.Snapshot().AutoEatMode);

        // Still true after a save and a restart.
        config.Update(c => c.GainsWindowMinutes = 30);
        var again = new RemoteConfig(_dir).Snapshot();
        Assert.Equal((ExtraContent.Features, mode), (again.ExtraContentLevel, again.AutoEatMode));
    }

    [Fact]
    public void BelowFeatures_TheGameDecidesWhenToEat_AlsoAfterARestart()
    {
        Assert.Equal("default", Saved("""{ "autoEatMode": "optimal", "extraContentLevel": 1 }""").Snapshot().AutoEatMode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void GoingDown_NeedsConfirmationWhileAStrategyIsInUse_ThenSwitchesItOff(int level)
    {
        var config = Saved("""{ "autoEatMode": "optimal" }""");

        Assert.False(ExtraContent.SetLevel(config, level, confirmed: false, zh: true).Ok);
        Assert.Equal((ExtraContent.Features, "optimal"), (config.Snapshot().ExtraContentLevel, config.Snapshot().AutoEatMode));

        Assert.True(ExtraContent.SetLevel(config, level, confirmed: true, zh: true).Ok);
        Assert.Equal((level, "default"), (config.Snapshot().ExtraContentLevel, config.Snapshot().AutoEatMode));

        // Kept aside over a restart and over the other levels, and back with the features. The player is told.
        config = new RemoteConfig(_dir);
        Assert.True(ExtraContent.SetLevel(config, 1 - level, confirmed: false, zh: true).Ok);
        Assert.Equal("default", config.Snapshot().AutoEatMode);
        var back = ExtraContent.SetLevel(config, ExtraContent.Features, confirmed: false, zh: true);
        Assert.Contains("已恢復進食策略：最佳化", back.Message);
        Assert.Equal("optimal", new RemoteConfig(_dir).Snapshot().AutoEatMode);
    }

    [Fact]
    public void GoingBackUp_RestoresTheCustomPercentage()
    {
        var config = Saved("""{ "autoEatMode": "custom", "customAutoEatPercent": 40 }""");
        ExtraContent.SetLevel(config, ExtraContent.GameOnly, confirmed: true, zh: true);
        Assert.Contains("40%", ExtraContent.SetLevel(config, ExtraContent.Features, confirmed: false, zh: true).Message);
        Assert.Equal(("custom", 40), (config.Snapshot().AutoEatMode, config.Snapshot().CustomAutoEatPercent));
    }

    [Fact]
    public void GoingBackUp_StartsNothingWhenNoStrategyWasInUse()
    {
        var config = Saved("""{ "autoEatMode": "optimal" }""");
        config.Update(c => c.AutoEatMode = "default"); // The player's own choice, made before going down.
        ExtraContent.SetLevel(config, ExtraContent.GameOnly, confirmed: false, zh: true);
        Assert.DoesNotContain("恢復", ExtraContent.SetLevel(config, ExtraContent.Features, confirmed: false, zh: true).Message);
        Assert.Equal("default", config.Snapshot().AutoEatMode);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    public void UnknownLevel_IsRefused(int level)
    {
        Assert.False(ExtraContent.SetLevel(new RemoteConfig(_dir), level, confirmed: true, zh: false).Ok);
    }

    [Fact]
    public async Task Server_SendsAndAcceptsOnlyWhatTheLevelAllows()
    {
        var config = new RemoteConfig(_dir);
        config.Update(c => c.AllowControls = true);
        var auth = new AuthManager(config);
        using var server = new RemoteHttpServer(new MockGameBridge { Config = config }, auth, config);
        server.Start("127.0.0.1", 0);
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.ExchangePairingCode(auth.CurrentPairingCode));

        async Task<HttpStatusCode> Send(object command) => (await http.PostAsJsonAsync("/api/command", command)).StatusCode;
        async Task<RemoteSnapshot> Snapshot() => (await http.GetFromJsonAsync<RemoteSnapshot>("/api/snapshot", RemoteJson.Options))!;

        var gameOnly = await Snapshot();
        Assert.Equal(gameOnly.Combat!.EnemyMaxHit, gameOnly.Combat.EnemyMaxHitInclCrit);
        Assert.False(gameOnly.Combat.CanBeOneShot);
        Assert.All(gameOnly.Combat.Stances, x => Assert.True(x.HitChance == null && x.Matchup == ""));
        Assert.All(Monsters(gameOnly), m => Assert.Empty(m.BestFor));
        Assert.Null(gameOnly.RanchingSummary.FeedSeconds);
        Assert.Null(gameOnly.RanchingSummary.CriticalRepair);
        Assert.Empty(gameOnly.Gains.Items);
        Assert.NotNull(gameOnly.Tracker);
        Assert.All(gameOnly.ActiveActivities, a => Assert.Null(a.ItemInfo?.CraftableTimes));
        Assert.DoesNotContain(gameOnly.Alerts, a => a.ActionCommand != "");

        // Watering and composting are the game's own buttons, so they work at every level.
        Assert.Equal(HttpStatusCode.OK, await Send(new { action = "farm_water", plotId = "plot_2" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Send(new { action = "farm_water", plotId = "plot_2" }));
        Assert.Equal(HttpStatusCode.OK, await Send(new { action = "farm_compost", plotId = "plot_3", compostId = "compost" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Send(new { action = "farm_compost", plotId = "plot_3", compostId = "compost" }));

        foreach (int level in new[] { 0, 1 })
        {
            Assert.Equal(HttpStatusCode.OK, await Send(new { action = "extra_level", level }));
            Assert.Equal(HttpStatusCode.BadRequest, await Send(new { action = "farm_harvest_all" }));
            Assert.Equal(HttpStatusCode.BadRequest, await Send(new { action = "farm_water_all" }));
            Assert.Equal(HttpStatusCode.BadRequest, await Send(new { action = "ranch_repair_critical" }));
            Assert.Equal(HttpStatusCode.BadRequest, await Send(new { action = "equip_required", skillId = "mining", recipeId = "fallen_star" }));
            Assert.DoesNotContain("requiredGear\":{", await http.GetStringAsync("/api/skills"));
            Assert.Equal(HttpStatusCode.BadRequest, await Send(new { action = "eat_mode", eatMode = "optimal" }));
            Assert.Equal(HttpStatusCode.OK, await Send(new { action = "eat_mode", eatMode = "default" }));
            Assert.Equal(HttpStatusCode.OK, await Send(new { action = "ranch_pet_all" }));
        }
        var information = await Snapshot();
        Assert.True(information.Combat!.EnemyMaxHitInclCrit > information.Combat.EnemyMaxHit);
        Assert.NotNull(information.RanchingSummary.FeedSeconds);
        Assert.NotEmpty(information.Gains.Items);
        Assert.Contains(Monsters(information), m => m.BestFor.Count > 0);
        Assert.Null(information.RanchingSummary.CriticalRepair);
        Assert.DoesNotContain(information.RanchingSummary.Issues, i => i.Kind == "repair_best");

        Assert.Equal(HttpStatusCode.OK, await Send(new { action = "extra_level", level = 2 }));
        Assert.Equal(HttpStatusCode.OK, await Send(new { action = "eat_mode", eatMode = "optimal" }));
        var features = await Snapshot();
        Assert.NotNull(features.RanchingSummary.CriticalRepair);
        Assert.Contains(features.RanchingSummary.Issues, i => i.Kind == "repair_best");
        Assert.Equal(HttpStatusCode.OK, await Send(new { action = "farm_harvest_all" }));
        Assert.Equal(HttpStatusCode.OK, await Send(new { action = "farm_water_all" }));
        Assert.Contains("requiredGear\":{", await http.GetStringAsync("/api/skills"));
    }

    private static IEnumerable<CombatEnemyDto> Monsters(RemoteSnapshot snap) => snap.Combat!.AreaCategories.SelectMany(c => c.Areas).SelectMany(a => a.Enemies);

    [Fact]
    public void EquipRequired_OpensTheEntry_AndRefusesWhatThePlayerDidNotSee()
    {
        var config = new RemoteConfig(_dir);
        config.Update(c => c.ExtraContentLevel = ExtraContent.Features);
        var game = new MockGameBridge { Config = config };
        SkillRecipeDto Rock(string id) => game.GetSkillsSnapshot().Skills.First(s => s.Id == "mining").Categories.SelectMany(c => c.Subcategories).SelectMany(s => s.Recipes).First(r => r.Id == id);
        CommandResult Equip(string id, string? plan) => game.ExecuteCommand(new CommandRequest { Action = "equip_required", SkillId = "mining", RecipeId = id, PlanId = plan });

        var star = Rock("fallen_star");
        Assert.True(star.IsMasked);
        Assert.Null(Rock("golden_star").RequiredGear); // The level is too low as well.
        string meteoritePlan = Rock("meteorite").RequiredGear!.PlanId;
        Assert.True(Equip("fallen_star", star.RequiredGear!.PlanId).Ok);
        Assert.True(Rock("fallen_star").CanStart);

        // The slot was empty when this plan was shown. Now it would take off the log in use.
        game.ExecuteCommand(new CommandRequest { Action = "start_skill", SkillId = "mining", RecipeId = "fallen_star" });
        Assert.False(Equip("meteorite", meteoritePlan).Ok);
        var seen = Rock("meteorite").RequiredGear!;
        Assert.True(seen.StopsAction);
        Assert.Equal("星落開採紀錄", seen.Items.Single().ReplacedName);
        Assert.True(Equip("meteorite", seen.PlanId).Ok);
        Assert.False(Rock("fallen_star").CanStart);
        Assert.NotNull(Rock("fallen_star").RequiredGear);
    }

    [Fact]
    public void InformationAlerts_AreTheModsOwn_AndTheRestStay()
    {
        RemoteSnapshot Snap() => new()
        {
            Alerts = new[] { "no_food", "low_food", "oneshot", "idle", "bank_full" }.Select(id => new AlertDto { Id = id }).ToList()
        };
        var snap = Snap();
        ExtraContent.Apply(snap, ExtraContent.GameOnly);
        Assert.Equal("bank_full", Assert.Single(snap.Alerts).Id);

        snap = Snap();
        ExtraContent.Apply(snap, ExtraContent.Information);
        Assert.Equal(5, snap.Alerts.Count);
    }

    [Theory]
    [InlineData(0.0, 0.0, false)]
    [InlineData(12.0, 0.0, true)]
    [InlineData(0.0, 8.0, true)]
    public void CombatDetails_ResistanceOnlyWhenASideHasSome(double mine, double theirs, bool shown)
    {
        var details = new CombatDetailsDto { Player = new() { Resistance = mine }, Enemy = new() { Resistance = theirs } };
        CombatDetailsDto.HideWithoutEffect(details);
        Assert.Equal(shown ? mine : null, details.Player.Resistance);
        Assert.Equal(shown ? theirs : null, details.Enemy.Resistance);
    }

    [Fact]
    public void CombatDetails_AreGameContent_AndStayAtLevelZero()
    {
        var snap = new RemoteSnapshot { Combat = new CombatSnapshotDto { Details = new() { Matchups = { new() { Kind = "style" } } } } };
        ExtraContent.Apply(snap, ExtraContent.GameOnly);
        Assert.Single(snap.Combat!.Details!.Matchups);
    }
}
