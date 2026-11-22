using System;
using System.Collections.Generic;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EquipmentSystem;

public static class ToolSlotPolicy
{
    public const int MaxSlots = 9;

    public static bool IsToolCategory(string categoryId) => categoryId is "mining_lasers" or "repairing_lasers";

    public static int GetCost(ItemDefinition definition) => definition is ToolItemDefinition tool ? tool.ToolSlots : 0;

    public static int GetCapacity(ItemDefinition fixture) => fixture is ToolFixtureItemDefinition definition
        ? definition.ToolSlots : throw new ArgumentException($"Item '{fixture.Id}' is not a tool fixture.");

    public static int Capacity(IReadOnlyList<ItemEntity?> slots)
    {
        foreach (var item in slots)
            if (item?.ItemDefinition is ToolFixtureItemDefinition fixture) return fixture.ToolSlots;
        return 0;
    }

    public static int Used(IReadOnlyList<ItemEntity?> slots)
    {
        var used = 0;
        foreach (var item in slots)
            if (item != null) used += GetCost(item.ItemDefinition);
        return used;
    }
}
