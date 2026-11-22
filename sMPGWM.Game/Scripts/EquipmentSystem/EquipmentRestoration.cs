using System;
using System.Collections.Generic;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EquipmentSystem;

internal static class EquipmentRestoration
{
    internal static ItemContainerState MigrateLegacyDefaultLayout(ItemContainerState state,
        IReadOnlyList<EquipmentSlotDefinition> definitions)
    {
        var legacyDefaultCount = state.Slots.Count;
        var defaults = EquipmentSlotDefinition.Defaults;
        if (legacyDefaultCount is not (15 or 17) || definitions.Count != defaults.Count) return state;
        for (var i = 0; i < definitions.Count; i++)
            if (definitions[i] != defaults[i]) return state;
        if (state.GrowthChunk != 0) throw new ArgumentException("Restored default equipment cannot grow.");
        var slots = new ItemEntity?[defaults.Count];
        for (var i = 0; i < legacyDefaultCount; i++)
        {
            var item = state.Slots[i];
            if (item != null && (item.Count != 1 || !defaults[i].Accepts(item.ItemDefinition.CategoryId)))
                throw new ArgumentException("Restored equipment does not match the legacy default layout.");
            slots[i] = item;
        }
        return new ItemContainerState(state.Id, state.Revision, state.GrowthChunk, slots);
    }
}
