using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.ItemSystem;

public sealed partial class ItemStore
{
    internal bool TryPrepareResourceTransfer(ItemContainer source, ItemContainer destination, ItemEntityId sourceId,
        int quantity, int destinationSlot, out PreparedResourceChange? prepared)
    {
        prepared = null;
        if (!CanPrepareResources(source) || !CanPrepareResources(destination) || ReferenceEquals(source, destination) ||
            quantity <= 0 || !_locations.TryGetValue(sourceId, out var location) || location.ContainerId != source.Id ||
            source.Entities[location.SlotIndex] is not { ItemDefinition: ResourceItemDefinition } item || quantity > item.Count ||
            destinationSlot < -1 || destinationSlot >= destination.Capacity) return false;
        var sourceSlots = (ItemEntity?[])source.Entities.Clone();
        var destinationSlots = (ItemEntity?[])destination.Entities.Clone();
        var remaining = quantity;
        if (destinationSlot >= 0)
        {
            var target = destinationSlots[destinationSlot];
            if (target != null && (target.DefinitionId != item.DefinitionId || quantity > item.ItemDefinition.StackLimit - target.Count)) return false;
            destinationSlots[destinationSlot] = target == null
                ? quantity == item.Count ? item : new ItemEntity(ItemEntityId.Create(), item.ItemDefinition, quantity)
                : new ItemEntity(target.Id, target.ItemDefinition, target.Count + quantity);
            remaining = 0;
        }
        else
        {
            for (var index = 0; index < destinationSlots.Length && remaining > 0; index++)
            {
                if (destinationSlots[index] is not { } target || target.DefinitionId != item.DefinitionId) continue;
                var moved = Math.Min(remaining, item.ItemDefinition.StackLimit - target.Count);
                if (moved == 0) continue;
                destinationSlots[index] = new ItemEntity(target.Id, target.ItemDefinition, target.Count + moved);
                remaining -= moved;
            }
            if (remaining > 0)
            {
                var empty = Array.FindIndex(destinationSlots, entry => entry == null);
                if (empty < 0)
                {
                    empty = destinationSlots.Length;
                    if (!GrowResourceSlots(destination, ref destinationSlots, 1)) return false;
                }
                destinationSlots[empty] = quantity == item.Count
                    ? remaining == item.Count ? item : new ItemEntity(item.Id, item.ItemDefinition, remaining)
                    : new ItemEntity(ItemEntityId.Create(), item.ItemDefinition, remaining);
            }
        }
        sourceSlots[location.SlotIndex] = quantity == item.Count ? null : new ItemEntity(item.Id, item.ItemDefinition, item.Count - quantity);
        if (!Valid(source, sourceSlots) || !Valid(destination, destinationSlots)) return false;
        prepared = PrepareResources([source, destination], [sourceSlots, destinationSlots]);
        return true;
    }

    internal bool TryPrepareResourceRestock(ItemContainer container, IReadOnlyList<ResourceItemDefinition> definitions,
        long target, out PreparedResourceChange? prepared)
    {
        prepared = null;
        if (!CanPrepareResources(container) || target <= 0) return false;
        var slots = (ItemEntity?[])container.Entities.Clone();
        foreach (var definition in definitions)
        {
            long current = 0;
            foreach (var item in slots) if (item?.DefinitionId == definition.Id) current += item.Count;
            var remaining = Math.Max(0, target - current);
            for (var index = 0; index < slots.Length && remaining > 0; index++)
            {
                if (slots[index] is not { } item || item.DefinitionId != definition.Id) continue;
                var added = (int)Math.Min(remaining, definition.StackLimit - item.Count);
                if (added == 0) continue;
                slots[index] = new ItemEntity(item.Id, definition, item.Count + added);
                remaining -= added;
            }
            var stacks = remaining / definition.StackLimit + (remaining % definition.StackLimit == 0 ? 0 : 1);
            var empty = 0;
            foreach (var item in slots) if (item == null) empty++;
            if (stacks > empty && !GrowResourceSlots(container, ref slots, stacks - empty)) return false;
            for (var index = 0; index < slots.Length && remaining > 0; index++)
            {
                if (slots[index] != null) continue;
                var count = (int)Math.Min(remaining, definition.StackLimit);
                slots[index] = new ItemEntity(ItemEntityId.Create(), definition, count);
                remaining -= count;
            }
        }
        if (!Valid(container, slots)) return false;
        prepared = PrepareResources([container], [slots]);
        return true;
    }

    private bool CanPrepareResources(ItemContainer container) => !Publishing && Owns(container) && !container.Disposed &&
        container.Revision < long.MaxValue - 1 && container.PrepareChange == null && container.PrepareTransfer == null;

    private static bool GrowResourceSlots(ItemContainer container, ref ItemEntity?[] slots, long extra)
    {
        if (container.GrowthChunk == 0 || extra > ItemContainer.MaxCapacity - slots.Length) return false;
        var chunks = (extra - 1) / container.GrowthChunk + 1;
        Array.Resize(ref slots, (int)Math.Min(ItemContainer.MaxCapacity, slots.Length + chunks * container.GrowthChunk));
        return true;
    }

    private PreparedResourceChange PrepareResources(ItemContainer[] containers, ItemEntity?[][] slots)
    {
        var before = new ItemContainer.PreparedState[containers.Length];
        var after = new ItemContainer.PreparedState[containers.Length];
        var capacity = _items.Count;
        for (var index = 0; index < containers.Length; index++)
        {
            before[index] = containers[index].CapturePreparedState();
            after[index] = containers[index].Prepare(slots[index]);
            capacity = checked(capacity + slots[index].Length);
        }
        _items.EnsureCapacity(capacity);
        _locations.EnsureCapacity(capacity);
        return new PreparedResourceChange(this, containers, before, after);
    }

    internal bool TryEnterAggregateMutation()
    {
        if (Publishing) return false;
        Publishing = true;
        return true;
    }

    internal void ExitAggregateMutation() => Publishing = false;

    internal sealed class PreparedResourceChange(ItemStore store, ItemContainer[] containers,
        ItemContainer.PreparedState[] before, ItemContainer.PreparedState[] after)
    {
        internal void Install() => Replace(after);
        internal void Rollback() => Replace(before);

        private void Replace(ItemContainer.PreparedState[] states)
        {
            foreach (var container in containers)
                foreach (var item in container.Entities)
                    if (item != null) { store._items.Remove(item.Id); store._locations.Remove(item.Id); }
            foreach (var state in states)
            {
                state.Install();
                var container = state.Container;
                for (var index = 0; index < container.Entities.Length; index++)
                {
                    if (container.Entities[index] is not { } item) continue;
                    store._items[item.Id] = item;
                    store._locations[item.Id] = new ItemLocation(container.Id, index);
                }
            }
        }
    }
}
