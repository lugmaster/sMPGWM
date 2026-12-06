using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.ItemSystem;

public sealed partial class ItemStore
{
    internal bool TryPrepareResourceRestock(ItemContainer container, IReadOnlyList<ResourceItemDefinition> definitions,
        long target, out PreparedItemChange? prepared)
    {
        prepared = null;
        if (!CanPrepareItems(container) || target <= 0) return false;
        ref var slots = ref PrepareScratch(container);
        foreach (var definition in definitions)
        {
            long current = 0;
            foreach (var item in slots) if (item?.DefinitionId == definition.Id) current += item.Count;
            var remaining = Math.Max(0, target - current);
            for (var index = 0; index < slots.Length && remaining > 0; index++)
            {
                if (slots[index] is not { } item || item.DefinitionId != definition.Id) continue;
                var added = (int)Math.Min(remaining, definition.StackLimit - item.Count);
                if (added == 0) continue;
                slots[index] = new ItemEntity(item.Id, definition, item.Count + added);
                remaining -= added;
            }
            var stacks = remaining / definition.StackLimit + (remaining % definition.StackLimit == 0 ? 0 : 1);
            var empty = 0;
            foreach (var item in slots) if (item == null) empty++;
            if (stacks > empty && !GrowItemSlots(container, ref slots, stacks - empty)) return false;
            for (var index = 0; index < slots.Length && remaining > 0; index++)
            {
                if (slots[index] != null) continue;
                var count = (int)Math.Min(remaining, definition.StackLimit);
                slots[index] = new ItemEntity(ItemEntityId.Create(), definition, count);
                remaining -= count;
            }
        }
        if (!Valid(container, slots)) return false;
        prepared = PrepareItems(container, slots);
        return true;
    }

}
