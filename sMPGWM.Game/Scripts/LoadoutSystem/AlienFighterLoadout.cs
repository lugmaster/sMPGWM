using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.EquipmentSystem;

namespace sMPGWM.Scripts.LoadoutSystem;

public sealed class AlienFighterLoadout() : LoadoutBase("Alien")
{
    public override IReadOnlyList<AbilitySelectionEntry> SelectedAbilities { get; } = Array.AsReadOnly<AbilitySelectionEntry>(
        [new("shieldCapacityBoost", AbilitySourceKind.Equipment, "shield_generator")]);

    public override void Equip(ShipController ship, InventoryController inventory)
    {
        var store = ship.EquipmentController.ItemStore;
        var equipment = ship.EquipmentController;
        if (!ReferenceEquals(store, inventory.ItemStore)) throw new ArgumentException("Alien inventory belongs to a different store.");
        var equippedAny = false;
        for (var pass = 0; pass < 2; pass++)
        {
            for (var index = 0; index < equipment.Definitions.Count; index++)
            {
                var slot = equipment.Definitions[index];
                if (slot.IsWeaponSlot != (pass == 1) || equipment.ItemContainer.Entities[index] != null) continue;
                var definition = GetEquipmentItem(slot);
                if (definition == null) continue;
                equippedAny = true;
                var sourceIndex = Find(inventory.ItemContainer, definition);
                if (sourceIndex < 0)
                {
                    if (store.CreateItems(inventory.ItemContainer, definition, 1) != InventoryResult.Success)
                        throw new InvalidOperationException("Could not create alien equipment: " + definition);
                    sourceIndex = Find(inventory.ItemContainer, definition);
                }
                var item = inventory.ItemContainer.Entities[sourceIndex]!;
                if (store.TransferItem(item.Id, new(inventory.ItemContainer.Id, sourceIndex), new(equipment.ItemContainer.Id, index),
                        inventory.ItemContainer.Revision, equipment.ItemContainer.Revision) != TransferResult.Success)
                    throw new InvalidOperationException("Could not equip alien item: " + definition);
            }
        }
        if (equippedAny) equipment.ApplyWeaponGroupDefinition(["weapon_1"], []);
    }

    protected override string? GetEquipmentItem(EquipmentSlotDefinition slot) => slot.Key switch
    {
        "engine" => "ion_thruster",
        "hull" => "iron_hull",
        "shield_generator" => "electromagnetic_deflector",
        "reactor" => "neutron_reactor",
        "battery" => "lithium_graphite_battery",
        "weapon_fixture" => "basic_weapon_fixture",
        "weapon_1" => "vulcan_mk1",
        _ => null
    };

    private static int Find(ItemContainer inventory, string definition)
    {
        for (var i = 0; i < inventory.Entities.Length; i++)
            if (inventory.Entities[i]?.DefinitionId == definition) return i;
        return -1;
    }
}
