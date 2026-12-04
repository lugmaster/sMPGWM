using System;

namespace sMPGWM.Scripts.ItemSystem;

public sealed partial class ItemStore
{
    internal bool TryPrepareResourceChange(ItemContainer container, ResourceItemDefinition definition,
        long quantity, bool addition, out PreparedResourceChange? prepared)
    {
        prepared = null;
        if (Publishing || !Owns(container) || container.Disposed || quantity <= 0 ||
            container.Revision == long.MaxValue || container.PrepareChange != null || container.PrepareTransfer != null)
            return false;
        var remaining = quantity;
        var empty = 0;
        foreach (var item in container.Entities)
        {
            if (item == null) { empty++; continue; }
            if (item.DefinitionId == definition.Id)
                remaining -= Math.Min(remaining, addition ? definition.StackLimit - item.Count : item.Count);
        }
        if (!addition && remaining > 0) return false;
        var capacity = container.Capacity;
        if (addition)
        {
            var stacks = remaining / definition.StackLimit + (remaining % definition.StackLimit == 0 ? 0 : 1);
            var extra = Math.Max(0, stacks - empty);
            if (extra > 0)
            {
                if (container.GrowthChunk == 0 || extra > ItemContainer.MaxCapacity - capacity) return false;
                var chunks = (extra - 1) / container.GrowthChunk + 1;
                capacity = (int)Math.Min(ItemContainer.MaxCapacity, capacity + chunks * container.GrowthChunk);
            }
        }
        var slots = new ItemEntity?[capacity];
        Array.Copy(container.Entities, slots, container.Capacity);
        remaining = quantity;
        for (var index = 0; index < slots.Length && remaining > 0; index++)
        {
            if (slots[index] is not { } item || item.DefinitionId != definition.Id) continue;
            var changed = (int)Math.Min(remaining, addition ? definition.StackLimit - item.Count : item.Count);
            if (changed == 0) continue;
            var count = addition ? item.Count + changed : item.Count - changed;
            slots[index] = count == 0 ? null : new ItemEntity(item.Id, definition, count);
            remaining -= changed;
        }
        if (addition)
            for (var index = 0; index < slots.Length && remaining > 0; index++)
            {
                if (slots[index] != null) continue;
                var count = (int)Math.Min(remaining, definition.StackLimit);
                slots[index] = new ItemEntity(ItemEntityId.Create(), definition, count);
                remaining -= count;
            }
        if (remaining != 0 || !Valid(container, slots)) return false;
        var next = container.Prepare(slots);
        // Keep enough capacity for both the new indexes and restoration of the old indexes.
        _items.EnsureCapacity(checked(_items.Count + slots.Length));
        _locations.EnsureCapacity(checked(_locations.Count + slots.Length));
        prepared = new PreparedResourceChange(this, container, container.CapturePreparedState(), next);
        return true;
    }

    internal bool TryEnterAggregateMutation()
    {
        if (Publishing) return false;
        Publishing = true;
        return true;
    }

    internal void ExitAggregateMutation() => Publishing = false;

    internal sealed class PreparedResourceChange(ItemStore store, ItemContainer container,
        ItemContainer.PreparedState before, ItemContainer.PreparedState after)
    {
        internal void Install() => Replace(after);
        internal void Rollback() => Replace(before);

        private void Replace(ItemContainer.PreparedState state)
        {
            foreach (var item in container.Entities)
                if (item != null) { store._items.Remove(item.Id); store._locations.Remove(item.Id); }
            state.Install();
            for (var index = 0; index < container.Entities.Length; index++)
            {
                if (container.Entities[index] is not { } item) continue;
                store._items[item.Id] = item;
                store._locations[item.Id] = new ItemLocation(container.Id, index);
            }
        }

        internal void Publish() => container.Publish();
    }
}
