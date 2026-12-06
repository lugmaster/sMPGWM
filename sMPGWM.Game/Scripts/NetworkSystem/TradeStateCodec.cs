using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.WorldSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class TradeStateCodec
{
    internal const int Station = 0, Token = 1, Revision = 2, TraderBalance = 3, RestockTarget = 4,
        Definitions = 5, Slots = 6, ViewCount = 7, Account = 7, WalletBalance = 8, WalletRevision = 9, Items = 10, OpenGeneration = 11, Count = 12;
    private const int StackIdentity = 0, StackDefinition = 1, StackQuantity = 2, StackFields = 3;
    private const int ItemShip = 2, InventorySlots = 7, EquipmentSlots = 8, ItemDefinition = 1;

    internal static Array Encode(TraderState trader, long token, CurrencyAccount account, Array items, long openGeneration)
    {
        var state = EncodeView(trader, token);
        state.Add(account.RuntimeId);
        state.Add(account.Balance);
        state.Add(account.Revision);
        state.Add(items);
        state.Add(openGeneration);
        return state;
    }

    internal static Array EncodeView(TraderState trader, long token)
    {
        using var definitions = new Array();
        using var slots = new Array();
        foreach (var definition in trader.Catalogue) definitions.Add(definition);
        foreach (var item in trader.Inventory.InventorySnapshot.Slots)
        {
            using var stack = item == null ? new Array() : new Array { checked((long)item.Id.Value), GameplayDefinitions.Current.Items.GetIndexById(item.DefinitionId), item.Count };
            slots.Add(stack);
        }
        return new Array { trader.StationId, token, trader.Revision, trader.Account.Balance,
            trader.RestockTarget, definitions, slots };
    }


    internal static bool TryDecodeView(Array state, out TraderView view, out long accountId,
        out long walletBalance, out long walletRevision)
    {
        view = null!;
        accountId = walletBalance = walletRevision = 0;
        if (state.Count != Count) return false;
        for (var index = 0; index < state.Count; index++)
            if (state[index].VariantType != (index is Definitions or Slots or Items ? Variant.Type.Array : Variant.Type.Int)) return false;
        accountId = state[Account].AsInt64(); walletBalance = state[WalletBalance].AsInt64(); walletRevision = state[WalletRevision].AsInt64();
        if (accountId is <= 0 or long.MaxValue || walletBalance < 0 || walletRevision is < 0 or long.MaxValue ||
            state[OpenGeneration].AsInt64() is <= 0 or long.MaxValue ||
            !TryDecodeTrader(state, out var decoded, out var identities)) return false;
        // A stack cannot simultaneously belong to the trader and the player's confirmed inventory/equipment.
        using var items = state[Items].AsGodotArray();
        if (items.Count != 10) return false;
        for (var field = InventorySlots; field <= EquipmentSlots; field++)
        {
            if (items[field].VariantType != Variant.Type.Array) return false;
            using var playerSlots = items[field].AsGodotArray();
            if (playerSlots.Count > ItemContainer.MaxCapacity) return false;
            foreach (var value in playerSlots)
            {
                if (value.VariantType != Variant.Type.Array) return false;
                using var stack = value.AsGodotArray();
                if (stack.Count == 0) continue;
                if (stack.Count != 10 || stack[0].VariantType != Variant.Type.Int || identities.Contains(stack[0].AsInt64())) return false;
            }
        }
        view = decoded;
        return true;
    }

    internal static bool TryDecodeObserverView(Array state, out TraderView view, out HashSet<long> identities)
    {
        view = null!;
        identities = null!;
        return state.Count == ViewCount && TryDecodeTrader(state, out view, out identities);
    }

    private static bool TryDecodeTrader(Array state, out TraderView view, out HashSet<long> identities)
    {
        view = null!;
        identities = null!;
        for (var index = 0; index < ViewCount; index++)
            if (state[index].VariantType != (index is Definitions or Slots ? Variant.Type.Array : Variant.Type.Int)) return false;
        var station = state[Station].AsInt64(); var token = state[Token].AsInt64();
        var revision = state[Revision].AsInt64(); var balance = state[TraderBalance].AsInt64(); var restockTarget = state[RestockTarget].AsInt64();
        if (station is <= 0 or long.MaxValue || token is <= 0 or long.MaxValue || revision is < 0 or long.MaxValue ||
            balance < 0 || restockTarget <= 0) return false;
        using var definitions = state[Definitions].AsGodotArray();
        using var slots = state[Slots].AsGodotArray();
        var catalogue = GameplayDefinitions.Current.Items.All;
        if (definitions.Count > catalogue.Count || slots.Count < InventoryController.InitialCapacity || slots.Count > ItemContainer.MaxCapacity) return false;
        var ids = new int[definitions.Count];
        var previous = -1;
        for (var index = 0; index < ids.Length; index++)
        {
            if (definitions[index].VariantType != Variant.Type.Int) return false;
            var id = definitions[index].AsInt64();
            if (id <= previous || id >= catalogue.Count || catalogue[(int)id] is not ResourceItemDefinition) return false;
            ids[index] = previous = (int)id;
        }
        var entities = new ItemEntity?[slots.Count];
        identities = new HashSet<long>();
        for (var index = 0; index < entities.Length; index++)
        {
            if (slots[index].VariantType != Variant.Type.Array) return false;
            using var stack = slots[index].AsGodotArray();
            if (stack.Count == 0) continue;
            if (stack.Count != StackFields || stack[StackIdentity].VariantType != Variant.Type.Int || stack[StackDefinition].VariantType != Variant.Type.Int ||
                stack[StackQuantity].VariantType != Variant.Type.Int) return false;
            var identity = stack[StackIdentity].AsInt64(); var definition = stack[StackDefinition].AsInt64(); var count = stack[StackQuantity].AsInt64();
            if (identity is <= 0 or long.MaxValue || !identities.Add(identity) || definition < 0 || definition >= catalogue.Count ||
                System.Array.BinarySearch(ids, (int)definition) < 0 || count <= 0 || count > catalogue[(int)definition].StackLimit) return false;
            entities[index] = new ItemEntity(ItemEntityId.FromNetwork(identity), catalogue[(int)definition], (int)count);
        }
        view = new TraderView(station, token, balance, restockTarget, ids, new InventorySnapshot(revision, entities));
        return true;
    }

    internal static bool IsConsistent(TraderView previous, TraderView next)
    {
        if (next.Token < previous.Token) return false;
        if (previous.Station != next.Station) return next.Token > previous.Token;
        if (next.Revision < previous.Revision || next.RestockTarget != previous.RestockTarget || next.Definitions.Count != previous.Definitions.Count) return false;
        for (var index = 0; index < next.Definitions.Count; index++)
            if (next.Definitions[index] != previous.Definitions[index]) return false;
        if (next.Revision != previous.Revision) return true;
        if (next.Balance != previous.Balance || next.InventorySnapshot.Capacity != previous.InventorySnapshot.Capacity) return false;
        for (var index = 0; index < next.InventorySnapshot.Capacity; index++)
            if (next.InventorySnapshot.Slots[index] != previous.InventorySnapshot.Slots[index]) return false;
        return true;
    }
}
