using System;
using System.Collections;
using System.Collections.Generic;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

internal sealed class InventoryProjectedCells(InventorySnapshot snapshot, int[] addresses, int[]? visualSlots, int count)
    : IReadOnlyList<ItemCellBinding>
{
    public int Count => count;

    public ItemCellBinding this[int index]
    {
        get
        {
            if ((uint)index >= (uint)count) throw new ArgumentOutOfRangeException(nameof(index));
            var address = addresses[index];
            return new ItemCellBinding(ItemCellAddress.Inventory(address), snapshot.Slots[address], snapshot.Revision)
            {
                VisualSlot = visualSlots == null ? null : visualSlots[index]
            };
        }
    }

    public IEnumerator<ItemCellBinding> GetEnumerator()
    {
        for (var index = 0; index < count; index++) yield return this[index];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
