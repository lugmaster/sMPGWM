using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests;

internal static class EquipmentTransitions
{
    internal static int Remove(ShipController ship, string key)
    {
        var equipment = ship.Equipment;
        var item = equipment.Snapshot.Slots[equipment.FindSlot(key)]!;
        for (var i = 0; i < ship.Inventory.Capacity; i++)
        {
            if (ship.Inventory.Snapshot.Slots[i] != null) continue;
            Assert.That(ship.ControllingPlayer!.Transfer(new(0, ItemCellAddress.Equipment(key), item.Id,
                ItemCellAddress.Inventory(i), null, ship.Inventory.Revision, equipment.Revision)), Is.EqualTo(TransferResult.Success));
            return i;
        }
        throw new InvalidOperationException("No empty inventory cell.");
    }

    internal static void Install(ShipController ship, string key, int index)
    {
        var item = ship.Inventory.Snapshot.Slots[index]!;
        Assert.That(ship.ControllingPlayer!.Transfer(new(0, ItemCellAddress.Inventory(index), item.Id,
            ItemCellAddress.Equipment(key), null, ship.Inventory.Revision, ship.Equipment.Revision)), Is.EqualTo(TransferResult.Success));
    }
}
