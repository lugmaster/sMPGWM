using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.CraftingSystem;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class CraftingStateCodec
{
    internal const int Account = 0, Balance = 1, WalletRevision = 2, Items = 3, View = 4, OpenGeneration = 5, Outcome = 6, Count = 7;
    internal const int Station = 0, Token = 1, Revision = 2, CollectionRevision = 3, Slots = 4,
        ActiveRecipe = 5, RemainingTicks = 6, Pending = 7, Total = 8, Tick = 9, Queue = 10, ViewCount = 11;
    internal const int QueueRecipe = 0, QueueRequestedRecipe = 1, QueueRemaining = 2, QueueEntryCount = 3;
    internal static Array Encode(CraftingQueueState? queue, long token, long tick, CurrencyAccount account, Array items,
        long openGeneration = 0, CraftingCommandOutcome outcome = CraftingCommandOutcome.None)
    {
        using var view = queue == null ? new Array() : EncodeView(queue, token, tick);
        return new Array { account.RuntimeId, account.Balance, account.Revision, items, view, openGeneration, (int)outcome };
    }

    internal static Array EncodeView(CraftingQueueState queue, long token, long tick)
    {
        var inventory = queue.Collection.InventorySnapshot;
        using var slots = ItemSnapshotCodec.EncodeSlots(inventory.Slots);
        foreach (var value in slots)
        {
            using var item = value.AsGodotArray();
            if (item.Count != 0) item[1] = GameplayDefinitions.Current.Items.GetIndexById(item[1].AsString());
        }
        var recipeIndex = queue.ActiveRecipeId.Length == 0 ? -1 :
            GameplayDefinitions.Current.CraftingRecipes.GetIndexById(queue.ActiveRecipeId);
        using var batches = new Array();
        foreach (var batch in queue.Batches)
        {
            using var entry = new Array { GameplayDefinitions.Current.CraftingRecipes.GetIndexById(batch.Recipe.Id),
                GameplayDefinitions.Current.CraftingRecipes.GetIndexById(batch.RequestedRecipeId), batch.Remaining };
            batches.Add(entry);
        }
        return new Array { queue.StationId, token, queue.Revision, inventory.Revision, slots,
            recipeIndex, queue.ActiveRemainingTicks(tick), queue.PendingExecutions, queue.TotalExecutions, tick, batches };
    }

    internal static bool TryDecode(Array state, out CraftingView? view, out long account, out long balance, out long revision)
    {
        view = null;
        account = balance = revision = 0;
        if (state.Count != Count) return false;
        for (var index = 0; index < Count; index++)
            if (state[index].VariantType != (index is Items or View ? Variant.Type.Array : Variant.Type.Int)) return false;
        account = state[Account].AsInt64(); balance = state[Balance].AsInt64(); revision = state[WalletRevision].AsInt64();
        if (state[Outcome].AsInt64() is < 0 or > (long)CraftingCommandOutcome.Rejected ||
            account is <= 0 or long.MaxValue || balance < 0 || revision is < 0 or long.MaxValue ||
            state[OpenGeneration].AsInt64() is < 0 or long.MaxValue) return false;
        using var row = state[View].AsGodotArray();
        var identities = new HashSet<long>();
        if (row.Count != 0 && !TryDecodeView(row, identities, out view)) return false;
        using var items = state[Items].AsGodotArray();
        if (items.Count != 10) return false;
        for (var field = 7; field <= 8; field++)
        {
            if (items[field].VariantType != Variant.Type.Array) return false;
            using var slots = items[field].AsGodotArray();
            if (slots.Count > ItemContainer.MaxCapacity) return false;
            foreach (var value in slots)
            {
                if (value.VariantType != Variant.Type.Array) return false;
                using var item = value.AsGodotArray();
                if (item.Count == 0) continue;
                if (item.Count != 10 || item[0].VariantType != Variant.Type.Int || !identities.Add(item[0].AsInt64())) return false;
            }
        }
        return true;
    }

    private static bool TryDecodeView(Array row, HashSet<long> identities, out CraftingView? view)
    {
        view = null;
        if (row.Count != ViewCount) return false;
        for (var index = 0; index < ViewCount; index++)
        {
            if (row[index].VariantType != (index is Slots or Queue ? Variant.Type.Array : Variant.Type.Int)) return false;
            if (index is not (Slots or Queue) && (row[index].AsInt64() == long.MaxValue || row[index].AsInt64() < (index == ActiveRecipe ? -1 : 0))) return false;
        }
        var recipes = GameplayDefinitions.Current.CraftingRecipes.All;
        var active = row[ActiveRecipe].AsInt64();
        var pending = row[Pending].AsInt64();
        var total = row[Total].AsInt64();
        if (row[Station].AsInt64() == 0 || row[Token].AsInt64() == 0 || active >= recipes.Count ||
            total > CraftingService.MaxQueuedExecutions || total != pending + (active < 0 ? 0 : 1) || active < 0 && (pending != 0 || row[RemainingTicks].AsInt64() != 0)) return false;
        using var wireQueue = row[Queue].AsGodotArray();
        if (wireQueue.Count > CraftingService.MaxQueuedExecutions || (wireQueue.Count == 0) != (active < 0)) return false;
        var queue = new CraftingQueueEntry[wireQueue.Count];
        long executions = 0;
        for (var index = 0; index < queue.Length; index++)
        {
            if (wireQueue[index].VariantType != Variant.Type.Array) return false;
            using var entry = wireQueue[index].AsGodotArray();
            if (entry.Count != QueueEntryCount) return false;
            for (var field = 0; field < QueueEntryCount; field++)
                if (entry[field].VariantType != Variant.Type.Int) return false;
            var recipe = entry[QueueRecipe].AsInt64();
            var requested = entry[QueueRequestedRecipe].AsInt64();
            var remaining = entry[QueueRemaining].AsInt64();
            if (recipe < 0 || recipe >= recipes.Count || requested < 0 || requested >= recipes.Count ||
                remaining is <= 0 or > CraftingService.MaxQueuedExecutions || index == 0 && recipe != active) return false;
            executions += remaining;
            if (executions > total) return false;
            queue[index] = new CraftingQueueEntry((int)recipe, (int)requested, (int)remaining);
        }
        if (executions != total) return false;
        using var wireSlots = row[Slots].AsGodotArray();
        if (wireSlots.Count < InventoryController.InitialCapacity || wireSlots.Count > ItemContainer.MaxCapacity) return false;
        if (!TryDecodeSlots(wireSlots, identities, out var entities)) return false;
        view = new(row[Station].AsInt64(), row[Token].AsInt64(), row[Revision].AsInt64(),
            new InventorySnapshot(row[CollectionRevision].AsInt64(), entities), (int)active,
            row[RemainingTicks].AsInt64(), pending, total, row[Tick].AsInt64(), queue);
        return true;
    }

    internal static bool TryDecodeSlots(Array wireSlots, HashSet<long> identities, out ItemEntity?[] entities)
    {
        entities = System.Array.Empty<ItemEntity?>();
        using var slots = wireSlots.Duplicate(true);
        var definitions = GameplayDefinitions.Current.Items.All;
        foreach (var value in slots)
        {
            if (value.VariantType != Variant.Type.Array) return false;
            using var item = value.AsGodotArray();
            if (item.Count == 0) continue;
            if (item.Count != 10 || item[0].VariantType != Variant.Type.Int || item[0].AsInt64() == long.MaxValue ||
                item[1].VariantType != Variant.Type.Int || item[1].AsInt64() < 0 || item[1].AsInt64() >= definitions.Count) return false;
            item[1] = definitions[item[1].AsInt32()].Id;
        }
        return ItemSnapshotCodec.DecodeSlots(slots, identities, out entities);
    }

    internal static bool IsConsistent(CraftingView previous, CraftingView next)
    {
        if (next.Token < previous.Token) return false;
        if (next.Station != previous.Station) return next.Token > previous.Token;
        if (next.Revision < previous.Revision || next.InventorySnapshot.Revision < previous.InventorySnapshot.Revision || next.Tick < previous.Tick) return false;
        if (next.InventorySnapshot.Revision == previous.InventorySnapshot.Revision)
        {
            if (next.InventorySnapshot.Capacity != previous.InventorySnapshot.Capacity) return false;
            for (var index = 0; index < next.InventorySnapshot.Capacity; index++)
                if (!SameStoredItem(previous.InventorySnapshot.Slots[index], next.InventorySnapshot.Slots[index])) return false;
        }
        if (next.Revision != previous.Revision) return true;
        if (next.Queue.Length != previous.Queue.Length) return false;
        for (var index = 0; index < next.Queue.Length; index++)
            if (next.Queue[index] != previous.Queue[index]) return false;
        if (next.ActiveRecipeIndex != previous.ActiveRecipeIndex || next.PendingExecutions != previous.PendingExecutions ||
            next.TotalExecutions != previous.TotalExecutions || next.RemainingTicks > previous.RemainingTicks ||
            next.InventorySnapshot.Revision != previous.InventorySnapshot.Revision ||
            next.InventorySnapshot.Capacity != previous.InventorySnapshot.Capacity) return false;
        return true;
    }

    private static bool SameStoredItem(ItemEntity? previous, ItemEntity? next)
    {
        if (previous != next) return false;
        if (previous == null || next == null) return true;
        var a = previous.WeaponRuntimeState;
        var b = next.WeaponRuntimeState;
        if ((a == null) != (b == null) || a != null && b != null &&
            (a.Revision != b.Revision || a.NextEligibleTick != b.NextEligibleTick || a.Sequence != b.Sequence ||
             a.LastAcceptedTick != b.LastAcceptedTick || a.Rounds != b.Rounds ||
             a.ReloadStartTick != b.ReloadStartTick || a.ReloadDeadlineTick != b.ReloadDeadlineTick)) return false;
        return previous.ToolRuntimeState?.NextPulseTick == next.ToolRuntimeState?.NextPulseTick &&
            previous.ToolRuntimeState?.Sequence == next.ToolRuntimeState?.Sequence;
    }
}
