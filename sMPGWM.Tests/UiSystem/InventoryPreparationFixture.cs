using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.UiSystem;

internal sealed class InventoryPreparationFixture : IDisposable
{
    internal InventoryController Inventory { get; }
    internal EquipmentController Equipment { get; }
    internal InventoryEquipmentTransferService Transfers { get; }

    internal InventoryPreparationFixture(bool restoreLargeInventory = false)
    {
        Inventory = new InventoryController();
        Equipment = new EquipmentController(Inventory.ItemStore);
        Assert.That(Inventory.ItemStore.CreateItems(Inventory.ItemContainer, "ion_thruster", restoreLargeInventory ? 4000 : 1),
            Is.EqualTo(InventoryResult.Success));
        EquipLoadout();
        if (restoreLargeInventory)
        {
            var cargo = Inventory.ItemStore.Capture(Inventory.ItemContainer);
            var equipment = Inventory.ItemStore.Capture(Equipment.ItemContainer);
            Equipment.Dispose();
            Inventory.Dispose();
            Inventory = new InventoryController();
            Equipment = new EquipmentController(Inventory.ItemStore);
            Inventory.ItemStore.Restore(new[] {
                new ItemContainerRestoration(Inventory.ItemContainer, cargo),
                new ItemContainerRestoration(Equipment.ItemContainer, equipment)
            });
        }
        Transfers = new InventoryEquipmentTransferService(Inventory, Equipment);
    }

    private void EquipLoadout()
    {
        var temporary = Inventory.ItemStore.CreateContainer(1);
        try
        {
            foreach (var entry in GameplayDefinitions.Current.Loadouts.GetById("development").Equipment)
            {
                Assert.That(Inventory.ItemStore.CreateItems(temporary, entry.ItemId, 1), Is.EqualTo(InventoryResult.Success));
                var slot = -1;
                for (var index = 0; index < Equipment.Definitions.Count; index++)
                    if (Equipment.Definitions[index].Key == entry.Slot) { slot = index; break; }
                Assert.That(slot, Is.GreaterThanOrEqualTo(0), entry.Slot);
                var id = temporary.Slots[0]!.Value;
                Assert.That(Inventory.ItemStore.TransferItem(id, new ItemLocation(temporary.Id, 0),
                    new ItemLocation(Equipment.ItemContainer.Id, slot), temporary.Revision, Equipment.Revision),
                    Is.EqualTo(TransferResult.Success));
            }
        }
        finally { Inventory.ItemStore.DestroyContainer(temporary); }
    }

    public void Dispose()
    {
        Transfers.Dispose(); Equipment.Dispose(); Inventory.Dispose();
    }
}
