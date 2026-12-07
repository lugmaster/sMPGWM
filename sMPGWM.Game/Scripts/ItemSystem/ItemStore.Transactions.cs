using System;

namespace sMPGWM.Scripts.ItemSystem;

public sealed partial class ItemStore
{
    internal bool TryPrepareItemTransfer(ItemContainer source, ItemContainer destination, ItemEntityId sourceId,
        int quantity, int destinationSlot, out PreparedItemChange? prepared)
    {
        prepared = null;
        if (!CanPrepareItems(source) || !CanPrepareItems(destination) || ReferenceEquals(source, destination) || quantity <= 0 ||
            destinationSlot < -1 || destinationSlot >= destination.Capacity ||
            !_locations.TryGetValue(sourceId, out var location) || location.ContainerId != source.Id) return false;
        var item = source.Entities[location.SlotIndex]!;
        if (quantity > item.Count) return false;
        ref var sourceSlots = ref PrepareScratch(source);
        ref var destinationSlots = ref PrepareScratch(destination);
        var movedItem = quantity == item.Count ? item : new ItemEntity(ItemEntityId.Create(), item.ItemDefinition, quantity);
        if (destinationSlot >= 0)
        {
            var target = destinationSlots[destinationSlot];
            if (target != null && (target.DefinitionId != item.DefinitionId || !item.ItemDefinition.CanStack ||
                                  quantity > item.ItemDefinition.StackLimit - target.Count)) return false;
            var count = (target?.Count ?? 0) + quantity;
            if (!destination.Accepts(destinationSlot, item.ItemDefinition, count)) return false;
            destinationSlots[destinationSlot] = target == null ? movedItem : ResizeItem(target, count);
        }
        else if (PlaceItem(destination, ref destinationSlots, movedItem, quantity) != quantity) return false;
        sourceSlots[location.SlotIndex] = quantity == item.Count ? null : ResizeItem(item, item.Count - quantity);
        if (!Valid(source, sourceSlots) || !Valid(destination, destinationSlots)) return false;
        prepared = PrepareItems(source, sourceSlots, destination, destinationSlots);
        return true;
    }

    private static int PlaceItem(ItemContainer destination, ref ItemEntity?[] slots, ItemEntity item, int quantity)
    {
        var remaining = quantity;
        if (item.ItemDefinition.CanStack)
            for (var index = 0; index < slots.Length && remaining > 0; index++)
            {
                if (slots[index] is not { } target || target.DefinitionId != item.DefinitionId) continue;
                var count = Math.Min(remaining, item.ItemDefinition.StackLimit - target.Count);
                if (count == 0 || !destination.Accepts(index, item.ItemDefinition, target.Count + count)) continue;
                slots[index] = ResizeItem(target, target.Count + count);
                remaining -= count;
            }
        for (var index = 0; index < slots.Length && remaining > 0; index++)
        {
            if (slots[index] != null || !destination.Accepts(index, item.ItemDefinition, remaining)) continue;
            slots[index] = ResizeItem(item, remaining);
            remaining = 0;
        }
        if (remaining > 0 && destination.GrowthChunk > 0 && slots.Length < ItemContainer.MaxCapacity)
        {
            var index = slots.Length;
            if (GrowItemSlots(destination, ref slots, 1) && destination.Accepts(index, item.ItemDefinition, remaining))
            {
                slots[index] = ResizeItem(item, remaining);
                remaining = 0;
            }
        }
        return quantity - remaining;
    }

    private static ItemEntity ResizeItem(ItemEntity item, int count) => count == item.Count ? item :
        new ItemEntity(item.Id, item.ItemDefinition, count)
        { WeaponRuntimeState = item.WeaponRuntimeState, ToolRuntimeState = item.ToolRuntimeState };

    private bool CanPrepareItems(ItemContainer container) => !Publishing && Owns(container) && !container.Disposed &&
        container.Revision < long.MaxValue - 1 && container.PrepareChange == null && container.PrepareTransfer == null;

    private static bool GrowItemSlots(ItemContainer container, ref ItemEntity?[] slots, long extra)
    {
        if (container.GrowthChunk == 0 || extra > ItemContainer.MaxCapacity - slots.Length) return false;
        var chunks = (extra - 1) / container.GrowthChunk + 1;
        Array.Resize(ref slots, (int)Math.Min(ItemContainer.MaxCapacity, slots.Length + chunks * container.GrowthChunk));
        return true;
    }

    private static ref ItemEntity?[] PrepareScratch(ItemContainer container, bool clear = false)
    {
        if (clear)
        {
            if (container.SecondaryPreparationBuffer.Length != container.Capacity)
                container.SecondaryPreparationBuffer = new ItemEntity?[container.Capacity];
            Array.Clear(container.SecondaryPreparationBuffer);
            return ref container.SecondaryPreparationBuffer;
        }
        if (container.PreparationBuffer.Length != container.Capacity)
            container.PreparationBuffer = new ItemEntity?[container.Capacity];
        Array.Copy(container.Entities, container.PreparationBuffer, container.Capacity);
        return ref container.PreparationBuffer;
    }

    private PreparedItemChange PrepareItems(ItemContainer first, ItemEntity?[] firstSlots,
        ItemContainer? second = null, ItemEntity?[]? secondSlots = null,
        ItemContainer? third = null, ItemEntity?[]? thirdSlots = null)
    {
        var changes = new PreparedItemChange.ContainerChange[third != null ? 3 : second != null ? 2 : 1];
        changes[0] = new(first, firstSlots);
        if (second != null) changes[1] = new(second, secondSlots!);
        if (third != null) changes[2] = new(third, thirdSlots!);
        var capacity = _items.Count;
        foreach (var change in changes) capacity = checked(capacity + change.AddedCount);
        _items.EnsureCapacity(capacity);
        _locations.EnsureCapacity(capacity);
        return new PreparedItemChange(this, changes);
    }

    internal bool TryEnterAggregateMutation()
    {
        if (Publishing) return false;
        Publishing = true;
        return true;
    }

    internal void ExitAggregateMutation() => Publishing = false;

    internal sealed class PreparedItemChange(ItemStore store, PreparedItemChange.ContainerChange[] containers)
    {
        internal void Install() => Replace(false);
        internal void Rollback() => Replace(true);

        private void Replace(bool rollback)
        {
            foreach (var container in containers)
                foreach (var change in container.Changes.AsSpan(0, container.ChangeCount))
                {
                    var item = rollback ? change.After : change.Before;
                    if (item != null) { store._items.Remove(item.Id); store._locations.Remove(item.Id); }
                }
            foreach (var container in containers)
            {
                var state = rollback ? container.Before : container.After;
                state.Install();
                foreach (var change in container.Changes.AsSpan(0, container.ChangeCount))
                {
                    var item = rollback ? change.Before : change.After;
                    if (change.Slot < state.Container.Capacity) state.Container.Entities[change.Slot] = item;
                    if (item == null) continue;
                    store._items[item.Id] = item;
                    store._locations[item.Id] = new ItemLocation(state.Container.Id, change.Slot);
                }
            }
        }

        internal struct ContainerChange
        {
            internal ItemContainer.PreparedState Before, After;
            internal SlotChange[] Changes;
            internal int AddedCount, ChangeCount;

            internal ContainerChange(int capacity) => Changes = new SlotChange[capacity];

            internal ContainerChange(ItemContainer container, ItemEntity?[] slots)
            {
                var previous = container.Entities;
                var count = 0;
                for (var index = 0; index < slots.Length; index++)
                {
                    var before = index < previous.Length ? previous[index] : null;
                    if (!ReferenceEquals(before, slots[index])) count++;
                }
                Changes = new SlotChange[count];
                Capture(container, slots);
            }

            internal void Capture(ItemContainer container, ItemEntity?[] slots)
            {
                Clear();
                Before = container.CapturePreparedState();
                var previous = container.Entities;
                AddedCount = 0;
                ChangeCount = 0;
                for (var index = 0; index < slots.Length; index++)
                {
                    var before = index < previous.Length ? previous[index] : null;
                    if (ReferenceEquals(before, slots[index])) continue;
                    Changes[ChangeCount++] = new(index, before, slots[index]);
                    if (before == null && slots[index] != null) AddedCount++;
                }
                // Public slot views and inventory snapshots retain their own immutable arrays.
                var installed = previous;
                if (slots.Length != previous.Length)
                {
                    installed = new ItemEntity?[slots.Length];
                    Array.Copy(previous, installed, Math.Min(previous.Length, installed.Length));
                }
                After = new ItemContainer.PreparedState(container, installed, null, checked(container.Revision + 1));
            }

            internal void Clear()
            {
                Array.Clear(Changes, 0, ChangeCount);
                ChangeCount = 0;
                Before = default;
                After = default;
            }
        }

        internal readonly record struct SlotChange(int Slot, ItemEntity? Before, ItemEntity? After);
    }
}
