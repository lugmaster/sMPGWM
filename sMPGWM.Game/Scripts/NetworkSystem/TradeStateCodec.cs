using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WorldSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class TradeStateCodec
{
    internal const int Station = 0, Token = 1, Revision = 2, TraderBalance = 3, Capacity = 4,
        Definitions = 5, Stock = 6, Account = 7, WalletBalance = 8, WalletRevision = 9, Items = 10, Count = 11;
    private const int ItemShip = 2, InventorySlots = 7, EquipmentSlots = 8, ItemDefinition = 1;
    private static DefinitionSet<ItemDefinition>? _indexedDefinitions;
    private static readonly Dictionary<string, int> DefinitionIndices = new(StringComparer.Ordinal);

    internal static Array Encode(TraderState trader, long token, CurrencyAccount account, Array items)
    {
        using var definitions = new Array();
        using var stock = new Array();
        for (var index = 0; index < trader.Catalogue.Count; index++)
        {
            definitions.Add(trader.Catalogue[index]);
            stock.Add(trader.Stock[index]);
        }
        return new Array { trader.StationId, token, trader.Revision, trader.Account.Balance,
            trader.StockCapacity, definitions, stock, account.RuntimeId, account.Balance, account.Revision, items };
    }

    internal static Array EncodeItems(PlayerSession player, int entity)
    {
        var definitions = GameplayDefinitions.Current.Items;
        if (!ReferenceEquals(_indexedDefinitions, definitions))
        {
            DefinitionIndices.Clear();
            for (var index = 0; index < definitions.All.Count; index++) DefinitionIndices.Add(definitions.All[index].Id, index);
            _indexedDefinitions = definitions;
        }
        var items = ItemSnapshotCodec.Encode(player);
        items[ItemShip] = entity;
        for (var field = InventorySlots; field <= EquipmentSlots; field++)
        {
            using var slots = items[field].AsGodotArray();
            foreach (var value in slots)
            {
                using var item = value.AsGodotArray();
                if (item.Count != 0) item[ItemDefinition] = DefinitionIndices[item[ItemDefinition].AsString()];
            }
        }
        return items;
    }

    internal static bool DecodeItemReferences(Array items)
    {
        if (items.Count != 10 || items[ItemShip].VariantType != Variant.Type.Int ||
            items[ItemShip].AsInt64() is <= 0 or > int.MaxValue) return false;
        var definitions = GameplayDefinitions.Current.Items.All;
        // Validate every reference before rewriting the packet for the shared item confirmation codec.
        for (var field = InventorySlots; field <= EquipmentSlots; field++)
        {
            if (items[field].VariantType != Variant.Type.Array) return false;
            using var slots = items[field].AsGodotArray();
            if (slots.Count > ItemContainer.MaxCapacity) return false;
            foreach (var value in slots)
            {
                if (value.VariantType != Variant.Type.Array) return false;
                using var item = value.AsGodotArray();
                if (item.Count == 0) continue;
                if (item.Count != 10 || item[ItemDefinition].VariantType != Variant.Type.Int ||
                    item[ItemDefinition].AsInt64() < 0 || item[ItemDefinition].AsInt64() >= definitions.Count) return false;
            }
        }
        for (var field = InventorySlots; field <= EquipmentSlots; field++)
        {
            using var slots = items[field].AsGodotArray();
            foreach (var value in slots)
            {
                using var item = value.AsGodotArray();
                if (item.Count != 0) item[ItemDefinition] = definitions[item[ItemDefinition].AsInt32()].Id;
            }
        }
        return true;
    }

    internal static bool TryDecodeView(Array state, out TraderView view, out long accountId,
        out long walletBalance, out long walletRevision)
    {
        view = null!;
        accountId = walletBalance = walletRevision = 0;
        if (state.Count != Count) return false;
        for (var index = 0; index < state.Count; index++)
            if (state[index].VariantType != (index is Definitions or Stock or Items ? Variant.Type.Array : Variant.Type.Int)) return false;
        var station = state[Station].AsInt64(); var token = state[Token].AsInt64();
        var revision = state[Revision].AsInt64(); var balance = state[TraderBalance].AsInt64(); var capacity = state[Capacity].AsInt64();
        accountId = state[Account].AsInt64(); walletBalance = state[WalletBalance].AsInt64(); walletRevision = state[WalletRevision].AsInt64();
        if (station is <= 0 or long.MaxValue || token is <= 0 or long.MaxValue || revision is < 0 or long.MaxValue ||
            balance < 0 || capacity <= 0 || accountId is <= 0 or long.MaxValue || walletBalance < 0 || walletRevision is < 0 or long.MaxValue) return false;
        using var definitions = state[Definitions].AsGodotArray();
        using var stock = state[Stock].AsGodotArray();
        var catalogue = GameplayDefinitions.Current.Items.All;
        if (definitions.Count != stock.Count || definitions.Count > catalogue.Count) return false;
        var ids = new int[definitions.Count];
        var amounts = new long[ids.Length];
        var previous = -1;
        for (var index = 0; index < ids.Length; index++)
        {
            if (definitions[index].VariantType != Variant.Type.Int || stock[index].VariantType != Variant.Type.Int) return false;
            var id = definitions[index].AsInt64(); var amount = stock[index].AsInt64();
            if (id <= previous || id >= catalogue.Count || amount < 0 || amount > capacity ||
                catalogue[(int)id] is not ResourceItemDefinition) return false;
            ids[index] = previous = (int)id;
            amounts[index] = amount;
        }
        view = new TraderView(station, token, revision, balance, capacity, ids, amounts);
        return true;
    }

    internal static bool IsConsistent(TraderView previous, TraderView next)
    {
        if (next.Token < previous.Token) return false;
        if (previous.Station != next.Station) return next.Token > previous.Token;
        if (next.Revision < previous.Revision || next.Capacity != previous.Capacity || next.Definitions.Count != previous.Definitions.Count) return false;
        for (var index = 0; index < next.Definitions.Count; index++)
            if (next.Definitions[index] != previous.Definitions[index] ||
                next.Revision == previous.Revision && next.Stock[index] != previous.Stock[index]) return false;
        return next.Revision != previous.Revision || next.Balance == previous.Balance;
    }
}
