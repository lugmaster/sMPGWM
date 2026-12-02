using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.UiSystem;

internal sealed class InventoryPreparationFixture : IDisposable
{
    private readonly bool _ownsModels = true;
    internal InventoryController Inventory { get; }
    internal EquipmentController Equipment { get; }
    internal InventoryEquipmentTransferService Transfers { get; }
    internal ItemEntityId PartialStackA { get; private set; }
    internal ItemEntityId PartialStackB { get; private set; }

    internal InventoryPreparationFixture(bool restored = false)
    {
        Inventory = new InventoryController();
        Equipment = new EquipmentController(Inventory.ItemStore);
        Transfers = new InventoryEquipmentTransferService(Inventory, Equipment);
        SeedCargoAndEquipment(true);
        if (restored)
        {
            var cargo = Inventory.ItemStore.Capture(Inventory.ItemContainer);
            var equipment = Inventory.ItemStore.Capture(Equipment.ItemContainer);
            Transfers.Dispose();
            Equipment.Dispose();
            Inventory.Dispose();
            Inventory = new InventoryController();
            Equipment = new EquipmentController(Inventory.ItemStore);
            Inventory.ItemStore.Restore(new[] {
                new ItemContainerRestoration(Inventory.ItemContainer, cargo),
                new ItemContainerRestoration(Equipment.ItemContainer, equipment)
            });
            Transfers = new InventoryEquipmentTransferService(Inventory, Equipment);
            AssertFull();
        }
    }

    internal InventoryPreparationFixture(InventoryController inventory, EquipmentController equipment,
        InventoryEquipmentTransferService transfers, bool seed)
    {
        _ownsModels = false;
        Inventory = inventory;
        Equipment = equipment;
        Transfers = transfers;
        if (seed) SeedCargoAndEquipment(false);
        else
        {
            AssertFull();
            PartialStackA = inventory.ItemContainer.Slots[3998]!.Value;
            PartialStackB = inventory.ItemContainer.Slots[3999]!.Value;
        }
    }

    private void SeedCargoAndEquipment(bool seedEquipment)
    {
        Require(Inventory.InventorySnapshot.Occupied.Count == 0, "Seed requires empty cargo.");
        var definitions = new List<ItemDefinition>();
        foreach (var id in new[] { "ion_thruster", "impuls_thruster", "iron_hull", "vulcan_mk1", "hydrogen" })
            definitions.Add(GameplayDefinitions.Current.Items.GetById(id));
        foreach (var definition in GameplayDefinitions.Current.Items.All)
            if (definition.CanStack && definition.Id != "hydrogen") { definitions.Add(definition); break; }
        var remaining = 3998;
        for (var index = 0; index < definitions.Count; index++)
        {
            var slots = remaining / (definitions.Count - index);
            var definition = definitions[index];
            Require(Inventory.ItemStore.CreateItems(Inventory.ItemContainer, definition.Id,
                (long)slots * definition.StackLimit) == InventoryResult.Success, "Cargo seeding failed.");
            remaining -= slots;
        }
        var temporary = Inventory.ItemStore.CreateContainer(1);
        try
        {
            PartialStackA = SeedPartial(temporary, 3998);
            PartialStackB = SeedPartial(temporary, 3999);
            if (seedEquipment) foreach (var entry in GameplayDefinitions.Current.Loadouts.GetById("development").Equipment)
            {
                Require(Inventory.ItemStore.CreateItems(temporary, entry.ItemId, 1) == InventoryResult.Success, "Equipment seeding failed.");
                var slot = -1;
                for (var index = 0; index < Equipment.Definitions.Count; index++)
                    if (Equipment.Definitions[index].Key == entry.Slot) { slot = index; break; }
                Require(slot >= 0, "Unknown loadout slot.");
                var id = temporary.Slots[0]!.Value;
                Require(Inventory.ItemStore.TransferItem(id, new ItemLocation(temporary.Id, 0),
                    new ItemLocation(Equipment.ItemContainer.Id, slot), temporary.Revision, Equipment.Revision)
                    == TransferResult.Success, "Equipment transfer failed.");
            }
        }
        finally { Inventory.ItemStore.DestroyContainer(temporary); }
        AssertFull();
    }

    private ItemEntityId SeedPartial(ItemContainer temporary, int destination)
    {
        Require(Inventory.ItemStore.CreateItems(temporary, "hydrogen", 1) == InventoryResult.Success, "Partial stack creation failed.");
        var id = temporary.Slots[0]!.Value;
        Require(Inventory.ItemStore.TransferItem(id, new ItemLocation(temporary.Id, 0),
            new ItemLocation(Inventory.ItemContainer.Id, destination), temporary.Revision, Inventory.Revision)
            == TransferResult.Success, "Partial stack transfer failed.");
        return id;
    }

    internal void AssertFull()
    {
        Require(Inventory.InventorySnapshot.Occupied.Count == 4000, "Expected exactly 4,000 occupied slots.");
        Require(Inventory.Capacity == 4032, "Expected 4,032 allocated slots.");
        Require(Inventory.InventorySnapshot.EmptyAddresses.Count == 32, "Expected 32 empty slots.");
    }

    internal Dictionary<string, long> Quantities()
    {
        var quantities = new Dictionary<string, long>();
        foreach (var entry in Inventory.InventorySnapshot.Occupied)
        {
            quantities.TryGetValue(entry.Entity.DefinitionId, out var count);
            quantities[entry.Entity.DefinitionId] = count + entry.Entity.Count;
        }
        return quantities;
    }

    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public void Dispose()
    {
        if (!_ownsModels) return;
        Transfers.Dispose(); Equipment.Dispose(); Inventory.Dispose();
    }
}
