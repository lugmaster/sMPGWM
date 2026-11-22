using System;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.LoadoutSystem;

public sealed class DevelopmentLoadout() : LoadoutBase("Development")
{
    private static readonly (string Id, long Quantity)[] InventoryExamples =
    [
        ("ion_thruster", 2),
        ("impuls_thruster", 2),
        ("iron_hull", 2),
        ("steel_hull", 2),
        ("electromagnetic_deflector", 2),
        ("plasma_field_deflector", 2),
        ("neutron_reactor", 2),
        ("fusion_reactor", 2),
        ("basic_radar", 2),
        ("advanced_radar", 2),
        ("basic_scanner", 2),
        ("basic_weapon_fixture", 2),
        ("vulcan_mk1", 2),
        ("laser_mk1", 2),
        ("mock_standard_medium_weapon", 2),
        ("mock_advanced_medium_weapon", 2),
        ("mock_standard_heavy_weapon", 2),
        ("mock_advanced_heavy_weapon", 2),
        ("mock_standard_consumable", 27),
        ("mock_advanced_consumable", 1250),
        // TEST-SUPPORT: ABILITY-CONSUMABLE-SEED-001
        // Tests: sMPGWM.Tests.ConsumableAbilityTests
        // Tests: sMPGWM.Tests.GamePlaySystem.InitialPlayerStateTests
        // Tests: sMPGWM.Tests.LoadoutSystem.LoadoutValidationTests
        ("heal-mock-item", 20),
        ("disrupted-mock-item", 20),
        ("revive-mock-item", 20),
        ("onDeathFailSafe-mock-item", 20),
        ("energyProductionSurge-mock-item", 20),
        ("lithium_ore", 27),
        ("iron_ore", 1250),
        ("coal", 25),
        ("titanium_ore", 25),
        ("organic_ore", 25),
        ("uranium_crystal", 25),
        ("red_crystal", 25),
        ("purple_crystal", 25)
    ];

    public override void ValidateDefinitions(DefinitionSet<ItemDefinition> items)
    {
        base.ValidateDefinitions(items);
        foreach (var (id, _) in InventoryExamples)
            if (!items.TryGetById(id, out _))
                throw new ArgumentException($"{Name} inventory: missing required item '{id}'.");
    }

    public override void Equip(ShipController ship, InventoryController inventory)
    {
        var store = ship.EquipmentController.ItemStore;
        var equipment = ship.EquipmentController;
        if (!ReferenceEquals(store, inventory.ItemStore)) throw new ArgumentException("Development inventory belongs to a different store.");
        ValidateDefinitions(GameplayDefinitions.Current.Items);
        foreach (var (id, quantity) in InventoryExamples)
        {
            var result = store.CreateItems(inventory.ItemContainer, id, quantity);
            if (result != InventoryResult.Success)
                throw new InvalidOperationException($"Could not create development item '{id}': {result}.");
        }
        for (var pass = 0; pass < 2; pass++)
        {
            for (var index = 0; index < equipment.Definitions.Count; index++)
            {
                var slot = equipment.Definitions[index];
                if (slot.IsWeaponSlot != (pass == 1) || equipment.ItemContainer.Entities[index] != null) continue;
                var definition = GetEquipmentItem(slot);
                if (definition == null) continue;
                var sourceIndex = Find(inventory.ItemContainer, definition);
                if (sourceIndex < 0)
                {
                    if (store.CreateItems(inventory.ItemContainer, definition, 1) != InventoryResult.Success)
                        throw new InvalidOperationException("Could not create development equipment: " + definition);
                    sourceIndex = Find(inventory.ItemContainer, definition);
                }
                var item = inventory.ItemContainer.Entities[sourceIndex]!;
                if (store.TransferItem(item.Id, new(inventory.ItemContainer.Id, sourceIndex), new(equipment.ItemContainer.Id, index),
                        inventory.ItemContainer.Revision, equipment.ItemContainer.Revision) != TransferResult.Success)
                    throw new InvalidOperationException("Could not equip development item: " + definition);
            }
        }
        equipment.ApplyWeaponGroupDefinition(["weapon_1", "weapon_3"], ["weapon_2"]);
    }

    protected override string? GetEquipmentItem(EquipmentSlotDefinition slot) => slot.Key switch
    {
        "engine" => "impuls_thruster",
        "hull" => "steel_hull",
        "shield_generator" => "plasma_field_deflector",
        "reactor" => "fusion_reactor",
        "battery" => "lithium_graphite_battery",
        "radar" => "basic_radar",
        "scanner" => "basic_scanner",
        "weapon_fixture" => "advanced_weapon_fixture",
        "weapon_1" => "vulcan_mk1",
        "weapon_2" => "laser_mk1",
        "weapon_3" => "mock_standard_heavy_weapon",
        _ => null
    };

    private static int Find(ItemContainer inventory, string definition)
    {
        for (var i = 0; i < inventory.Entities.Length; i++)
            if (inventory.Entities[i]?.DefinitionId == definition) return i;
        return -1;
    }
}
