using sMPGWM.Scripts.GameplayDataSystem;
using System;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using ItemLocation = sMPGWM.Scripts.ItemSystem.ItemLocation;

namespace sMPGWM.Tests.Support;

/// <summary>Arranges smoke fixtures through gameplay commands, including separate partial stacks.</summary>
internal static class ItemFixture
{
    internal static ItemEntity Place(ItemStore store, ItemContainer destination, int slot, string definitionId, int count = 1)
    {
        if (destination.Slots[slot] is not null) throw new InvalidOperationException("Fixture slot must be empty.");
        if (count <= 0 || count > GameplayDefinitions.Current.Items.GetById(definitionId).StackLimit)
            throw new ArgumentOutOfRangeException(nameof(count));
        var staging = store.CreateContainer(1);
        try
        {
            var creation = store.CreateItems(staging, definitionId, count);
            if (creation != InventoryResult.Success) throw new InvalidOperationException($"Fixture creation failed: {creation}.");
            var id = staging.Slots[0]!.Value;
            var transfer = store.TransferItem(id, store.GetLocation(id), new ItemLocation(destination.Id, slot),
                staging.Revision, destination.Revision);
            if (transfer != TransferResult.Success) throw new InvalidOperationException($"Fixture placement failed: {transfer}.");
            return store.GetItem(id);
        }
        finally { store.DestroyContainer(staging); }
    }

    internal static void MoveAway(ItemStore store, ItemContainer source, params int[] slots)
    {
        var storage = store.CreateContainer(slots.Length);
        for (var index = 0; index < slots.Length; index++)
        {
            if (source.Slots[slots[index]] is not { } id) continue;
            var transfer = store.TransferItem(id, store.GetLocation(id), new ItemLocation(storage.Id, index),
                source.Revision, storage.Revision);
            if (transfer != TransferResult.Success) throw new InvalidOperationException($"Fixture removal failed: {transfer}.");
        }
    }
}
