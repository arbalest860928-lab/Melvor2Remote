using Melvor2Remote.Core;
using Xunit;
using static Melvor2Remote.Core.GearPlanner;

namespace Melvor2Remote.Tests;

/// <summary>The cases are the ones in the game data (v0.11.9).</summary>
public class GearPlannerTests
{
    private static readonly Need Level = new(true);

    private static List<Step>? PlanFor(Need[] needs, Slot[] slots, Dictionary<string, Tool> tools) => Plan([needs], slots, tools.GetValueOrDefault);

    [Fact]
    public void ReplacesWhatIsInTheSlot()
    {
        var steps = PlanFor([Level, new(false, ItemId: "meteorite_log")], [new("log", "log", "starfall_log")], new() { ["meteorite_log"] = new("log", 3, Stacks: true) });
        Assert.Equal(new Step("meteorite_log", "log", "starfall_log"), Assert.Single(steps!));
        Assert.False(StaysMet([[Level, new(true, ItemId: "starfall_log")]], steps!));
        Assert.True(StaysMet([[Level]], steps!));
    }

    [Fact]
    public void NothingToOffer_WhenSomethingElseIsMissing()
    {
        Slot[] slots = [new("log", "log", null)];
        Need gear = new(false, ItemId: "log");
        Assert.Null(PlanFor([new(false), gear], slots, new() { ["log"] = new("log", 1) })); // Level.
        Assert.Null(PlanFor([Level, gear], slots, new() { ["log"] = new("log", 0) })); // Not in the bank.
        Assert.Null(PlanFor([Level, gear], slots, new() { ["log"] = new("log", 1, CanWear: false) })); // The item needs a level itself.
        Assert.Null(PlanFor([Level, gear], [], new() { ["log"] = new("log", 1) })); // The slot is locked.
        Assert.Null(PlanFor([Level, new(true, ItemId: "log")], slots, new() { ["log"] = new("log", 1) })); // Already open.
    }

    [Fact]
    public void WholeOutfitOrNothing_AndKeepsThePartsAlreadyWorn()
    {
        Need[] needs = [Level, new(false, ItemId: "hat"), new(true, ItemId: "body"), new(false, ItemId: "gloves")];
        Slot[] slots = [new("hat", "hat", null), new("torso", "torso", "body"), new("gloves", "gloves", "old_gloves")];
        var tools = new Dictionary<string, Tool> { ["hat"] = new("hat", 1), ["body"] = new("torso", 0, 1), ["gloves"] = new("gloves", 1) };
        Assert.Equal([new("hat", "hat", null), new("gloves", "gloves", "old_gloves")], PlanFor(needs, slots, tools)!);
        tools["gloves"] = new("gloves", 0);
        Assert.Null(PlanFor(needs, slots, tools));
    }

    [Fact]
    public void AnyAlternativeWillDo_AndTheOneThatLastsGoesFirst()
    {
        Need[] needs = [Level, new(false, ItemId: "lockpick"), new(false, IsOr: true, ItemId: "key")];
        Slot[] slots = [new("tool", "tool", null)];
        var tools = new Dictionary<string, Tool> { ["lockpick"] = new("tool", 20, Stacks: true, IsUsedUp: true), ["key"] = new("tool", 1) };
        Assert.Equal("key", PlanFor(needs, slots, tools)!.Single().ItemId);
        tools.Remove("key");
        Assert.Equal("lockpick", PlanFor(needs, slots, tools)!.Single().ItemId);
    }

    [Fact]
    public void NeverTakesOffGearTheEntryNeeds()
    {
        // The area needs the hat that is worn, and the target would need another one in the same slot.
        var tools = new Dictionary<string, Tool> { ["a"] = new("hat", 0, 1), ["b"] = new("hat", 1) };
        Need[] area = [new(true, ItemId: "a")], target = [new(false, ItemId: "b")];
        Assert.Null(Plan([area, target], [new("h", "hat", "a")], tools.GetValueOrDefault));
        Assert.Equal("h2", Plan([area, target], [new("h", "hat", "a"), new("h2", "hat", null)], tools.GetValueOrDefault)!.Single().SlotId);
    }

    [Fact]
    public void AnAlternativeInAnotherGroupIsNotJoined()
    {
        // As in ConditionGroup: the first condition of a group always starts on its own.
        Assert.Null(Plan([[new(false)], [new(true, IsOr: true)]], [], _ => null));
        Assert.False(StaysMet([[new(false)], [new(true, IsOr: true)]], []));
    }

    [Fact]
    public void TopsUpAStackThatIsTooSmall()
    {
        var tools = new Dictionary<string, Tool> { ["vial"] = new("potion", 5, 1, Stacks: true) };
        var steps = PlanFor([new(false, ItemId: "vial", Quantity: 4)], [new("p", "potion", "vial")], tools);
        Assert.Equal(new Step("vial", "p", null), Assert.Single(steps!));
        Assert.Null(PlanFor([new(false, ItemId: "vial", Quantity: 7)], [new("p", "potion", "vial")], tools));
    }
}
