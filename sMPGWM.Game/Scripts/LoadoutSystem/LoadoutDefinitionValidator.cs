using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.LoadoutSystem;

internal static class LoadoutDefinitionValidator
{
    internal static void Validate(LoadoutDefinition loadout, DefinitionSet<ItemDefinition> items)
    {
        if (loadout.StartingCurrency < 0) throw new ArgumentException($"{loadout.DisplayName} loadout: starting currency must be nonnegative.");
        var slots = new HashSet<string>(StringComparer.Ordinal);
        var capacity = 0;
        var used = 0;
        var toolCapacity = 0;
        var usedTools = 0;
        foreach (var entry in loadout.Equipment)
        {
            if (!slots.Add(entry.Slot)) throw new ArgumentException($"{loadout.DisplayName} loadout: duplicate slot '{entry.Slot}'.");
            var slot = FindSlot(entry.Slot) ?? throw new ArgumentException($"{loadout.DisplayName} loadout: unknown slot '{entry.Slot}'.");
            if (!items.TryGetById(entry.ItemId, out var item))
                throw new ArgumentException($"{loadout.DisplayName} loadout slot '{entry.Slot}': missing required item '{entry.ItemId}'.");
            if (!slot.Accepts(item.CategoryId))
            {
                var message = $"{loadout.DisplayName} equipment '{item.Id}', CategoryId: does not fit '{slot.Key}'.";
                if (items.SourceFor(item.Id) is { } source) throw new CatalogueLoadException(source, message);
                throw new ArgumentException(message);
            }
            if (entry.Slot == "weapon_fixture") capacity = WeaponSlotPolicy.GetCapacity(item);
            used += WeaponSlotPolicy.GetCost(item.CategoryId);
            if (entry.Slot == "tool_fixture") toolCapacity = ToolSlotPolicy.GetCapacity(item);
            usedTools += ToolSlotPolicy.GetCost(item);
        }
        if (used > capacity) throw new ArgumentException($"{loadout.DisplayName} loadout: weapon capacity {capacity} is insufficient for cost {used}.");
        ValidateWeapons(loadout, loadout.PrimaryWeapons);
        ValidateWeapons(loadout, loadout.SecondaryWeapons);
        if (usedTools > toolCapacity) throw new ArgumentException($"{loadout.DisplayName} loadout: tool capacity {toolCapacity} is insufficient for cost {usedTools}.");
        ValidateTools(loadout, loadout.PrimaryTools);
        ValidateTools(loadout, loadout.SecondaryTools);
    }

    internal static void Validate(StartingInventoryDefinition inventory, DefinitionSet<ItemDefinition> items,
        GameplayCatalogues? catalogues = null)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        long stacks = 0;
        foreach (var entry in inventory.Items)
        {
            if (!ids.Add(entry.ItemId)) throw new ArgumentException($"{inventory.DisplayName} inventory: duplicate item '{entry.ItemId}'.");
            if (!items.TryGetById(entry.ItemId, out var item))
                throw new ArgumentException($"{inventory.DisplayName} inventory: missing required item '{entry.ItemId}'.");
            if (entry.QualityId != null && (item is not IngredientItemDefinition ingredient ||
                catalogues != null && !EquipmentUpgradeRules.Qualities(ingredient, catalogues).TryGetById(entry.QualityId, out _)))
                throw new ArgumentException($"{inventory.DisplayName} inventory: invalid QualityId '{entry.QualityId}' for '{entry.ItemId}'.");
            if (entry.Quantity <= 0) throw new ArgumentException($"{inventory.DisplayName} inventory: quantity must be positive for '{entry.ItemId}'.");
            var needed = entry.Quantity / item.StackLimit + (entry.Quantity % item.StackLimit == 0 ? 0 : 1);
            if (needed > ItemContainer.MaxCapacity - stacks)
                throw new ArgumentException($"{inventory.DisplayName} inventory: starting cargo exceeds container capacity.");
            stacks += needed;
        }
    }

    internal static void ValidateAbilities(LoadoutDefinition loadout, GameplayCatalogues catalogues)
    {
        var selections = new HashSet<AbilitySelectionEntry>();
        foreach (var entry in loadout.SelectedAbilities)
        {
            if (!selections.Add(entry) || !catalogues.AbilityDefinitions.TryGetById(entry.AbilityId, out var ability))
                throw new ArgumentException($"{loadout.DisplayName} loadout: duplicate or unknown ability '{entry.AbilityId}'.");
            var valid = false;
            switch (entry.Kind)
            {
                case AbilitySourceKind.Equipment:
                    foreach (var equipped in loadout.Equipment)
                        if (equipped.Slot == entry.Key)
                            valid = Provides(catalogues.Items.GetById(equipped.ItemId).AbilityIds, entry.AbilityId);
                    break;
                case AbilitySourceKind.Consumable:
                    valid = catalogues.Items.TryGetById(entry.Key, out var item) &&
                        ItemSystem.Hotbar.ItemHotbarPolicy.IsConsumable(item.CategoryName) && Provides(item.AbilityIds, entry.AbilityId);
                    break;
                case AbilitySourceKind.AllShips:
                    valid = entry.Key == "" && ability.Availability == AbilityAvailability.AllShips;
                    break;
            }
            if (!valid) throw new ArgumentException($"{loadout.DisplayName} loadout: ability '{entry.AbilityId}' is not provided by {entry.Kind} '{entry.Key}'.");
        }
    }

    private static bool Provides(IReadOnlyList<string> ids, string id)
    {
        foreach (var candidate in ids) if (candidate == id) return true;
        return false;
    }

    private static void ValidateWeapons(LoadoutDefinition loadout, IReadOnlyList<string> weapons)
    {
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in weapons)
        {
            var found = false;
            foreach (var entry in loadout.Equipment)
                if (entry.Slot == key && FindSlot(key)?.IsWeaponSlot == true) { found = true; break; }
            if (!found || !unique.Add(key))
                throw new ArgumentException($"{loadout.DisplayName} loadout: weapon group references missing or duplicate weapon '{key}'.");
        }
    }

    private static EquipmentSlotDefinition? FindSlot(string key)
    {
        foreach (var slot in EquipmentSlotDefinition.Defaults) if (slot.Key == key) return slot;
        return null;
    }

    private static void ValidateTools(LoadoutDefinition loadout, IReadOnlyList<string> tools)
    {
        var unique = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in tools)
        {
            var found = false;
            foreach (var entry in loadout.Equipment)
                if (entry.Slot == key && FindSlot(key)?.IsToolSlot == true) { found = true; break; }
            if (!found || !unique.Add(key))
                throw new ArgumentException($"{loadout.DisplayName} loadout: tool group references missing or duplicate tool '{key}'.");
        }
    }
}
