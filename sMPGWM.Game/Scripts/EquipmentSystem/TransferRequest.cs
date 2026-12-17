using System;
using System.Collections.Generic;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EquipmentSystem;

public sealed record TransferRequest(ulong EditSession, ItemCellAddress Source, ItemEntityId SourceEntity,
    ItemCellAddress Destination, ItemEntityId? DestinationEntity, long InventoryRevision, long EquipmentRevision, int? Quantity = null,
    int? RuntimeSlot = null)
{
    internal TransferResult TransferRuntime(ItemStore store, ItemLocation from, ItemLocation to, long tick, bool commit,
        Action<IReadOnlyList<ItemEntity?>>? preview = null)
    {
        if (RuntimeSlot is not { } slot || Quantity.HasValue ||
            Source.InventoryAddress.HasValue == Destination.InventoryAddress.HasValue) return TransferResult.InvalidLocation;
        if (Source.InventoryAddress.HasValue && DestinationEntity is { } module)
            return store.TransferRuntime(from, to, SourceEntity, module, slot, InventoryRevision, EquipmentRevision, tick, commit, preview);
        if (Source.EquipmentSlotKey != null)
            return store.TransferRuntime(to, from, DestinationEntity, SourceEntity, slot, InventoryRevision, EquipmentRevision, tick, commit, preview);
        return TransferResult.InvalidLocation;
    }
}
