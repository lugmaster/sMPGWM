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
    internal const int Account = 0, Balance = 1, WalletRevision = 2, Items = 3, View = 4, OpenGeneration = 5, Count = 6;
    internal const int Station = 0, Token = 1, Revision = 2, CollectionRevision = 3, Slots = 4,
        ActiveRecipe = 5, RemainingTicks = 6, Pending = 7, Total = 8, Tick = 9, ViewCount = 10;
    private static DefinitionSet<ItemDefinition>? _definitions;
    private static readonly Dictionary<string, int> DefinitionIndices = new(StringComparer.Ordinal);

    internal static Array Encode(CraftingQueueState? queue, long token, long tick, CurrencyAccount account, Array items,
        long openGeneration = 0)
    {
        using var view = queue == null ? new Array() : EncodeView(queue, token, tick);
        return new Array { account.RuntimeId, account.Balance, account.Revision, items, view, openGeneration };
    }

    private static Array EncodeView(CraftingQueueState queue, long token, long tick)
    {
        var definitions = GameplayDefinitions.Current.Items;
        if (!ReferenceEquals(_definitions, definitions))
        {
            DefinitionIndices.Clear();
            for (var index = 0; index < definitions.All.Count; index++) DefinitionIndices.Add(definitions.All[index].Id, index);
            _definitions = definitions;
        }
        var inventory = queue.Collection.InventorySnapshot;
        using var slots = ItemSnapshotCodec.EncodeSlots(inventory.Slots);
        foreach (var value in slots)
        {
            using var item = value.AsGodotArray();
            if (item.Count != 0) item[1] = DefinitionIndices[item[1].AsString()];
        }
        var recipeIndex = -1;
        var recipes = GameplayDefinitions.Current.CraftingRecipes.All;
        for (var index = 0; index < recipes.Count; index++)
            if (recipes[index].Id == queue.ActiveRecipeId) { recipeIndex = index; break; }
        return new Array { queue.StationId, token, queue.Revision, inventory.Revision, slots,
            recipeIndex, queue.ActiveRemainingTicks(tick), queue.PendingExecutions, queue.TotalExecutions, tick };
    }

    internal static bool TryDecode(Array state, out CraftingView? view, out long account, out long balance, out long revision)
    {
        view = null;
        account = balance = revision = 0;
        if (state.Count != Count) return false;
        for (var index = 0; index < Count; index++)
            if (state[index].VariantType != (index is Items or View ? Variant.Type.Array : Variant.Type.Int)) return false;
        account = state[Account].AsInt64(); balance = state[Balance].AsInt64(); revision = state[WalletRevision].AsInt64();
        if (account is <= 0 or long.MaxValue || balance < 0 || revision is < 0 or long.MaxValue ||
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
            if (row[index].VariantType != (index == Slots ? Variant.Type.Array : Variant.Type.Int)) return false;
            if (index != Slots && (row[index].AsInt64() == long.MaxValue || row[index].AsInt64() < (index == ActiveRecipe ? -1 : 0))) return false;
        }
        var recipes = GameplayDefinitions.Current.CraftingRecipes.All;
        var active = row[ActiveRecipe].AsInt64();
        var pending = row[Pending].AsInt64();
        var total = row[Total].AsInt64();
        if (row[Station].AsInt64() == 0 || row[Token].AsInt64() == 0 || active >= recipes.Count ||
            total != pending + (active < 0 ? 0 : 1) || active < 0 && (pending != 0 || row[RemainingTicks].AsInt64() != 0)) return false;
        using var wireSlots = row[Slots].AsGodotArray();
        if (wireSlots.Count < InventoryController.InitialCapacity || wireSlots.Count > ItemContainer.MaxCapacity) return false;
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
        if (!ItemSnapshotCodec.DecodeSlots(slots, identities, out var entities)) return false;
        view = new(row[Station].AsInt64(), row[Token].AsInt64(), row[Revision].AsInt64(),
            new InventorySnapshot(row[CollectionRevision].AsInt64(), entities), (int)active,
            row[RemainingTicks].AsInt64(), pending, total, row[Tick].AsInt64());
        return true;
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
