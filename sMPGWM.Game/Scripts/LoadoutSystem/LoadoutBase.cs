using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.LoadoutSystem;

public abstract class LoadoutBase(string name) : ILoadout
{
    protected string Name { get; } = name;
    public virtual IReadOnlyList<AbilitySelectionEntry> SelectedAbilities => Array.Empty<AbilitySelectionEntry>();

    public virtual void ValidateDefinitions(DefinitionSet<ItemDefinition> items)
    {
        foreach (var slot in EquipmentSlotDefinition.Defaults)
        {
            var definitionId = GetEquipmentItem(slot);
            if (definitionId == null) continue;
            if (!items.TryGetById(definitionId, out var definition))
                throw new ArgumentException($"{Name} loadout slot '{slot.Key}': missing required item '{definitionId}'.");
            if (slot.IsWeaponSlot ? WeaponSlotPolicy.GetCost(definition.CategoryId) == 0 : definition.CategoryId != slot.AcceptedCategory)
            {
                var message = $"{Name} equipment '{definition.Id}', CategoryId: does not fit '{slot.Key}'.";
                if (items.SourceFor(definition.Id) is { } source) throw new CatalogueLoadException(source, message);
                throw new ArgumentException(message);
            }
        }
    }

    public abstract void Equip(ShipController ship, InventoryController inventory);

    protected abstract string? GetEquipmentItem(EquipmentSlotDefinition slot);
}
