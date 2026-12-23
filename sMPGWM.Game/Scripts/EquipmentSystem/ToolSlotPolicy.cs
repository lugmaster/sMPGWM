using System.Collections.Generic;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EquipmentSystem;

public static class ToolSlotPolicy
{
    public const int MaxSlots = 9;

    public static bool IsToolCategory(string categoryId) => categoryId is "mining_lasers" or "repairing_lasers";

    public static int Capacity(IReadOnlyList<ItemEntity?> slots)
    {
        for (var i = 0; i < slots.Count; i++)
            if (slots[i]?.ItemDefinition is ToolFixtureItemDefinition fixture) return fixture.ToolSlots;
        return 0;
    }

    public static int Used(IReadOnlyList<ItemEntity?> slots)
    {
        var count = 0;
        for (var i = 0; i < slots.Count; i++)
            if (slots[i]?.ItemDefinition is ToolItemDefinition) count++;
        return count;
    }
}
