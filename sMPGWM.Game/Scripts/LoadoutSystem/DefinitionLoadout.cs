using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.LoadoutSystem;

public class DefinitionLoadout : ILoadout
{
    private readonly LoadoutDefinition? _loadout;
    private readonly StartingInventoryDefinition? _inventory;
    public string LoadoutId { get; }
    public long StartingCurrency => Definition.StartingCurrency;
    public string InventoryId => Definition.StartingInventoryId;
    private LoadoutDefinition Definition => _loadout ?? GameplayDefinitions.Current.Loadouts.GetById(LoadoutId);
    private StartingInventoryDefinition Inventory => _inventory ?? GameplayDefinitions.Current.StartingInventories.GetById(InventoryId);
    public IReadOnlyList<AbilitySelectionEntry> SelectedAbilities => Definition.SelectedAbilities;

    public DefinitionLoadout(string loadoutId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loadoutId);
        LoadoutId = loadoutId;
    }

    public DefinitionLoadout(LoadoutDefinition loadout, StartingInventoryDefinition inventory) : this(loadout.Id)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        if (inventory.Id != loadout.StartingInventoryId)
            throw new ArgumentException($"Loadout '{loadout.Id}' requires starting inventory '{loadout.StartingInventoryId}'.", nameof(inventory));
        _loadout = loadout;
        _inventory = inventory;
    }

    public void ValidateDefinitions(DefinitionSet<ItemDefinition> items)
    {
        LoadoutDefinitionValidator.Validate(Definition, items);
        LoadoutDefinitionValidator.Validate(Inventory, items);
    }

    public void Equip(ShipController ship, InventoryController inventory)
    {
        var store = ship.EquipmentController.ItemStore;
        var equipment = ship.EquipmentController;
        if (!ReferenceEquals(store, inventory.ItemStore)) throw new ArgumentException("Loadout inventory belongs to a different store.");
        ValidateDefinitions(GameplayDefinitions.Current.Items);
        var definition = Definition;
        var equippedAny = false;
        var staging = store.CreateContainer(1);
        try
        {
            for (var pass = 0; pass < 2; pass++)
                foreach (var entry in definition.Equipment)
                {
                    var index = equipment.FindSlot(entry.Slot);
                    if (index < 0) throw new ArgumentException($"Loadout '{LoadoutId}' requires slot '{entry.Slot}'.");
                    if (equipment.Definitions[index].IsFixtureSlot != (pass == 1) || equipment.ItemContainer.Entities[index] != null) continue;
                    if (store.CreateItems(staging, entry.ItemId, 1) != InventoryResult.Success)
                        throw new InvalidOperationException($"Could not create loadout equipment '{entry.ItemId}'.");
                    var item = staging.Entities[0]!;
                    if (store.TransferItem(item.Id, new(staging.Id, 0), new(equipment.ItemContainer.Id, index),
                            staging.Revision, equipment.ItemContainer.Revision) != TransferResult.Success)
                        throw new InvalidOperationException($"Could not equip loadout item '{entry.ItemId}' in '{entry.Slot}'.");
                    for (var position = 0; position < entry.RuntimeIds.Length; position++)
                    {
                        if (entry.RuntimeIds[position] is not { } runtime) continue;
                        if (store.CreateItems(staging, runtime, 1) != InventoryResult.Success ||
                            store.TransferRuntime(new(staging.Id, 0), new(equipment.ItemContainer.Id, index),
                                staging.Entities[0]!.Id, item.Id, position, staging.Revision, equipment.ItemContainer.Revision,
                                0, true) != TransferResult.Success)
                            throw new InvalidOperationException($"Could not install runtime '{runtime}' in '{entry.Slot}'.");
                    }
                    equippedAny = true;
                }
        }
        finally { store.DestroyContainer(staging); }
        if (equippedAny)
            equipment.ApplyWeaponGroupDefinition(Copy(definition.PrimaryWeapons), Copy(definition.SecondaryWeapons));
        foreach (var selection in definition.SelectedAbilities)
        {
            if (selection.Kind != AbilitySourceKind.Consumable) continue;
            var selected = equipment.SetConsumable(selection.Key, true, equipment.Revision);
            if (selected is not (TransferResult.Success or TransferResult.NoChange))
                throw new InvalidOperationException($"Could not equip consumable '{selection.Key}': {selected}.");
        }
        foreach (var entry in Inventory.Items)
        {
            var result = store.CreateItems(inventory.ItemContainer, entry.ItemId, entry.Quantity, entry.QualityId);
            if (result != InventoryResult.Success)
                throw new InvalidOperationException($"Could not create starting inventory '{entry.ItemId}': {result}.");
        }
    }

    private static string[] Copy(IReadOnlyList<string> source)
    {
        var result = new string[source.Count];
        for (var i = 0; i < source.Count; i++) result[i] = source[i];
        return result;
    }
}
