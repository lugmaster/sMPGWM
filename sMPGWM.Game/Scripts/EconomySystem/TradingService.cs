using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EconomySystem;

public sealed class TradingService(ItemStore store, TradingPolicyDefinition policy)
{
    private readonly Queue<TradeReceipt> _committed = new();
    public Exception? LastPublicationError { get; private set; }
    public bool TryDequeueCommitted(out TradeReceipt receipt) => _committed.TryDequeue(out receipt!);

    // TEST-SUPPORT: TRADING-INSTALL-FAILURE-1
    // Tests: sMPGWM.Tests.EconomySystem.TradingServiceTests
    internal Action<int>? InstallationStage { get; set; }

    public TradeResult Execute(CurrencyAccount account, ItemContainer cargo, TraderState trader,
        int definitionIndex, ItemEntityId sourceItem, long quantity, bool purchase, long accountRevision, long inventoryRevision,
        long traderRevision, int destinationSlot = -1, Action<TradeReceipt>? committed = null)
    {
        if (store.Publishing) return TradeResult.Busy;
        LastPublicationError = null;
        if (quantity <= 0) return TradeResult.InvalidQuantity;
        if (account.Revision != accountRevision || cargo.Revision != inventoryRevision || trader.Revision != traderRevision)
            return TradeResult.StaleState;
        if (trader.Revision >= long.MaxValue - 1 || cargo.Revision >= long.MaxValue - 1) return TradeResult.Overflow;
        var index = trader.FindResource(definitionIndex);
        var definitions = GameplayDefinitions.Current.Items.All;
        if (index < 0 || definitionIndex < 0 || definitionIndex >= definitions.Count ||
            definitions[definitionIndex] is not ResourceItemDefinition definition) return TradeResult.UnknownResource;
        var source = purchase ? trader.Inventory.ItemContainer : cargo;
        var destination = purchase ? cargo : trader.Inventory.ItemContainer;
        ItemEntity? item = null;
        foreach (var candidate in source.Entities)
            if (candidate?.Id == sourceItem) { item = candidate; break; }
        if (item == null || item.DefinitionId != definition.Id || quantity > item.Count)
            return purchase ? TradeResult.InsufficientStock : TradeResult.InsufficientCargo;
        long total;
        long nextTraderRevision;
        try
        {
            var unit = purchase ? ResourcePricing.PurchaseUnitPrice(definition, policy) : ResourcePricing.SaleUnitPrice(definition, policy);
            total = ResourcePricing.Total(unit, quantity);
            nextTraderRevision = checked(trader.Revision + 1);
        }
        catch (OverflowException) { return TradeResult.Overflow; }
        var payer = purchase ? account : trader.Account;
        var receiver = purchase ? trader.Account : account;
        if (payer.Balance < total) return purchase ? TradeResult.InsufficientPlayerFunds : TradeResult.InsufficientTraderFunds;
        if (!CurrencyTransferService.TryPrepare(payer, receiver, total, out var transfer)) return TradeResult.Overflow;
        ItemStore.PreparedResourceChange? items;
        TradeReceipt receipt;
        try
        {
            if (!store.TryPrepareResourceTransfer(source, destination, sourceItem, (int)quantity, destinationSlot, out items))
                return purchase ? TradeResult.CargoFull : TradeResult.TraderInventoryFull;
            receipt = new TradeReceipt(account.RuntimeId, trader.StationId, definitionIndex, quantity, purchase, total,
                purchase ? account.Balance - total : account.Balance + total, checked(account.Revision + 1),
                purchase ? trader.Account.Balance + total : trader.Account.Balance - total, checked(trader.Account.Revision + 1),
                purchase ? trader.Stock[index] - quantity : trader.Stock[index] + quantity, nextTraderRevision,
                checked(cargo.Revision + 1));
            _committed.EnsureCapacity(checked(_committed.Count + 1));
        }
        catch (OverflowException) { return TradeResult.Overflow; }
        catch (OutOfMemoryException) { return TradeResult.CargoFull; }
        catch (ArgumentException) { return TradeResult.CargoFull; }
        catch (InvalidOperationException) { return TradeResult.CargoFull; }
        if (!store.TryEnterAggregateMutation()) return TradeResult.Busy;
        try
        {
            try
            {
                items!.Install();
                InstallationStage?.Invoke(1);
                transfer.Install();
                InstallationStage?.Invoke(2);
                InstallationStage?.Invoke(3);
            }
            catch
            {
                transfer.Rollback();
                items!.Rollback();
                return TradeResult.InstallationFailed;
            }
            // Reserved queue storage makes this the nonthrowing commit boundary, before any observer runs.
            _committed.Enqueue(receipt);
            if (committed != null) Notify(() => committed(receipt));
            Notify(cargo.Publish);
            Notify(trader.Inventory.ItemContainer.Publish);
            Notify(account.Publish);
            Notify(trader.Account.Publish);
            Notify(trader.Publish);
            return TradeResult.Success;
        }
        finally { store.ExitAggregateMutation(); }
    }

    public bool Replenish(TraderState trader, long tick)
    {
        if (store.Publishing || tick < trader.NextReplenishmentTick || tick < 0 || trader.Revision >= long.MaxValue - 1) return false;
        var elapsed = tick - trader.NextReplenishmentTick;
        var remainder = elapsed % trader.ReplenishmentIntervalTicks;
        var advance = trader.ReplenishmentIntervalTicks - remainder;
        if (tick > long.MaxValue - advance) return false;
        ItemStore.PreparedResourceChange? items;
        try
        {
            if (!ReferenceEquals(store, trader.Inventory.ItemStore)) return false;
            if (!trader.TryPrepareRestock(out items))
            {
                trader.SetReplenishmentDeadline(tick + advance);
                return false;
            }
        }
        catch (OverflowException) { return false; }
        catch (OutOfMemoryException) { return false; }
        if (!store.TryEnterAggregateMutation()) return false;
        try
        {
            items!.Install();
            trader.SetReplenishmentDeadline(tick + advance);
            Notify(trader.Inventory.ItemContainer.Publish);
            Notify(trader.Publish);
            return true;
        }
        finally { store.ExitAggregateMutation(); }
    }

    private void Notify(Action notification)
    {
        try { notification(); }
        catch (Exception exception) { LastPublicationError ??= exception; }
    }
}
