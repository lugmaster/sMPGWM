using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.EconomySystem;

[TestFixture]
[Category("Godot")]
public sealed class TradingServiceTests
{
    private ItemStore _store = null!;
    private ItemContainer _cargo = null!;
    private CurrencyAccount _player = null!;
    private TraderState _trader = null!;
    private TradingService _service = null!;
    private ResourceItemDefinition _resource = null!;
    private int _resourceIndex;

    [SetUp]
    public void SetUp()
    {
        _store = new ItemStore();
        _cargo = _store.CreateContainer(192, 64);
        _player = new CurrencyAccount(1, 1000000000);
        var definitions = GameplayDefinitions.Current.Items.All;
        for (var index = 0; index < definitions.Count; index++)
            if (definitions[index].Id == "iron_ore") { _resourceIndex = index; _resource = (ResourceItemDefinition)definitions[index]; break; }
        _trader = new TraderState(_store, 1, "basic", new[] { _resourceIndex }, 100,
            new CurrencyAccount(2, 1000000000), 300, 300);
        _service = new TradingService(_store, GameplayDefinitions.Current.TradingPolicy);
    }

    private ItemEntityId Source(bool purchase)
    {
        foreach (var item in (purchase ? _trader.Inventory.ItemContainer : _cargo).Entities)
            if (item?.DefinitionId == _resource.Id) return item.Id;
        return default;
    }

    private TradeResult Trade(long quantity, bool purchase = true, Action<TradeReceipt>? committed = null,
        ItemEntityId? source = null, int destinationSlot = -1) =>
        _service.Execute(_player, _cargo, _trader, _resourceIndex, source ?? Source(purchase), quantity, purchase,
            _player.Revision, _cargo.Revision, _trader.Revision, destinationSlot, committed);

    private long Quantity()
    {
        long count = 0;
        foreach (var item in _cargo.Entities) if (item?.DefinitionId == _resource.Id) count += item.Count;
        return count;
    }

    [Test]
    public void PurchaseAndSaleCommitExactStackWithAllBalancesBeforeObservers()
    {
        var quantity = _resource.StackLimit;
        var source = Source(true);
        var buy = ResourcePricing.Total(ResourcePricing.PurchaseUnitPrice(_resource, GameplayDefinitions.Current.TradingPolicy), quantity);
        var observed = 0;
        _cargo.Changed += () =>
        {
            observed++;
            Assert.That(_player.Balance, Is.EqualTo(1000000000 - buy));
            Assert.That(_trader.Account.Balance, Is.EqualTo(1000000000 + buy));
            Assert.That(_trader.Stock[0], Is.EqualTo(100 - quantity));
            Assert.That(Quantity(), Is.EqualTo(quantity));
        };
        Assert.That(Trade(quantity), Is.EqualTo(TradeResult.Success));
        Assert.That(observed, Is.EqualTo(1));
        Assert.That(_service.LastPublicationError, Is.Null);
        Assert.That(_service.TryDequeueCommitted(out var receipt), Is.True);
        Assert.That(receipt.Total, Is.EqualTo(buy));
        Assert.That(_cargo.Entities[0]!.Id, Is.EqualTo(source));
        Assert.That(_store.GetLocation(source).ContainerId, Is.EqualTo(_cargo.Id));
    }

    [Test]
    public void SaleConsumesSelectedStackWithoutTouchingOtherMatchingStacks()
    {
        Assert.That(_store.CreateItems(_cargo, _resource.Id, _resource.StackLimit + 7), Is.EqualTo(InventoryResult.Success));
        var first = _cargo.Entities[0]!;
        var second = _cargo.Entities[1]!;
        Assert.That(Trade(2, false, source: second.Id), Is.EqualTo(TradeResult.Success));
        Assert.That(_cargo.Entities[0], Is.SameAs(first));
        Assert.That(_cargo.Entities[1]!.Id, Is.EqualTo(second.Id));
        Assert.That(_cargo.Entities[1]!.Count, Is.EqualTo(5));
        Assert.That(Trade(6, false, source: second.Id), Is.EqualTo(TradeResult.InsufficientCargo));
        Assert.That(_cargo.Entities[0], Is.SameAs(first));
        Assert.That(_cargo.Entities[1]!.Count, Is.EqualTo(5));
        Assert.That(_trader.Stock[0], Is.EqualTo(102));
    }

    [Test]
    public void PartialPurchaseLeavesSourceIdentityAndMovesNewSplitIdentity()
    {
        var source = Source(true);
        Assert.That(Trade(12), Is.EqualTo(TradeResult.Success));
        Assert.That(_store.GetItem(source).Count, Is.EqualTo(_resource.StackLimit - 12));
        Assert.That(_store.GetLocation(source).ContainerId, Is.EqualTo(_trader.Inventory.ItemContainer.Id));
        Assert.That(_cargo.Entities[0]!.Id, Is.Not.EqualTo(source));
        Assert.That(_cargo.Entities[0]!.Count, Is.EqualTo(12));
    }

    [Test]
    public void TargetedDropDoesNotMergeIntoOtherSlotsOrPartiallyFulfil()
    {
        _store.CreateItems(_cargo, _resource.Id, _resource.StackLimit - 2);
        var first = _cargo.Entities[0]!;
        Assert.That(Trade(3, destinationSlot: 0), Is.EqualTo(TradeResult.CargoFull));
        Assert.That(_cargo.Entities[0], Is.SameAs(first));
        Assert.That(Trade(3, destinationSlot: 3), Is.EqualTo(TradeResult.Success));
        Assert.That(_cargo.Entities[0], Is.SameAs(first));
        Assert.That(_cargo.Entities[3]!.Count, Is.EqualTo(3));
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void InstallationFailureRestoresIndexesSlotsBalancesAndRevisions(int stage)
    {
        _store.CreateItems(_cargo, _resource.Id, _resource.StackLimit - 1);
        var original = _cargo.Entities[0]!;
        var revision = _cargo.Revision;
        var notifications = 0;
        _cargo.Changed += () => notifications++;
        _player.Changed += () => notifications++;
        _trader.Changed += () => notifications++;
        _service.InstallationStage = value => { if (value == stage) throw new InvalidOperationException("Injected failure"); };
        Assert.That(Trade(5), Is.EqualTo(TradeResult.InstallationFailed));
        Assert.Multiple(() =>
        {
            Assert.That(_cargo.Entities[0], Is.SameAs(original));
            Assert.That(_cargo.Entities[1], Is.Null);
            Assert.That(_cargo.Revision, Is.EqualTo(revision));
            Assert.That(_store.GetItem(original.Id), Is.SameAs(original));
            Assert.That(_store.GetLocation(original.Id).SlotIndex, Is.Zero);
            Assert.That(_player.Balance, Is.EqualTo(1000000000));
            Assert.That(_trader.Account.Balance, Is.EqualTo(1000000000));
            Assert.That(_player.Revision, Is.Zero);
            Assert.That(_trader.Account.Revision, Is.Zero);
            Assert.That(_trader.Revision, Is.Zero);
            Assert.That(_trader.Stock[0], Is.EqualTo(100));
            Assert.That(notifications, Is.Zero);
            Assert.That(_service.TryDequeueCommitted(out _), Is.False);
        });
        _service.InstallationStage = null;
        Assert.That(Trade(5), Is.EqualTo(TradeResult.Success));
    }

    [Test]
    public void PublicationFailureKeepsReceiptAndContinuesOtherDomainsWithoutReentrantMutation()
    {
        var recorded = false;
        var balanceObserved = false;
        _cargo.Changed += () => throw new InvalidOperationException("Observer failure");
        _player.Changed += () =>
        {
            Assert.That(recorded, Is.True);
            balanceObserved = true;
            Assert.That(Trade(1), Is.EqualTo(TradeResult.Busy));
            Assert.That(new CurrencyTransferService(_store).Transfer(_player, _trader.Account, 1), Is.False);
            Assert.That(_store.CreateItems(_cargo, _resource.Id, 1), Is.EqualTo(InventoryResult.PublicationInProgress));
        };
        Assert.That(Trade(2, committed: _ => recorded = true), Is.EqualTo(TradeResult.Success));
        Assert.That(balanceObserved, Is.True);
        Assert.That(_service.LastPublicationError, Is.TypeOf<InvalidOperationException>());
        Assert.That(Quantity(), Is.EqualTo(2));
        Assert.That(_service.TryDequeueCommitted(out var receipt), Is.True);
        Assert.That(receipt.AccountRevision, Is.EqualTo(1));
    }

    [TestCase(192, 256)]
    [TestCase(4090, 4096)]
    public void PurchaseGrowsPastInitialCapacityAndCanFillTheFinalPartialGrowthChunk(int capacity, int expectedCapacity)
    {
        _cargo = _store.CreateContainer(capacity, 64);
        Assert.That(_store.CreateItems(_cargo, _resource.Id, (long)capacity * _resource.StackLimit), Is.EqualTo(InventoryResult.Success));
        Assert.That(Trade(1), Is.EqualTo(TradeResult.Success));
        Assert.That(_cargo.Capacity, Is.EqualTo(expectedCapacity));
        Assert.That(Quantity(), Is.EqualTo((long)capacity * _resource.StackLimit + 1));
    }

    [Test]
    public void FullCargoRejectsWholePurchaseWithoutChangingVendorStack()
    {
        _cargo = _store.CreateContainer(ItemContainer.MaxCapacity, 64);
        Assert.That(_store.CreateItems(_cargo, _resource.Id, (long)ItemContainer.MaxCapacity * _resource.StackLimit), Is.EqualTo(InventoryResult.Success));
        var source = _store.GetItem(Source(true));
        Assert.That(Trade(1), Is.EqualTo(TradeResult.CargoFull));
        Assert.That(_store.GetItem(source.Id), Is.SameAs(source));
        Assert.That(_player.Balance, Is.EqualTo(1000000000));
    }

    [Test]
    public void ConcurrentRequestsFromSameRevisionCannotBothBuyLastUnits()
    {
        _trader = new TraderState(_store, 1, "basic", new[] { _resourceIndex }, 1, new CurrencyAccount(2, 1000), 300, 300);
        var source = Source(true);
        Assert.That(Trade(1), Is.EqualTo(TradeResult.Success));
        var second = new CurrencyAccount(3, 1000);
        var cargo = _store.CreateContainer(1);
        Assert.That(_service.Execute(second, cargo, _trader, _resourceIndex, source, 1, true, 0, 0, 0), Is.EqualTo(TradeResult.StaleState));
        Assert.That(second.Balance, Is.EqualTo(1000));
        Assert.That(cargo.Entities[0], Is.Null);
        Assert.That(_trader.Stock[0], Is.Zero);
    }

    [Test]
    public void ReplenishmentRefillsInOneStepAndPreservesMoney()
    {
        Assert.That(Trade(7), Is.EqualTo(TradeResult.Success));
        var balance = _trader.Account.Balance;
        Assert.That(_service.Replenish(_trader, 299), Is.False);
        Assert.That(_service.Replenish(_trader, 1001), Is.True);
        Assert.That(_trader.Stock[0], Is.EqualTo(_trader.RestockTarget));
        Assert.That(_trader.NextReplenishmentTick, Is.EqualTo(1200));
        Assert.That(_trader.Account.Balance, Is.EqualTo(balance));
        Assert.That(_trader.Account.Revision, Is.EqualTo(1));
        Assert.That(_trader.Revision, Is.EqualTo(2));
    }

    [Test]
    public void ReplenishmentPreservesSurplusBoughtFromPlayer()
    {
        Assert.That(_store.CreateItems(_cargo, _resource.Id, 7), Is.EqualTo(InventoryResult.Success));
        Assert.That(Trade(7, false), Is.EqualTo(TradeResult.Success));
        var balance = _trader.Account.Balance;
        Assert.That(_service.Replenish(_trader, 300), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(_trader.Stock[0], Is.EqualTo(_trader.RestockTarget + 7));
            Assert.That(_trader.NextReplenishmentTick, Is.EqualTo(600));
            Assert.That(_trader.Account.Balance, Is.EqualTo(balance));
            Assert.That(_trader.Account.Revision, Is.EqualTo(1));
            Assert.That(_trader.Revision, Is.EqualTo(2));
        });
        Assert.That(Trade(7), Is.EqualTo(TradeResult.Success));
        Assert.That(_trader.Stock[0], Is.EqualTo(_trader.RestockTarget));
        Assert.That(Quantity(), Is.EqualTo(7));
    }

    [Test]
    public void FullInventoryDefersRestockUntilNextIntervalWithoutDiscardingSurplus()
    {
        var definitions = GameplayDefinitions.Current.Items.All;
        var otherIndex = -1;
        for (var index = 0; index < definitions.Count; index++)
            if (definitions[index].Id == "lithium_ore") { otherIndex = index; break; }
        var other = (ResourceItemDefinition)definitions[otherIndex];
        var catalogue = new[] { _resourceIndex, otherIndex };
        Array.Sort(catalogue);
        _trader = new TraderState(_store, 2, "basic", catalogue, 100, new CurrencyAccount(2, 1000), 300, 300);
        foreach (var item in _trader.Inventory.InventorySnapshot.Slots)
            if (item?.DefinitionId == _resource.Id) Assert.That(_store.CollectItem(item.Id, _cargo), Is.EqualTo(item.Count));
        var surplus = (long)ItemContainer.MaxCapacity * other.StackLimit;
        Assert.That(_store.CreateItems(_trader.Inventory.ItemContainer, other.Id, surplus - 100), Is.EqualTo(InventoryResult.Success));
        var revision = _trader.Revision;
        Assert.That(_service.Replenish(_trader, 1001), Is.False);
        Assert.That(_trader.NextReplenishmentTick, Is.EqualTo(1200));
        Assert.That(_trader.Stock[_trader.FindResource(_resourceIndex)], Is.Zero);
        Assert.That(_trader.Stock[_trader.FindResource(otherIndex)], Is.EqualTo(surplus));
        Assert.That(_trader.Revision, Is.EqualTo(revision));
        Assert.That(_trader.Account.Balance, Is.EqualTo(1000));
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        for (var tick = 1002; tick < 1200; tick++) _service.Replenish(_trader, tick);
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - allocated, Is.Zero);
    }

    [Test]
    public void FreshTraderBuysLoadoutItemsAboveRestockTargetUntilFundsRunOut()
    {
        Assert.That(_store.CreateItems(_cargo, _resource.Id, 5), Is.EqualTo(InventoryResult.Success));
        var unitPrice = ResourcePricing.SaleUnitPrice(_resource, GameplayDefinitions.Current.TradingPolicy);
        _trader.Account.Install(unitPrice * 3, 0);
        Assert.That(Trade(2, false), Is.EqualTo(TradeResult.Success));
        Assert.That(_trader.Stock[0], Is.EqualTo(_trader.RestockTarget + 2));
        Assert.That(Trade(2, false), Is.EqualTo(TradeResult.InsufficientTraderFunds));
        Assert.That(Trade(1, false), Is.EqualTo(TradeResult.Success));
        Assert.That(Trade(1, false), Is.EqualTo(TradeResult.InsufficientTraderFunds));
        Assert.Multiple(() =>
        {
            Assert.That(_trader.Stock[0], Is.EqualTo(_trader.RestockTarget + 3));
            Assert.That(_trader.Account.Balance, Is.Zero);
            Assert.That(_trader.Account.Revision, Is.EqualTo(2));
            Assert.That(_player.Balance, Is.EqualTo(1000000000 + unitPrice * 3));
            Assert.That(_player.Revision, Is.EqualTo(2));
            Assert.That(Quantity(), Is.EqualTo(2));
        });
    }

    [Test]
    public void InvalidQuantitiesFundsAndStockLeaveStateUntouched()
    {
        Assert.That(Trade(0), Is.EqualTo(TradeResult.InvalidQuantity));
        Assert.That(Trade(-1), Is.EqualTo(TradeResult.InvalidQuantity));
        Assert.That(Trade(_trader.RestockTarget + 1), Is.EqualTo(TradeResult.InsufficientStock));
        _player.Install(0, 0);
        Assert.That(Trade(1), Is.EqualTo(TradeResult.InsufficientPlayerFunds));
        Assert.That(Quantity(), Is.Zero);
        Assert.That(_cargo.Revision, Is.Zero);
        Assert.That(_trader.Revision, Is.Zero);
        Assert.That(_trader.Stock[0], Is.EqualTo(_trader.RestockTarget));
    }

    [Test]
    public void OverflowIsRejectedBeforeCargoOrCurrencyChanges()
    {
        _trader.Account.Install(long.MaxValue, 0);
        Assert.That(Trade(1), Is.EqualTo(TradeResult.Overflow));
        Assert.That(_trader.Revision, Is.Zero);
        Assert.That(_cargo.Revision, Is.Zero);
        Assert.That(_player.Balance, Is.EqualTo(1000000000));
    }

    [Test]
    public void SaleRejectsMissingCargoAndTraderFundsWithoutMutation()
    {
        _store.CreateItems(_cargo, _resource.Id, 3);
        Assert.That(Trade(9, false), Is.EqualTo(TradeResult.InsufficientCargo));
        _trader.Account.Install(0, _trader.Account.Revision);
        var balance = _player.Balance;
        var revision = _cargo.Revision;
        Assert.That(Trade(1, false), Is.EqualTo(TradeResult.InsufficientTraderFunds));
        Assert.That(Quantity(), Is.EqualTo(3));
        Assert.That(_player.Balance, Is.EqualTo(balance));
        Assert.That(_cargo.Revision, Is.EqualTo(revision));
        Assert.That(_trader.Stock[0], Is.EqualTo(_trader.RestockTarget));
        Assert.That(_trader.Revision, Is.Zero);
    }

    [Test]
    public void FullTraderInventoryRejectsSaleWithoutChangingItemsOrCurrency()
    {
        _trader = new TraderState(_store, 2, "basic", new[] { _resourceIndex },
            (long)ItemContainer.MaxCapacity * _resource.StackLimit, new CurrencyAccount(2, 1000), 300, 300);
        _store.CreateItems(_cargo, _resource.Id, 2);
        var item = _cargo.Entities[0]!;
        var cargoRevision = _cargo.Revision;
        Assert.That(Trade(1, false), Is.EqualTo(TradeResult.TraderInventoryFull));
        Assert.That(_cargo.Entities[0], Is.SameAs(item));
        Assert.That(_cargo.Revision, Is.EqualTo(cargoRevision));
        Assert.That(_player.Balance, Is.EqualTo(1000000000));
        Assert.That(_trader.Account.Balance, Is.EqualTo(1000));
        Assert.That(_trader.Revision, Is.Zero);
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void FailedSaleRestoresRemovedAndPartiallyConsumedStackIdentities(int stage)
    {
        Assert.That(_store.CreateItems(_cargo, _resource.Id, _resource.StackLimit + 7L), Is.EqualTo(InventoryResult.Success));
        _service.TryDequeueCommitted(out _);
        var first = _cargo.Entities[0]!;
        var second = _cargo.Entities[1]!;
        var balance = _player.Balance;
        var stock = _trader.Stock[0];
        _service.InstallationStage = value => { if (value == stage) throw new InvalidOperationException("Injected failure"); };
        Assert.That(Trade(2, false, source: second.Id), Is.EqualTo(TradeResult.InstallationFailed));
        Assert.That(_cargo.Entities[0], Is.SameAs(first));
        Assert.That(_cargo.Entities[1], Is.SameAs(second));
        Assert.That(_store.GetItem(first.Id), Is.SameAs(first));
        Assert.That(_store.GetItem(second.Id), Is.SameAs(second));
        Assert.That(_store.GetLocation(first.Id).SlotIndex, Is.Zero);
        Assert.That(_store.GetLocation(second.Id).SlotIndex, Is.EqualTo(1));
        Assert.That(_player.Balance, Is.EqualTo(balance));
        Assert.That(_trader.Stock[0], Is.EqualTo(stock));
        Assert.That(_service.TryDequeueCommitted(out _), Is.False);
    }
}
