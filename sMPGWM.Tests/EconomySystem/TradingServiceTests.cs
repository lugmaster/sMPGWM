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
        _trader = new TraderState(1, "basic", new[] { _resourceIndex }, 10000000,
            new CurrencyAccount(2, 1000000000), 300, 300);
        _service = new TradingService(_store, GameplayDefinitions.Current.TradingPolicy);
    }

    private TradeResult Trade(long quantity, bool purchase = true, Action<TradeReceipt>? committed = null) =>
        _service.Execute(_player, _cargo, _trader, _resourceIndex, quantity, purchase,
            _player.Revision, _cargo.Revision, _trader.Revision, committed);

    private long Quantity()
    {
        long count = 0;
        foreach (var item in _cargo.Entities) if (item?.DefinitionId == _resource.Id) count += item.Count;
        return count;
    }

    [Test]
    public void PurchaseAndSaleCommitExactQuantitiesWithAllBalancesBeforeObservers()
    {
        var quantity = _resource.StackLimit + 7L;
        var buy = ResourcePricing.Total(ResourcePricing.PurchaseUnitPrice(_resource, GameplayDefinitions.Current.TradingPolicy), quantity);
        var observed = 0;
        Action observePurchase = () =>
        {
            observed++;
            Assert.That(_player.Balance, Is.EqualTo(1000000000 - buy));
            Assert.That(_trader.Account.Balance, Is.EqualTo(1000000000 + buy));
            Assert.That(_trader.Stock[0], Is.EqualTo(10000000 - quantity));
            Assert.That(Quantity(), Is.EqualTo(quantity));
        };
        _cargo.Changed += observePurchase;
        Assert.That(Trade(quantity), Is.EqualTo(TradeResult.Success));
        Assert.That(observed, Is.EqualTo(1));
        Assert.That(_service.LastPublicationError, Is.Null);
        Assert.That(_service.TryDequeueCommitted(out var receipt), Is.True);
        Assert.That(receipt.Total, Is.EqualTo(buy));
        _cargo.Changed -= observePurchase;
        var firstId = _cargo.Entities[0]!.Id;
        var secondId = _cargo.Entities[1]!.Id;
        Assert.That(Trade(_resource.StackLimit + 2L, false), Is.EqualTo(TradeResult.Success));
        Assert.That(Quantity(), Is.EqualTo(5));
        Assert.That(_cargo.Entities[0], Is.Null);
        Assert.That(_cargo.Entities[1]!.Id, Is.EqualTo(secondId));
        Assert.That(_cargo.Entities[1]!.Count, Is.EqualTo(5));
        Assert.Throws<KeyNotFoundException>(() => _store.GetItem(firstId));
        Assert.That(_store.GetLocation(secondId).SlotIndex, Is.EqualTo(1));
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
            Assert.That(_trader.Stock[0], Is.EqualTo(10000000));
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

    [Test]
    public void PurchaseGrowsPastInitialCapacityAndCanFillTheFinalPartialGrowthChunk()
    {
        var quantity = 192L * _resource.StackLimit + 1;
        Assert.That(Trade(quantity), Is.EqualTo(TradeResult.Success));
        Assert.That(_cargo.Capacity, Is.EqualTo(256));
        var fullQuantity = (long)ItemContainer.MaxCapacity * _resource.StackLimit;
        Assert.That(Trade(fullQuantity - quantity), Is.EqualTo(TradeResult.Success));
        Assert.That(_cargo.Capacity, Is.EqualTo(ItemContainer.MaxCapacity));
        Assert.That(Quantity(), Is.EqualTo(fullQuantity));
        var balance = _player.Balance;
        Assert.That(Trade(1), Is.EqualTo(TradeResult.CargoFull));
        Assert.That(_player.Balance, Is.EqualTo(balance));
    }

    [Test]
    public void ConcurrentRequestsFromSameRevisionCannotBothBuyLastUnits()
    {
        _trader = new TraderState(1, "basic", new[] { _resourceIndex }, 1, new CurrencyAccount(2, 1000), 300, 300);
        Assert.That(Trade(1), Is.EqualTo(TradeResult.Success));
        var second = new CurrencyAccount(3, 1000);
        var cargo = _store.CreateContainer(1);
        Assert.That(_service.Execute(second, cargo, _trader, _resourceIndex, 1, true, 0, 0, 0), Is.EqualTo(TradeResult.StaleState));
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
        Assert.That(_trader.Stock[0], Is.EqualTo(_trader.StockCapacity));
        Assert.That(_trader.NextReplenishmentTick, Is.EqualTo(1200));
        Assert.That(_trader.Account.Balance, Is.EqualTo(balance));
        Assert.That(_trader.Account.Revision, Is.EqualTo(1));
        Assert.That(_trader.Revision, Is.EqualTo(2));
    }

    [Test]
    public void InvalidQuantitiesFundsAndStockLeaveStateUntouched()
    {
        Assert.That(Trade(0), Is.EqualTo(TradeResult.InvalidQuantity));
        Assert.That(Trade(-1), Is.EqualTo(TradeResult.InvalidQuantity));
        Assert.That(Trade(_trader.StockCapacity + 1), Is.EqualTo(TradeResult.InsufficientStock));
        _player.Install(0, 0);
        Assert.That(Trade(1), Is.EqualTo(TradeResult.InsufficientPlayerFunds));
        Assert.That(Quantity(), Is.Zero);
        Assert.That(_cargo.Revision, Is.Zero);
        Assert.That(_trader.Revision, Is.Zero);
        Assert.That(_trader.Stock[0], Is.EqualTo(_trader.StockCapacity));
    }

    [Test]
    public void OverflowIsRejectedBeforeCargoOrCurrencyChanges()
    {
        _trader = new TraderState(1, "basic", new[] { _resourceIndex }, long.MaxValue,
            new CurrencyAccount(2, 1000), 300, 300);
        Assert.That(Trade(long.MaxValue), Is.EqualTo(TradeResult.Overflow));
        Assert.That(_trader.Revision, Is.Zero);
        Assert.That(_cargo.Revision, Is.Zero);
        Assert.That(_player.Balance, Is.EqualTo(1000000000));
    }

    [Test]
    public void SaleRejectsCapacityMissingCargoAndTraderFundsWithoutMutation()
    {
        _store.CreateItems(_cargo, _resource.Id, 3);
        Assert.That(Trade(1, false), Is.EqualTo(TradeResult.TraderCapacityReached));
        Assert.That(Trade(5), Is.EqualTo(TradeResult.Success));
        Assert.That(Trade(9, false), Is.EqualTo(TradeResult.TraderCapacityReached));
        _trader.InstallStock(0, _trader.StockCapacity - 20, _trader.Revision);
        Assert.That(Trade(9, false), Is.EqualTo(TradeResult.InsufficientCargo));
        _trader.Account.Install(0, _trader.Account.Revision);
        var balance = _player.Balance;
        var revision = _cargo.Revision;
        Assert.That(Trade(1, false), Is.EqualTo(TradeResult.InsufficientTraderFunds));
        Assert.That(Quantity(), Is.EqualTo(8));
        Assert.That(_player.Balance, Is.EqualTo(balance));
        Assert.That(_cargo.Revision, Is.EqualTo(revision));
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void FailedSaleRestoresRemovedAndPartiallyConsumedStackIdentities(int stage)
    {
        Assert.That(Trade(_resource.StackLimit + 7L), Is.EqualTo(TradeResult.Success));
        _service.TryDequeueCommitted(out _);
        var first = _cargo.Entities[0]!;
        var second = _cargo.Entities[1]!;
        var balance = _player.Balance;
        var stock = _trader.Stock[0];
        _service.InstallationStage = value => { if (value == stage) throw new InvalidOperationException("Injected failure"); };
        Assert.That(Trade(_resource.StackLimit + 2L, false), Is.EqualTo(TradeResult.InstallationFailed));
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
