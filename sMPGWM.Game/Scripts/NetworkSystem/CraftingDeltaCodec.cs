using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class CraftingDeltaCodec
{
    internal const int BaseRevision = 0, BaseCollectionRevision = 1, Station = 2, Token = 3,
        Revision = 4, CollectionRevision = 5, Capacity = 6, Active = 7, Remaining = 8,
        Pending = 9, Total = 10, Tick = 11, SlotIndices = 12, SlotValues = 13,
        QueuePrefix = 14, QueueSuffix = 15, QueueRows = 16, Count = 17;

    internal static CraftingView Capture(CraftingQueueState state, long token, long tick)
    {
        var recipes = GameplayDefinitions.Current.CraftingRecipes;
        var entries = new CraftingQueueEntry[state.Batches.Count];
        for (var index = 0; index < entries.Length; index++)
        {
            var batch = state.Batches[index];
            entries[index] = new(recipes.GetIndexById(batch.Recipe.Id),
                recipes.GetIndexById(batch.RequestedRecipeId), batch.Remaining);
        }
        return new(state.StationId, token, state.Revision, state.Collection.InventorySnapshot,
            entries.Length == 0 ? -1 : entries[0].RecipeIndex, state.ActiveRemainingTicks(tick),
            state.PendingExecutions, state.TotalExecutions, tick, entries);
    }

    internal static Array Encode(CraftingView previous, CraftingView next)
    {
        using var indices = new Array();
        var changed = new List<ItemEntity?>();
        var oldSlots = previous.InventorySnapshot.Slots;
        var slots = next.InventorySnapshot.Slots;
        for (var index = 0; index < slots.Count; index++)
        {
            if (index < oldSlots.Count && ReferenceEquals(oldSlots[index], slots[index])) continue;
            indices.Add(index);
            changed.Add(slots[index]);
        }
        using var values = ItemSnapshotCodec.EncodeSlots(changed);
        foreach (var value in values)
        {
            using var item = value.AsGodotArray();
            if (item.Count != 0) item[1] = GameplayDefinitions.Current.Items.GetIndexById(item[1].AsString());
        }
        var before = previous.Queue;
        var after = next.Queue;
        var prefix = 0;
        while (prefix < before.Length && prefix < after.Length && before[prefix] == after[prefix]) prefix++;
        var suffix = 0;
        while (suffix < before.Length - prefix && suffix < after.Length - prefix &&
               before[before.Length - suffix - 1] == after[after.Length - suffix - 1]) suffix++;
        using var rows = new Array();
        for (var index = prefix; index < after.Length - suffix; index++)
        {
            var entry = after[index];
            using var row = new Array { entry.RecipeIndex, entry.RequestedRecipeIndex, entry.Remaining };
            rows.Add(row);
        }
        return new Array { previous.Revision, previous.InventorySnapshot.Revision, next.Station, next.Token,
            next.Revision, next.InventorySnapshot.Revision, slots.Count, next.ActiveRecipeIndex,
            next.RemainingTicks, next.PendingExecutions, next.TotalExecutions, next.Tick,
            indices, values, prefix, suffix, rows };
    }

    internal static bool MatchesBaseline(Array row, CraftingView previous) => row.Count == Count &&
        row[BaseRevision].VariantType == Variant.Type.Int && row[BaseRevision].AsInt64() == previous.Revision &&
        row[BaseCollectionRevision].VariantType == Variant.Type.Int &&
        row[BaseCollectionRevision].AsInt64() == previous.InventorySnapshot.Revision;

    internal static bool TryDecode(Array row, CraftingView previous, out CraftingView? view, out HashSet<long> identities)
    {
        view = null;
        identities = new HashSet<long>();
        if (!MatchesBaseline(row, previous)) return false;
        for (var field = 0; field < Count; field++)
        {
            if (row[field].VariantType != (field is SlotIndices or SlotValues or QueueRows ? Variant.Type.Array : Variant.Type.Int)) return false;
            if (field is not (SlotIndices or SlotValues or QueueRows) &&
                (row[field].AsInt64() < (field == Active ? -1 : 0) || row[field].AsInt64() == long.MaxValue)) return false;
        }
        var recipes = GameplayDefinitions.Current.CraftingRecipes.All;
        var active = row[Active].AsInt64();
        var total = row[Total].AsInt64();
        var pending = row[Pending].AsInt64();
        var capacity = row[Capacity].AsInt64();
        if (row[Station].AsInt64() != previous.Station || row[Token].AsInt64() != previous.Token ||
            capacity < InventoryController.InitialCapacity || capacity > ItemContainer.MaxCapacity ||
            active >= recipes.Count || total > CraftingService.MaxQueuedExecutions ||
            total != pending + (active < 0 ? 0 : 1) || active < 0 && (pending != 0 || row[Remaining].AsInt64() != 0)) return false;

        using var indices = row[SlotIndices].AsGodotArray();
        using var values = row[SlotValues].AsGodotArray();
        if (indices.Count > capacity || indices.Count != values.Count ||
            !CraftingStateCodec.TryDecodeSlots(values, identities, out var changes)) return false;
        identities.Clear();
        var inventory = previous.InventorySnapshot;
        if (indices.Count != 0 || capacity != inventory.Capacity || row[CollectionRevision].AsInt64() != inventory.Revision)
        {
            var slots = new ItemEntity?[(int)capacity];
            for (var index = 0; index < Math.Min(slots.Length, inventory.Capacity); index++) slots[index] = inventory.Slots[index];
            var last = -1;
            for (var index = 0; index < indices.Count; index++)
            {
                if (indices[index].VariantType != Variant.Type.Int) return false;
                var address = indices[index].AsInt64();
                if (address <= last || address >= capacity) return false;
                last = (int)address;
                slots[last] = changes[index];
            }
            inventory = new InventorySnapshot(row[CollectionRevision].AsInt64(), slots);
        }
        foreach (var item in inventory.Slots)
            if (item != null && !identities.Add((long)item.Id.Value)) return false;

        var prefix = row[QueuePrefix].AsInt64();
        var suffix = row[QueueSuffix].AsInt64();
        using var rows = row[QueueRows].AsGodotArray();
        if (prefix > previous.Queue.Length || suffix > previous.Queue.Length - prefix ||
            rows.Count > CraftingService.MaxQueuedExecutions || prefix + suffix + rows.Count > CraftingService.MaxQueuedExecutions) return false;
        var queue = previous.Queue;
        if (prefix + suffix != queue.Length || rows.Count != 0)
        {
            queue = new CraftingQueueEntry[(int)(prefix + suffix + rows.Count)];
            System.Array.Copy(previous.Queue, queue, (int)prefix);
            System.Array.Copy(previous.Queue, previous.Queue.Length - (int)suffix, queue, queue.Length - (int)suffix, (int)suffix);
            for (var index = 0; index < rows.Count; index++)
            {
                if (rows[index].VariantType != Variant.Type.Array) return false;
                using var entry = rows[index].AsGodotArray();
                if (entry.Count != 3 || entry[0].VariantType != Variant.Type.Int ||
                    entry[1].VariantType != Variant.Type.Int || entry[2].VariantType != Variant.Type.Int) return false;
                var recipe = entry[0].AsInt64();
                var requested = entry[1].AsInt64();
                var remaining = entry[2].AsInt64();
                if (recipe < 0 || recipe >= recipes.Count || requested < 0 || requested >= recipes.Count ||
                    remaining is <= 0 or > CraftingService.MaxQueuedExecutions) return false;
                queue[(int)prefix + index] = new((int)recipe, (int)requested, (int)remaining);
            }
        }
        long executions = 0;
        foreach (var entry in queue) executions += entry.Remaining;
        if (executions != total || (queue.Length == 0) != (active < 0) || queue.Length > 0 && queue[0].RecipeIndex != active) return false;
        var next = new CraftingView(previous.Station, previous.Token, row[Revision].AsInt64(), inventory, (int)active,
            row[Remaining].AsInt64(), pending, total, row[Tick].AsInt64(), queue);
        if (!CraftingStateCodec.IsConsistent(previous, next)) return false;
        view = next;
        return true;
    }
}
