using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.ItemSystem;

public sealed partial class ItemStore
{
    internal TransferResult TransferRuntime(ItemLocation cargo, ItemLocation equipment, ItemEntityId? cargoItem,
        ItemEntityId amplifier, int slot, long inventoryRevision, long equipmentRevision, long tick, bool commit,
        Action<IReadOnlyList<ItemEntity?>>? preview = null)
    {
        if (Publishing) return TransferResult.PublicationInProgress;
        if (!_containers.TryGetValue(cargo.ContainerId, out var inventory) ||
            !_containers.TryGetValue(equipment.ContainerId, out var equipped) || equipped == inventory ||
            (uint)cargo.SlotIndex >= inventory.Capacity || (uint)equipment.SlotIndex >= equipped.Capacity ||
            inventory.Disposed || equipped.Disposed || tick < 0) return TransferResult.InvalidLocation;
        if (inventoryRevision != inventory.Revision || equipmentRevision != equipped.Revision)
            return TransferResult.StaleRevision;
        var incoming = inventory.Entities[cargo.SlotIndex];
        var module = equipped.Entities[equipment.SlotIndex];
        if (module == null || module.Id != amplifier || incoming?.Id != cargoItem) return TransferResult.StaleEntity;
        if ((uint)slot >= module.RuntimeSlots.Length) return TransferResult.InvalidLocation;
        var outgoing = module.RuntimeSlots[slot];
        if (outgoing == null && incoming == null) return TransferResult.NoChange;
        if (outgoing != null && outgoing.CooldownDeadlineTicks[0] > tick ||
            incoming != null && (!module.CanInstall(slot, incoming.ItemDefinition) ||
                incoming.CooldownDeadlineTicks[0] > tick)) return TransferResult.IncompatiblePlacement;

        var updated = module.Copy();
        updated.RuntimeSlots[slot] = incoming;
        var inventorySlots = (ItemEntity?[])inventory.Entities.Clone();
        var equipmentSlots = (ItemEntity?[])equipped.Entities.Clone();
        inventorySlots[cargo.SlotIndex] = outgoing;
        equipmentSlots[equipment.SlotIndex] = updated;
        var changes = new Dictionary<ItemContainer, ItemEntity?[]> { [inventory] = inventorySlots, [equipped] = equipmentSlots };
        PreparedTransaction transaction;
        try { transaction = Prepare(changes); }
        catch (ArgumentException) { return TransferResult.IncompatiblePlacement; }
        catch (InvalidOperationException) { return TransferResult.IncompatiblePlacement; }
        catch (OverflowException) { return TransferResult.CapacityExceeded; }
        if (!commit)
        {
            preview?.Invoke(equipmentSlots);
            return TransferResult.Success;
        }
        transaction.Commit();
        Publish(changes.Keys);
        return TransferResult.Success;
    }
}
