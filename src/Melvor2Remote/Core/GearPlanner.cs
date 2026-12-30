namespace Melvor2Remote.Core;

/// <summary>
/// Works out which items from the bank to put on so that a skill entry's gear requirements are met. Pure logic: the
/// caller reads the game and does the equipping.
/// </summary>
public static class GearPlanner
{
    /// <param name="ItemId">Set when the condition is about wearing this item in the skill's own gear.</param>
    /// <param name="IsOr">Is an alternative to the condition before it, as in the game's own condition groups.</param>
    public sealed record Need(bool IsMet, bool IsOr = false, string? ItemId = null, int Quantity = 1);

    /// <summary>Only slots the player has unlocked.</summary>
    public sealed record Slot(string Id, string Type, string? WornItemId);

    /// <param name="Stacks">A whole stack fits in the slot. Otherwise one item does.</param>
    /// <param name="IsUsedUp">Working with it consumes it.</param>
    public sealed record Tool(string SlotType, int InBank, int Worn = 0, bool Stacks = false, bool IsUsedUp = false, bool CanWear = true);

    public sealed record Step(string ItemId, string SlotId, string? ReplacedItemId);

    /// <summary>
    /// Null when nothing has to be put on, or when putting on what the bank holds is not enough, for example because
    /// a level is missing too. Gear that already meets one of the requirements is never taken off.
    /// </summary>
    public static List<Step>? Plan(IEnumerable<IReadOnlyList<Need>> groups, IReadOnlyList<Slot> slots, Func<string, Tool?> findTool)
    {
        var all = groups.SelectMany(Alternatives).ToList();
        var missing = all.Where(alt => !alt.Any(n => n.IsMet)).ToList();
        if (missing.Count == 0) return null;
        var keep = all.Where(alt => alt.Any(n => n.IsMet) && !alt.Any(n => n.IsMet && n.ItemId == null))
            .SelectMany(alt => alt.Where(n => n.IsMet).Select(n => n.ItemId!)).ToHashSet(StringComparer.Ordinal);

        var steps = new List<Step>();
        return Fill(0) ? steps : null;

        bool Fill(int index)
        {
            if (index == missing.Count) return true;
            if (missing[index].Any(n => steps.Any(s => s.ItemId == n.ItemId))) return Fill(index + 1);
            var options = missing[index]
                .Where(n => n.ItemId != null)
                .Select(n => (Id: n.ItemId!, n.Quantity, Tool: findTool(n.ItemId!)))
                .Where(o => o.Tool is { CanWear: true, InBank: > 0 } t && (t.Worn == 0 || t.Stacks)
                    && (t.Stacks ? (long)t.InBank + t.Worn : 1) >= o.Quantity)
                .OrderBy(o => o.Tool!.IsUsedUp); // A key that lasts goes before lockpicks.
            foreach (var option in options)
            {
                var fitting = slots
                    .Where(s => s.Type == option.Tool!.SlotType && steps.All(x => x.SlotId != s.Id))
                    .Where(s => option.Tool!.Worn > 0 ? s.WornItemId == option.Id : s.WornItemId == null || !keep.Contains(s.WornItemId))
                    .OrderBy(s => s.WornItemId != null);
                foreach (var slot in fitting)
                {
                    steps.Add(new Step(option.Id, slot.Id, slot.WornItemId == option.Id ? null : slot.WornItemId));
                    if (Fill(index + 1)) return true;
                    steps.RemoveAt(steps.Count - 1);
                }
            }
            return false;
        }
    }

    /// <summary>Whether requirements that are met now still are after these steps.</summary>
    public static bool StaysMet(IEnumerable<IReadOnlyList<Need>> groups, IReadOnlyList<Step> steps) =>
        groups.SelectMany(Alternatives).All(alt => alt.Any(n =>
            n.ItemId != null && steps.Any(s => s.ItemId == n.ItemId) || n.IsMet && (n.ItemId == null || steps.All(s => s.ReplacedItemId != n.ItemId))));

    /// <summary>Names the plan, so a tap only does what the player saw.</summary>
    public static string Id(IEnumerable<Step> steps, string? affectedAction, bool stopsAction) =>
        string.Join("|", steps.Select(s => $"{s.ItemId}>{s.SlotId}>{s.ReplacedItemId}")) + $"#{affectedAction}#{(stopsAction ? "stops" : "")}";

    private static IEnumerable<List<Need>> Alternatives(IReadOnlyList<Need> group)
    {
        List<Need>? current = null;
        foreach (var need in group)
        {
            if (need.IsOr && current != null) { current.Add(need); continue; }
            if (current != null) yield return current;
            current = [need];
        }
        if (current != null) yield return current;
    }
}
