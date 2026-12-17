using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.ItemSystem;

public sealed partial class ItemStore
{
    internal bool TryUpgrade(ItemContainer cargo, ItemEntityId equipment, ItemEntityId[] ingredients,
        int[] modifierIndices, SpaceStationDefinition station)
    {
        if (!CanPrepareItems(cargo) || ingredients.Length == 0 || ingredients.Length >= cargo.Capacity ||
            !_locations.TryGetValue(equipment, out var location) || location.ContainerId != cargo.Id) return false;
        var target = _items[equipment];
        if (!station.AllowsUpgrade(target.BaseDefinition) || target.Count != 1) return false;

        ref var slots = ref PrepareScratch(cargo);
        var upgrades = new AppliedIngredient[target.Upgrades.Count + ingredients.Length];
        for (var i = 0; i < target.Upgrades.Count; i++) upgrades[i] = target.Upgrades[i];
        var catalogue = GameplayDefinitions.Current.Modifiers.All;
        var offset = 0;
        for (var i = 0; i < ingredients.Length; i++)
        {
            if (!_locations.TryGetValue(ingredients[i], out var source) || source.ContainerId != cargo.Id ||
                slots[source.SlotIndex] is not { ItemDefinition: IngredientItemDefinition ingredient, Quality: { } quality, Count: 1 })
                return false;
            var count = EquipmentUpgradeRules.ModifierCount(quality);
            if (count > modifierIndices.Length - offset) return false;
            var choices = new EquipmentModifierDefinition[count];
            for (var slot = 0; slot < count; slot++)
            {
                var index = modifierIndices[offset++];
                if ((uint)index >= catalogue.Count) return false;
                choices[slot] = catalogue[index];
            }
            upgrades[target.Upgrades.Count + i] = new AppliedIngredient(ingredient, quality, choices);
            slots[source.SlotIndex] = null;
        }

        if (offset != modifierIndices.Length ||
            !ItemEntity.TryCreate(equipment, target.BaseDefinition, 1, null, upgrades, out var upgraded)) return false;
        if (target.WeaponRuntimeState is { } weapon)
        {
            if (weapon.Revision >= long.MaxValue - 1 || weapon.Rounds > upgraded.WeaponRuntimeState!.Capacity) return false;
            upgraded.WeaponRuntimeState.Restore(weapon.Revision + 1, weapon.NextEligibleTick, weapon.Sequence,
                weapon.LastAcceptedTick, weapon.Rounds, weapon.ReloadStartTick, weapon.ReloadDeadlineTick);
        }
        upgraded.ToolRuntimeState = target.ToolRuntimeState;
        upgraded.CopyAbilitiesFrom(target);
        slots[location.SlotIndex] = upgraded;
        if (!Valid(cargo, slots)) return false;
        PrepareItems(cargo, slots).Install();
        Publishing = true;
        try { cargo.Publish(); }
        finally { Publishing = false; }
        return true;
    }
}
