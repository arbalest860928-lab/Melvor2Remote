using Melvor2Remote.Core;

namespace Melvor2Remote.GameBridge;

public sealed record ItemClassification(
    string TabId,
    string TabName,
    int TabOrder,
    string SubgroupId,
    string SubgroupName,
    int SubgroupOrder);

public sealed record BankClassificationInput(
    string ItemId,
    string? PrimarySkillId,
    string? PrimarySkillName,
    string? PrimarySubcategoryId,
    string? PrimarySubcategoryName,
    bool IsSkillBonusDrop,
    string? BonusSkillId,
    string? BonusSkillName,
    bool IsEquipment,
    string? EquipmentSlotName,
    bool IsMonsterLoot,
    string? OtherSubgroupName);

/// <summary>
/// Pure classification engine for Hub -> Bank items.
/// Strictly places items by actual recipe outputs (no "Ingredients" or "Quests" tabs),
/// bonus drops under "Bonus Drops / 其他產物", combat gear by slot + monster loot,
/// and non-recipe items under "Other / 其他". Empty tabs and subcategories are omitted.
/// </summary>
public static class RecipeClassifier
{
    public const string CombatTabId = "combat";
    public const string OtherTabId = "other";

    public static List<BankTabGroupDto> BuildDynamicTabs(
        IEnumerable<BankItemDto> ownedItems,
        IReadOnlyDictionary<string, List<ItemClassification>> itemIndex,
        IReadOnlyDictionary<string, string?> tabIcons,
        bool isChinese)
    {
        var grouped = new Dictionary<string, (string Name, int Order, string? Icon, Dictionary<string, (string Name, int Order, List<BankItemDto> Items)> Subs)>(StringComparer.Ordinal);

        void AddItem(ItemClassification cls, BankItemDto item)
        {
            if (!grouped.TryGetValue(cls.TabId, out var tab))
            {
                tabIcons.TryGetValue(cls.TabId, out string? icon);
                tab = (cls.TabName, cls.TabOrder, icon, new());
                grouped[cls.TabId] = tab;
            }
            if (!tab.Subs.TryGetValue(cls.SubgroupId, out var sub))
            {
                sub = (cls.SubgroupName, cls.SubgroupOrder, new List<BankItemDto>());
                tab.Subs[cls.SubgroupId] = sub;
            }
            if (!sub.Items.Any(i => i.ItemId == item.ItemId))
                sub.Items.Add(item);
        }

        string otherName = isChinese ? "其他" : "Other";
        string miscSub = isChinese ? "道具與其他" : "Tools & Misc";

        foreach (var item in ownedItems)
        {
            if (item.Quantity <= 0) continue;

            if (itemIndex.TryGetValue(item.ItemId, out var classifications) && classifications.Count > 0)
            {
                foreach (var c in classifications)
                    AddItem(c, item);
            }
            else
            {
                AddItem(new ItemClassification(OtherTabId, otherName, 999, "misc", miscSub, 99), item);
            }
        }

        // Only return non-empty tabs and non-empty subcategories!
        return grouped
            .Where(kv => kv.Value.Subs.Values.Any(s => s.Items.Count > 0))
            .OrderBy(kv => kv.Value.Order)
            .ThenBy(kv => kv.Value.Name, StringComparer.Ordinal)
            .Select(kv => new BankTabGroupDto
            {
                Id = kv.Key,
                Name = kv.Value.Name,
                IconUrl = kv.Value.Icon,
                Subgroups = kv.Value.Subs
                    .Where(skv => skv.Value.Items.Count > 0)
                    .OrderBy(skv => skv.Value.Order)
                    .ThenBy(skv => skv.Value.Name, StringComparer.Ordinal)
                    .Select(skv => new BankSubgroupDto
                    {
                        Id = skv.Key,
                        Name = skv.Value.Name,
                        Items = skv.Value.Items
                    })
                    .ToList()
            })
            .ToList();
    }

    public static Dictionary<string, List<ItemClassification>> IndexFromMetadata(
        IEnumerable<BankClassificationInput> entries,
        bool isChinese)
    {
        var index = new Dictionary<string, List<ItemClassification>>(StringComparer.Ordinal);
        string bonusSub = isChinese ? "其他產物" : "Bonus Drops";
        string combatName = isChinese ? "戰鬥" : "Combat";
        string lootSub = isChinese ? "戰利品" : "Monster Loot";
        string otherName = isChinese ? "其他" : "Other";
        string defaultSub = isChinese ? "產物" : "Outputs";

        void Add(string itemId, ItemClassification cls)
        {
            if (!index.TryGetValue(itemId, out var list))
            {
                list = new List<ItemClassification>();
                index[itemId] = list;
            }
            if (!list.Any(x => x.TabId == cls.TabId && x.SubgroupId == cls.SubgroupId))
                list.Add(cls);
        }

        foreach (var e in entries)
        {
            if (!string.IsNullOrEmpty(e.PrimarySkillId))
            {
                string subName = string.IsNullOrWhiteSpace(e.PrimarySubcategoryName) ? defaultSub : e.PrimarySubcategoryName;
                string subId = string.IsNullOrWhiteSpace(e.PrimarySubcategoryId) ? "outputs" : e.PrimarySubcategoryId;
                Add(e.ItemId, new ItemClassification(e.PrimarySkillId, e.PrimarySkillName ?? e.PrimarySkillId, 10, subId, subName, 10));
            }
            else if (e.IsSkillBonusDrop && !string.IsNullOrEmpty(e.BonusSkillId))
            {
                Add(e.ItemId, new ItemClassification(e.BonusSkillId, e.BonusSkillName ?? e.BonusSkillId, 10, "bonus_drops", bonusSub, 90));
            }

            // Equipment also appears under Combat -> [Slot] for quick gear lookup.
            if (e.IsEquipment && !string.IsNullOrEmpty(e.EquipmentSlotName))
            {
                Add(e.ItemId, new ItemClassification(CombatTabId, combatName, 50, "slot_" + e.EquipmentSlotName, e.EquipmentSlotName, 10));
            }
            else if (e.IsMonsterLoot && string.IsNullOrEmpty(e.PrimarySkillId))
            {
                Add(e.ItemId, new ItemClassification(CombatTabId, combatName, 50, "loot", lootSub, 80));
            }

            if (string.IsNullOrEmpty(e.PrimarySkillId) && !e.IsSkillBonusDrop && !e.IsEquipment && !e.IsMonsterLoot)
            {
                string subName = string.IsNullOrWhiteSpace(e.OtherSubgroupName)
                    ? (isChinese ? "道具與其他" : "Tools & Misc")
                    : e.OtherSubgroupName;
                Add(e.ItemId, new ItemClassification(OtherTabId, otherName, 999, "other_" + subName, subName, 10));
            }
        }

        return index;
    }
}
