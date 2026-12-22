using System;
using System.Collections.Generic;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.ItemSystem;

public sealed partial class ItemStore
{
    private PreparedItemChange? _craftingCompletion;
    private PreparedItemChange.ContainerChange[]? _craftingCompletionContainers;

    internal void PrepareCraftingTransactions()
    {
        if (_craftingCompletion != null) return;
        _craftingCompletionContainers = new[]
        {
            new PreparedItemChange.ContainerChange(ItemContainer.MaxCapacity),
            new PreparedItemChange.ContainerChange(ItemContainer.MaxCapacity)
        };
        _craftingCompletion = new PreparedItemChange(this, _craftingCompletionContainers);
    }

    internal void ReleaseCraftingTransaction()
    {
        foreach (ref var change in _craftingCompletionContainers.AsSpan()) change.Clear();
    }

    internal bool TryPrepareCraftingPickupAll(ItemContainer source, ItemContainer cargo, out PreparedItemChange? prepared)
    {
        prepared = null;
        if (!CanPrepareItems(source) || !CanPrepareItems(cargo) || ReferenceEquals(source, cargo)) return false;
        ref var sourceSlots = ref PrepareScratch(source);
        ref var cargoSlots = ref PrepareScratch(cargo);
        for (var index = 0; index < sourceSlots.Length; index++)
        {
            var item = sourceSlots[index];
            if (item == null) continue;
            if (PlaceItem(cargo, ref cargoSlots, item, item.Count) != item.Count) return false;
            sourceSlots[index] = null;
        }
        if (!Valid(source, sourceSlots) || !Valid(cargo, cargoSlots)) return false;
        prepared = PrepareItems(source, sourceSlots, cargo, cargoSlots);
        return true;
    }

    internal bool TryPrepareCraftingReservation(ItemContainer cargo, ItemContainer reserved,
        IReadOnlyList<CraftingComponentDefinition> components, int amount, ItemContainer collection,
        long outputSlots, out PreparedItemChange? prepared)
    {
        prepared = null;
        if (!CanPrepareItems(cargo) || !CanPrepareItems(reserved) || !CanPrepareItems(collection)) return false;
        ref var cargoSlots = ref PrepareScratch(cargo);
        ref var reservedSlots = ref PrepareScratch(reserved);
        ref var collectionSlots = ref PrepareScratch(collection);
        foreach (var component in components)
        {
            var required = checked(component.Quantity * amount);
            long collected = 0;
            foreach (var item in collectionSlots)
                if (item?.DefinitionId == component.ItemId) collected += Math.Min(required - collected, item.Count);
            if (!MoveCraftingComponents(collectionSlots, reserved, ref reservedSlots, component.ItemId, collected) ||
                !MoveCraftingComponents(cargoSlots, reserved, ref reservedSlots, component.ItemId, required - collected)) return false;
        }
        if (Occupied(collectionSlots) + Occupied(reservedSlots) + outputSlots > ItemContainer.MaxCapacity) return false;
        if (!Valid(cargo, cargoSlots) || !Valid(reserved, reservedSlots) || !Valid(collection, collectionSlots)) return false;
        prepared = PrepareItems(cargo, cargoSlots, reserved, reservedSlots, collection, collectionSlots);
        return true;
    }

    // The completion journal is valid until the next completion preparation on this store.
    internal bool TryPrepareCraftingCompletion(ItemContainer reserved, ItemContainer collection,
        CraftingRecipeDefinition recipe, long reservedOutput, out PreparedItemChange? prepared)
    {
        prepared = null;
        if (!CanPrepareItems(reserved) || !CanPrepareItems(collection)) return false;
        ref var reservedSlots = ref PrepareScratch(reserved);
        foreach (var component in recipe.RequiredComponents)
            if (!ConsumeCraftingComponents(reservedSlots, component.ItemId, component.Quantity)) return false;
        ref var collectionSlots = ref PrepareScratch(collection);
        var definition = GameplayDefinitions.Current.Items.GetById(recipe.Output.ItemId);
        if (reservedOutput < 0 || reservedOutput > recipe.Output.Quantity) return false;
        if (!PlaceCraftingOutput(reserved, ref reservedSlots, definition, reservedOutput) ||
            !PlaceCraftingOutput(collection, ref collectionSlots, definition, recipe.Output.Quantity - reservedOutput)) return false;
        for (var i = 0; i < recipe.AdditionalOutputs.Count; i++)
        {
            var output = recipe.AdditionalOutputs[i];
            var item = GameplayDefinitions.Current.Items.GetById(output.ItemId);
            if (!PlaceCraftingOutput(collection, ref collectionSlots, item, output.Quantity)) return false;
        }
        if (!Valid(reserved, reservedSlots) || !Valid(collection, collectionSlots)) return false;
        var changes = _craftingCompletionContainers!;
        changes[0].Capture(reserved, reservedSlots);
        changes[1].Capture(collection, collectionSlots);
        var capacity = checked(_items.Count + changes[0].AddedCount + changes[1].AddedCount);
        _items.EnsureCapacity(capacity);
        _locations.EnsureCapacity(capacity);
        prepared = _craftingCompletion;
        return true;
    }

    private bool PlaceCraftingOutput(ItemContainer container, ref ItemEntity?[] slots, ItemDefinition definition, long remaining)
    {
        if (definition.CanStack)
            for (var index = 0; index < slots.Length && remaining > 0; index++)
            {
                if (slots[index] is not { } target || target.DefinitionId != definition.Id) continue;
                var count = (int)Math.Min(remaining, definition.StackLimit - target.Count);
                if (count == 0 || !container.Accepts(index, definition, target.Count + count)) continue;
                slots[index] = ResizeItem(target, target.Count + count);
                remaining -= count;
            }
        var slot = 0;
        while (remaining > 0)
        {
            var count = (int)Math.Min(remaining, definition.StackLimit);
            while (slot < slots.Length && (slots[slot] != null || !container.Accepts(slot, definition, count))) slot++;
            if (slot == slots.Length && (!GrowItemSlots(container, ref slots, 1) || !container.Accepts(slot, definition, count)))
                return false;
            slots[slot++] = new ItemEntity(ItemEntityId.Create(), definition, count);
            remaining -= count;
        }
        return true;
    }

    internal bool TryPrepareCraftingCancellation(ItemContainer reserved, ItemContainer cargo, ItemContainer collection,
        IReadOnlyList<CraftingComponentDefinition> retainedComponents, out PreparedItemChange? prepared)
    {
        prepared = null;
        if (!CanPrepareItems(reserved) || !CanPrepareItems(cargo) || !CanPrepareItems(collection)) return false;
        ref var refunds = ref PrepareScratch(reserved);
        ref var retained = ref PrepareScratch(reserved, clear: true);
        foreach (var component in retainedComponents)
            if (!MoveCraftingComponents(refunds, reserved, ref retained, component.ItemId, component.Quantity)) return false;
        ref var cargoSlots = ref PrepareScratch(cargo);
        ref var collectionSlots = ref PrepareScratch(collection);
        foreach (var item in refunds)
        {
            if (item == null) continue;
            var returned = PlaceItem(cargo, ref cargoSlots, item, item.Count);
            var remaining = item.Count - returned;
            if (remaining == 0) continue;
            var rest = ResizeItem(item, remaining);
            if (PlaceItem(collection, ref collectionSlots, rest, remaining) != remaining) return false;
        }
        if (!Valid(reserved, retained) || !Valid(cargo, cargoSlots) || !Valid(collection, collectionSlots)) return false;
        prepared = PrepareItems(reserved, retained, cargo, cargoSlots, collection, collectionSlots);
        return true;
    }

    private static bool MoveCraftingComponents(ItemEntity?[] source, ItemContainer destination,
        ref ItemEntity?[] target, string definitionId, long quantity)
    {
        for (var index = 0; index < source.Length && quantity > 0; index++)
        {
            if (source[index] is not { } item || item.DefinitionId != definitionId) continue;
            var count = (int)Math.Min(quantity, item.Count);
            var moved = count == item.Count ? item : new ItemEntity(ItemEntityId.Create(), item.ItemDefinition, count);
            if (PlaceItem(destination, ref target, moved, count) != count) return false;
            source[index] = count == item.Count ? null : ResizeItem(item, item.Count - count);
            quantity -= count;
        }
        return quantity == 0;
    }

    private static bool ConsumeCraftingComponents(ItemEntity?[] source, string definitionId, long quantity)
    {
        for (var index = 0; index < source.Length && quantity > 0; index++)
        {
            if (source[index] is not { } item || item.DefinitionId != definitionId) continue;
            var count = (int)Math.Min(quantity, item.Count);
            source[index] = count == item.Count ? null : ResizeItem(item, item.Count - count);
            quantity -= count;
        }
        return quantity == 0;
    }

    private static int Occupied(ItemEntity?[] slots)
    {
        var count = 0;
        foreach (var item in slots) if (item != null) count++;
        return count;
    }
}
