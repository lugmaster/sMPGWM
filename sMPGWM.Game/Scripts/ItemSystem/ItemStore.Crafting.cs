using System;
using System.Collections.Generic;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.ItemSystem;

public sealed partial class ItemStore
{
    internal bool TryPrepareCraftingReservation(ItemContainer cargo, ItemContainer reserved,
        IReadOnlyList<CraftingComponentDefinition> components, int amount, ItemContainer collection,
        long outputSlots, out PreparedItemChange? prepared)
    {
        prepared = null;
        if (!CanPrepareItems(cargo) || !CanPrepareItems(reserved) || !CanPrepareItems(collection)) return false;
        ref var cargoSlots = ref PrepareScratch(cargo);
        ref var reservedSlots = ref PrepareScratch(reserved);
        foreach (var component in components)
            if (!MoveCraftingComponents(cargoSlots, reserved, ref reservedSlots, component.ItemId,
                    checked(component.Quantity * amount))) return false;
        if (Occupied(collection.Entities) + Occupied(reservedSlots) + outputSlots > ItemContainer.MaxCapacity) return false;
        if (!Valid(cargo, cargoSlots) || !Valid(reserved, reservedSlots)) return false;
        prepared = PrepareItems(cargo, cargoSlots, reserved, reservedSlots);
        return true;
    }

    internal bool TryPrepareCraftingCompletion(ItemContainer reserved, ItemContainer collection,
        CraftingRecipeDefinition recipe, out PreparedItemChange? prepared)
    {
        prepared = null;
        if (!CanPrepareItems(reserved) || !CanPrepareItems(collection)) return false;
        ref var reservedSlots = ref PrepareScratch(reserved);
        foreach (var component in recipe.RequiredComponents)
            if (!ConsumeCraftingComponents(reservedSlots, component.ItemId, component.Quantity)) return false;
        ref var collectionSlots = ref PrepareScratch(collection);
        var definition = GameplayDefinitions.Current.Items.GetById(recipe.Output.ItemId);
        var remaining = recipe.Output.Quantity;
        while (remaining > 0)
        {
            var count = (int)Math.Min(remaining, definition.StackLimit);
            var item = new ItemEntity(ItemEntityId.Create(), definition, count);
            if (PlaceItem(collection, ref collectionSlots, item, count) != count) return false;
            remaining -= count;
        }
        if (!Valid(reserved, reservedSlots) || !Valid(collection, collectionSlots)) return false;
        prepared = PrepareItems(reserved, reservedSlots, collection, collectionSlots);
        return true;
    }

    internal bool TryPrepareCraftingCancellation(ItemContainer reserved, ItemContainer cargo, ItemContainer collection,
        CraftingRecipeDefinition active, out PreparedItemChange? prepared)
    {
        prepared = null;
        if (!CanPrepareItems(reserved) || !CanPrepareItems(cargo) || !CanPrepareItems(collection)) return false;
        ref var refunds = ref PrepareScratch(reserved);
        ref var retained = ref PrepareScratch(reserved, clear: true);
        foreach (var component in active.RequiredComponents)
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
