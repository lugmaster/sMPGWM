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
        var upgraded = false;
        string? module = null;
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
            if (entry.RuntimeIds.Length > (item.RuntimeSlots?.Count ?? 0))
                throw new ArgumentException($"{loadout.DisplayName} loadout: too many RuntimeIds for '{entry.ItemId}'.");
            if (entry.RuntimeIds.Length != 0)
            {
                var skills = new HashSet<string>(StringComparer.Ordinal);
                foreach (var ability in item.Abilities) skills.Add(ability.AbilityId);
                foreach (var runtime in entry.RuntimeIds)
                    if (runtime != null && (!items.TryGetById(runtime, out var installed) ||
                        !item.RuntimeSlots!.Accepts(installed) || !skills.Add(installed.Abilities[0].AbilityId)))
                        throw new ArgumentException($"{loadout.DisplayName} loadout: invalid or duplicate runtime '{runtime}' for '{entry.ItemId}'.");
            }
            if (item is HightechItemDefinition hightech)
            {
                if (module == hightech.Archetype) throw new ArgumentException($"{loadout.DisplayName} loadout: duplicate high-tech module '{item.Id}'.");
                module = hightech.Archetype;
                upgraded |= hightech.HeavyWeaponUpgrade;
            }
            if (item is ToolFixtureItemDefinition fixture) toolCapacity = fixture.ToolSlots;
            if (item is ToolItemDefinition) usedTools++;
        }
        foreach (var entry in loadout.Equipment)
            if (items.GetById(entry.ItemId) is WeaponItemDefinition weapon && !WeaponSlotPolicy.Accepts(entry.Slot, weapon.CategoryId, upgraded))
                throw new ArgumentException($"{loadout.DisplayName} loadout: '{entry.ItemId}' does not fit mount '{entry.Slot}'.");
        var consumables = new HashSet<string>(StringComparer.Ordinal);
        foreach (var selection in loadout.SelectedAbilities)
            if (selection.Kind == AbilitySourceKind.Consumable && consumables.Add(selection.Key)) usedTools++;
        ValidateWeapons(loadout, loadout.PrimaryWeapons, items);
        ValidateWeapons(loadout, loadout.SecondaryWeapons, items);
        if (usedTools > toolCapacity) throw new ArgumentException($"{loadout.DisplayName} loadout: tool capacity {toolCapacity} is insufficient for cost {usedTools}.");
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
            if (item.CategoryId == "turret")
                throw new ArgumentException($"Mounted turret '{item.Id}' cannot be placed in starting cargo.");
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
            if (!selections.Add(entry) || !catalogues.AbilityDefinitions.TryGetById(entry.AbilityId, out _))
                throw new ArgumentException($"{loadout.DisplayName} loadout: duplicate or unknown ability '{entry.AbilityId}'.");
            var valid = false;
            switch (entry.Kind)
            {
                case AbilitySourceKind.Equipment:
                    foreach (var equipped in loadout.Equipment)
                        if (equipped.Slot == entry.Key)
                        {
                            valid = Provides(catalogues.Items.GetById(equipped.ItemId).Abilities, entry.AbilityId);
                            foreach (var runtime in equipped.RuntimeIds)
                                if (runtime != null && Provides(catalogues.Items.GetById(runtime).Abilities, entry.AbilityId))
                                    valid = true;
                        }
                    break;
                case AbilitySourceKind.Consumable:
                    valid = catalogues.Items.TryGetById(entry.Key, out var item) &&
                        item is ConsumableItemDefinition && Provides(item.Abilities, entry.AbilityId);
                    break;
            }
            if (!valid) throw new ArgumentException($"{loadout.DisplayName} loadout: ability '{entry.AbilityId}' is not provided by {entry.Kind} '{entry.Key}'.");
        }
    }

    private static bool Provides(AbilitySourceEntry[] ids, string id)
    {
        foreach (var candidate in ids) if (candidate.AbilityId == id) return true;
        return false;
    }

    private static void ValidateWeapons(LoadoutDefinition loadout, IReadOnlyList<string> weapons, DefinitionSet<ItemDefinition> items)
    {
        var unique = new HashSet<string>(StringComparer.Ordinal);
        WeaponItemDefinition? first = null;
        foreach (var key in weapons)
        {
            WeaponItemDefinition? weapon = null;
            foreach (var entry in loadout.Equipment)
                if (entry.Slot == key) { weapon = items.GetById(entry.ItemId) as WeaponItemDefinition; break; }
            if (weapon == null || !unique.Add(key))
                throw new ArgumentException($"{loadout.DisplayName} loadout: weapon group references missing or duplicate weapon '{key}'.");
            if (first != null && !first.CanPairWith(weapon))
                throw new ArgumentException($"{loadout.DisplayName} loadout: weapon group requires matching light or medium weapon archetypes.");
            first = weapon;
        }
    }

    private static EquipmentSlotDefinition? FindSlot(string key)
    {
        foreach (var slot in EquipmentSlotDefinition.Defaults) if (slot.Key == key) return slot;
        return null;
    }
}
