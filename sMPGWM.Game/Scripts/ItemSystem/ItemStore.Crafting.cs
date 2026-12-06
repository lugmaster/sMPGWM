using System;
using System.Collections.Generic;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.ItemSystem;

public sealed partial class ItemStore
{
    internal bool TryPrepareCraftingReservation(ItemContainer cargo, ItemContainer reserved,
        IReadOnlyList<CraftingComponentDefinition> components, int amount, ItemContainer collection,
        long outputSlots, out PreparedResourceChange? prepared)
    {
        prepared = null;
        if (!CanPrepareResources(cargo) || !CanPrepareResources(reserved) || !CanPrepareResources(collection)) return false;
        var cargoSlots = (ItemEntity?[])cargo.Entities.Clone();
        var reservedSlots = (ItemEntity?[])reserved.Entities.Clone();
        foreach (var component in components)
            if (!MoveCraftingComponents(cargoSlots, reserved, ref reservedSlots, component.ItemId,
                    checked(component.Quantity * amount))) return false;
        if (Occupied(collection.Entities) + Occupied(reservedSlots) + outputSlots > ItemContainer.MaxCapacity) return false;
        if (!Valid(cargo, cargoSlots) || !Valid(reserved, reservedSlots)) return false;
        prepared = PrepareResources([cargo, reserved], [cargoSlots, reservedSlots]);
        return true;
    }

    internal bool TryPrepareCraftingCompletion(ItemContainer reserved, ItemContainer collection,
        CraftingRecipeDefinition recipe, out PreparedResourceChange? prepared)
    {
        prepared = null;
        if (!CanPrepareResources(reserved) || !CanPrepareResources(collection)) return false;
        var reservedSlots = (ItemEntity?[])reserved.Entities.Clone();
        foreach (var component in recipe.RequiredComponents)
            if (!ConsumeCraftingComponents(reservedSlots, component.ItemId, component.Quantity)) return false;
        var collectionSlots = (ItemEntity?[])collection.Entities.Clone();
        var definition = GameplayDefinitions.Current.Items.GetById(recipe.Output.ItemId);
        var remaining = recipe.Output.Quantity;
        while (remaining > 0)
        {
            var count = (int)Math.Min(remaining, definition.StackLimit);
            var item = new ItemEntity(ItemEntityId.Create(), definition, count);
            if (PlaceCraftingItem(collection, ref collectionSlots, item, count) != count) return false;
            remaining -= count;
        }
        if (!Valid(reserved, reservedSlots) || !Valid(collection, collectionSlots)) return false;
        prepared = PrepareResources([reserved, collection], [reservedSlots, collectionSlots]);
        return true;
    }

    internal bool TryPrepareCraftingCancellation(ItemContainer reserved, ItemContainer cargo, ItemContainer collection,
        CraftingRecipeDefinition active, out PreparedResourceChange? prepared)
    {
        prepared = null;
        if (!CanPrepareResources(reserved) || !CanPrepareResources(cargo) || !CanPrepareResources(collection)) return false;
        var refunds = (ItemEntity?[])reserved.Entities.Clone();
        var retained = new ItemEntity?[reserved.Capacity];
        foreach (var component in active.RequiredComponents)
            if (!MoveCraftingComponents(refunds, reserved, ref retained, component.ItemId, component.Quantity)) return false;
        var cargoSlots = (ItemEntity?[])cargo.Entities.Clone();
        var collectionSlots = (ItemEntity?[])collection.Entities.Clone();
        foreach (var item in refunds)
        {
            if (item == null) continue;
            var returned = PlaceCraftingItem(cargo, ref cargoSlots, item, item.Count);
            var remaining = item.Count - returned;
            if (remaining == 0) continue;
            var rest = ResizeCraftingItem(item, remaining);
            if (PlaceCraftingItem(collection, ref collectionSlots, rest, remaining) != remaining) return false;
        }
        if (!Valid(reserved, retained) || !Valid(cargo, cargoSlots) || !Valid(collection, collectionSlots)) return false;
        prepared = PrepareResources([reserved, cargo, collection], [retained, cargoSlots, collectionSlots]);
        return true;
    }

    internal bool TryPrepareCraftingPickup(ItemContainer collection, ItemContainer cargo, ItemEntityId sourceId,
        int quantity, int destinationSlot, out PreparedResourceChange? prepared)
    {
        prepared = null;
        if (!CanPrepareResources(collection) || !CanPrepareResources(cargo) || quantity <= 0 ||
            destinationSlot < -1 || destinationSlot >= cargo.Capacity ||
            !_locations.TryGetValue(sourceId, out var source) || source.ContainerId != collection.Id) return false;
        var item = collection.Entities[source.SlotIndex]!;
        if (quantity > item.Count) return false;
        var sourceSlots = (ItemEntity?[])collection.Entities.Clone();
        var cargoSlots = (ItemEntity?[])cargo.Entities.Clone();
        var movedItem = quantity == item.Count ? item : new ItemEntity(ItemEntityId.Create(), item.ItemDefinition, quantity);
        if (destinationSlot >= 0)
        {
            var target = cargoSlots[destinationSlot];
            if (target != null && (target.DefinitionId != item.DefinitionId || !item.ItemDefinition.CanStack ||
                                  quantity > item.ItemDefinition.StackLimit - target.Count)) return false;
            var count = (target?.Count ?? 0) + quantity;
            if (!cargo.Accepts(destinationSlot, item.ItemDefinition, count)) return false;
            cargoSlots[destinationSlot] = target == null ? movedItem : ResizeCraftingItem(target, count);
        }
        else if (PlaceCraftingItem(cargo, ref cargoSlots, movedItem, quantity) != quantity) return false;
        sourceSlots[source.SlotIndex] = quantity == item.Count ? null : ResizeCraftingItem(item, item.Count - quantity);
        if (!Valid(collection, sourceSlots) || !Valid(cargo, cargoSlots)) return false;
        prepared = PrepareResources([collection, cargo], [sourceSlots, cargoSlots]);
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
            if (PlaceCraftingItem(destination, ref target, moved, count) != count) return false;
            source[index] = count == item.Count ? null : ResizeCraftingItem(item, item.Count - count);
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
            source[index] = count == item.Count ? null : ResizeCraftingItem(item, item.Count - count);
            quantity -= count;
        }
        return quantity == 0;
    }

    private static int PlaceCraftingItem(ItemContainer destination, ref ItemEntity?[] slots, ItemEntity item, int quantity)
    {
        var remaining = quantity;
        if (item.ItemDefinition.CanStack)
            for (var index = 0; index < slots.Length && remaining > 0; index++)
            {
                if (slots[index] is not { } target || target.DefinitionId != item.DefinitionId) continue;
                var count = Math.Min(remaining, item.ItemDefinition.StackLimit - target.Count);
                if (count == 0 || !destination.Accepts(index, item.ItemDefinition, target.Count + count)) continue;
                slots[index] = ResizeCraftingItem(target, target.Count + count);
                remaining -= count;
            }
        for (var index = 0; index < slots.Length && remaining > 0; index++)
        {
            if (slots[index] != null || !destination.Accepts(index, item.ItemDefinition, remaining)) continue;
            slots[index] = ResizeCraftingItem(item, remaining);
            remaining = 0;
        }
        if (remaining > 0 && destination.GrowthChunk > 0 && slots.Length < ItemContainer.MaxCapacity)
        {
            var index = slots.Length;
            if (GrowResourceSlots(destination, ref slots, 1) && destination.Accepts(index, item.ItemDefinition, remaining))
            {
                slots[index] = ResizeCraftingItem(item, remaining);
                remaining = 0;
            }
        }
        return quantity - remaining;
    }

    private static ItemEntity ResizeCraftingItem(ItemEntity item, int count) => count == item.Count ? item :
        new ItemEntity(item.Id, item.ItemDefinition, count)
        { WeaponRuntimeState = item.WeaponRuntimeState, ToolRuntimeState = item.ToolRuntimeState };

    private static int Occupied(ItemEntity?[] slots)
    {
        var count = 0;
        foreach (var item in slots) if (item != null) count++;
        return count;
    }
}
