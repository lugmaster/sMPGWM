using System.Reflection;
using Godot;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.WorldSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class TradingStateReplicationTests
{
    [Test]
    public void ObserverUpdateChangesOnlyTraderAndRejectsOldOrMalformedViews()
    {
        using var fixture = new Fixture();
        using (var baseline = fixture.State(1, 0, 1000, 0, 100, 5000)) fixture.Apply(baseline);
        var cargo = fixture.TargetPlayer.InventoryController!.InventorySnapshot;
        var equipment = fixture.TargetPlayer.ControlledShip!.EquipmentController.EquipmentSnapshot;
        var notifications = 0;
        fixture.TargetPlayer.InventoryController.Changed += _ => notifications++;
        using (var observer = fixture.Observer(1, 1, 99, 5020)) fixture.Observe(observer);
        Assert.That(fixture.Network.CurrentTrader!.Stock[0], Is.EqualTo(99));
        Assert.That(fixture.TargetPlayer.Account!.Balance, Is.EqualTo(1000));
        Assert.That(fixture.TargetPlayer.InventoryController.InventorySnapshot, Is.SameAs(cargo));
        Assert.That(fixture.TargetPlayer.ControlledShip.EquipmentController.EquipmentSnapshot, Is.SameAs(equipment));
        Assert.That(notifications, Is.Zero);
        using (var delayed = fixture.Observer(1, 0, 100, 5000)) fixture.Observe(delayed);
        using (var wrongSession = fixture.Observer(2, 2, 98, 5040)) fixture.Observe(wrongSession);
        using (var malformed = fixture.Observer(1, 2, 98, 5040))
        {
            malformed[TradeStateCodec.Slots].AsGodotArray()[0].AsGodotArray()[2] = 26;
            fixture.Observe(malformed);
        }
        Assert.That(fixture.Network.CurrentTrader.Revision, Is.EqualTo(1));
        Assert.That(fixture.TargetPlayer.Account.Balance, Is.EqualTo(1000));
    }

    [Test]
    public void ObserverCannotOvertakePendingAggregateAndLatestViewAppliesAfterConfirmation()
    {
        using var fixture = new Fixture();
        using (var baseline = fixture.State(1, 0, 1000, 0, 100, 5000)) fixture.Apply(baseline);
        typeof(NetworkManager).GetField("_pendingTrade", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(fixture.Network, 7L);
        using (var observer = fixture.Observer(1, 2, 97, 5060)) fixture.Observe(observer);
        Assert.That(fixture.Network.CurrentTrader!.Revision, Is.Zero);
        Assert.That(fixture.Source.ItemStore.CreateItems(fixture.SourcePlayer.InventoryController!.ItemContainer,
            "iron_ore", 2), Is.EqualTo(InventoryResult.Success));
        using (var confirmation = fixture.State(1, 1, 960, 1, 98, 5040)) fixture.Apply(confirmation, 7);
        Assert.That(fixture.Network.TradePending, Is.False);
        Assert.That(fixture.TargetPlayer.Account!.Balance, Is.EqualTo(960));
        Assert.That(fixture.TargetPlayer.InventoryController!.InventorySnapshot.Occupied[0].Entity.Count, Is.EqualTo(2));
        Assert.That(fixture.Network.CurrentTrader!.Revision, Is.EqualTo(2));
        Assert.That(fixture.Network.CurrentTrader.Stock[0], Is.EqualTo(97));
    }

    [Test]
    public void ObserverCannotDuplicateAnItemAlreadyInCargoOrOpenAClosedView()
    {
        using var fixture = new Fixture();
        Assert.That(fixture.Source.ItemStore.CreateItems(fixture.SourcePlayer.InventoryController!.ItemContainer,
            "iron_ore", 2), Is.EqualTo(InventoryResult.Success));
        using (var baseline = fixture.State(1, 0, 1000, 0, 100, 5000)) fixture.Apply(baseline);
        using var observer = fixture.Observer(1, 1, 99, 5020);
        observer[TradeStateCodec.Slots].AsGodotArray()[0].AsGodotArray()[0] =
            (long)fixture.TargetPlayer.InventoryController!.InventorySnapshot.Occupied[0].Entity.Id.Value;
        fixture.Observe(observer);
        Assert.That(fixture.Network.CurrentTrader!.Revision, Is.Zero);
        typeof(NetworkManager).GetProperty(nameof(NetworkManager.CurrentTrader))!.SetValue(fixture.Network, null);
        fixture.Observe(observer);
        Assert.That(fixture.Network.CurrentTrader, Is.Null);
    }

    [TestCase(101L)]
    [TestCase(150L)]
    public void AggregateAcceptsStockAboveRestockTarget(long stock)
    {
        using var fixture = new Fixture();
        using (var baseline = fixture.State(1, 0, 1000, 0, 100, 5000)) fixture.Apply(baseline);
        using (var sale = fixture.State(1, 1, 1014, 1, stock, 4986)) fixture.Apply(sale);
        Assert.That(fixture.Network.CurrentTrader!.Stock[0], Is.EqualTo(stock));
        Assert.That(fixture.Network.CurrentTrader.RestockTarget, Is.EqualTo(100));
        Assert.That(fixture.TargetPlayer.Account!.Balance, Is.EqualTo(1014));
        using (var invalid = fixture.State(1, 2, 1028, 2, 100, 4972))
        {
            invalid[TradeStateCodec.Slots].AsGodotArray()[0].AsGodotArray()[2] = -1;
            fixture.Apply(invalid);
        }
        Assert.That(fixture.Network.CurrentTrader.Stock[0], Is.EqualTo(stock));
        Assert.That(fixture.TargetPlayer.Account.Balance, Is.EqualTo(1014));
    }

    [Test]
    public void AggregatePublishesFinalCargoWalletAndTraderTogetherAndIgnoresDelayedState()
    {
        using var fixture = new Fixture();
        using (var baseline = fixture.State(1, 0, 1000, 0, 100, 5000)) fixture.Apply(baseline);
        Assert.That(fixture.Network.CurrentTrader, Is.Not.Null);
        Assert.That(fixture.Source.ItemStore.CreateItems(fixture.SourcePlayer.InventoryController!.ItemContainer,
            "iron_ore", 2), Is.EqualTo(InventoryResult.Success));
        var observed = 0;
        fixture.TargetPlayer.InventoryController!.Changed += _ =>
        {
            observed++;
            Assert.That(fixture.TargetPlayer.Account!.Balance, Is.EqualTo(960));
            Assert.That(fixture.Network.CurrentTrader!.Stock[0], Is.EqualTo(98));
        };
        using (var trade = fixture.State(1, 1, 960, 1, 98, 5040)) fixture.Apply(trade);
        Assert.That(observed, Is.GreaterThan(0));
        Assert.That(fixture.TargetPlayer.InventoryController.InventorySnapshot.Occupied[0].Entity.Count, Is.EqualTo(2));
        using (var renewed = fixture.State(2, 1, 960, 1, 98, 5040)) fixture.Apply(renewed);
        using (var delayed = fixture.State(1, 1, 960, 1, 98, 5040)) fixture.Apply(delayed);
        Assert.That(fixture.Network.CurrentTrader!.Token, Is.EqualTo(2));
    }

    [Test]
    public void ConflictingOrIncompleteAggregateCannotInstallWalletOrTraderChanges()
    {
        using var fixture = new Fixture();
        using (var baseline = fixture.State(1, 0, 1000, 0, 100, 5000)) fixture.Apply(baseline);
        using (var conflict = fixture.State(1, 0, 900, 1, 99, 5020)) fixture.Apply(conflict);
        Assert.That(fixture.TargetPlayer.Account!.Balance, Is.EqualTo(1000));
        Assert.That(fixture.Network.CurrentTrader!.Stock[0], Is.EqualTo(100));
        using (var malformed = fixture.State(1, 1, 900, 1, 99, 5020))
        {
            malformed[10].AsGodotArray()[7] = new Array();
            fixture.Apply(malformed);
        }
        Assert.That(fixture.TargetPlayer.Account.Balance, Is.EqualTo(1000));
        Assert.That(fixture.Network.CurrentTrader.Revision, Is.Zero);
        Assert.That(fixture.TargetPlayer.InventoryController!.InventorySnapshot.Occupied, Is.Empty);
        Assert.That(fixture.Source.ItemStore.CreateItems(fixture.SourcePlayer.InventoryController!.ItemContainer,
            "iron_ore", 2), Is.EqualTo(InventoryResult.Success));
        using (var unknownItem = fixture.State(1, 1, 900, 1, 99, 5020))
        {
            unknownItem[10].AsGodotArray()[7].AsGodotArray()[0].AsGodotArray()[1] = int.MaxValue;
            fixture.Apply(unknownItem);
        }
        Assert.That(fixture.TargetPlayer.Account.Balance, Is.EqualTo(1000));
        Assert.That(fixture.Network.CurrentTrader.Revision, Is.Zero);
        Assert.That(fixture.TargetPlayer.InventoryController.InventorySnapshot.Occupied, Is.Empty);
    }

    [Test]
    public void WholeStackIdentityMovesFromVendorToCargoInOneAggregate()
    {
        using var fixture = new Fixture();
        using var baseline = fixture.State(1, 0, 1000, 0, 100, 5000);
        var identity = baseline[TradeStateCodec.Slots].AsGodotArray()[0].AsGodotArray()[0].AsInt64();
        fixture.Apply(baseline);
        Assert.That(fixture.Source.ItemStore.CreateItems(fixture.SourcePlayer.InventoryController!.ItemContainer,
            "iron_ore", 25), Is.EqualTo(InventoryResult.Success));
        using var purchase = fixture.State(1, 1, 500, 1, 100, 5500);
        purchase[TradeStateCodec.Slots].AsGodotArray()[0] = new Array();
        purchase[TradeStateCodec.Items].AsGodotArray()[7].AsGodotArray()[0].AsGodotArray()[0] = identity;
        fixture.Apply(purchase);
        Assert.That(fixture.Network.CurrentTrader!.Stock[0], Is.EqualTo(75));
        Assert.That(fixture.Network.CurrentTrader.InventorySnapshot.Slots[0], Is.Null);
        var cargo = fixture.TargetPlayer.InventoryController!.InventorySnapshot.Occupied[0].Entity;
        Assert.That(cargo.Id.Value, Is.EqualTo((ulong)identity));
        Assert.That(cargo.Count, Is.EqualTo(25));
        Assert.That(fixture.TargetPlayer.Account!.Balance, Is.EqualTo(500));
    }

    [Test]
    public void SameRevisionCannotChangeVendorStackIdentityEvenWhenTotalsMatch()
    {
        using var fixture = new Fixture();
        using (var baseline = fixture.State(1, 0, 1000, 0, 100, 5000)) fixture.Apply(baseline);
        var identity = fixture.Network.CurrentTrader!.InventorySnapshot.Slots[0]!.Id;
        using var conflicting = fixture.State(1, 0, 1014, 1, 100, 5000);
        conflicting[TradeStateCodec.Slots].AsGodotArray()[0].AsGodotArray()[0] = (long)ItemEntityId.Create().Value;
        fixture.Apply(conflicting);
        Assert.That(fixture.Network.CurrentTrader.InventorySnapshot.Slots[0]!.Id, Is.EqualTo(identity));
        Assert.That(fixture.TargetPlayer.Account!.Balance, Is.EqualTo(1000));
    }

    [TestCase("oversized")]
    [TestCase("duplicate")]
    [TestCase("unknown")]
    [TestCase("cargo-overlap")]
    public void MalformedVendorStacksCannotInstallAggregate(string malformed)
    {
        using var fixture = new Fixture();
        using (var baseline = fixture.State(1, 0, 1000, 0, 100, 5000)) fixture.Apply(baseline);
        Assert.That(fixture.Source.ItemStore.CreateItems(fixture.SourcePlayer.InventoryController!.ItemContainer,
            "iron_ore", 2), Is.EqualTo(InventoryResult.Success));
        using var state = fixture.State(1, 1, 900, 1, 99, 5020);
        using var slots = state[TradeStateCodec.Slots].AsGodotArray();
        using var first = slots[0].AsGodotArray();
        if (malformed == "oversized") first[2] = 26;
        else if (malformed == "duplicate") slots[1].AsGodotArray()[0] = first[0];
        else if (malformed == "unknown") first[1] = int.MaxValue;
        else first[0] = (long)fixture.SourcePlayer.InventoryController.InventorySnapshot.Occupied[0].Entity.Id.Value;
        fixture.Apply(state);
        Assert.That(fixture.Network.CurrentTrader!.Revision, Is.Zero);
        Assert.That(fixture.Network.CurrentTrader.InventorySnapshot.Occupied.Count, Is.EqualTo(4));
        Assert.That(fixture.TargetPlayer.Account!.Balance, Is.EqualTo(1000));
        Assert.That(fixture.TargetPlayer.InventoryController!.InventorySnapshot.Occupied, Is.Empty);
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly GameWorld Source = new() { AuthoritativeItems = true };
        internal readonly GameWorld Target = new();
        internal readonly NetworkManager Network;
        internal PlayerSession SourcePlayer => Source.Players[2];
        internal PlayerSession TargetPlayer => Target.Players[2];
        private readonly int _definition;
        private readonly ItemEntityId[] _stockIds = new ItemEntityId[InventoryController.InitialCapacity];

        internal Fixture()
        {
            for (var index = 0; index < _stockIds.Length; index++) _stockIds[index] = ItemEntityId.Create();
            var record = new ShipSpawnRecord(2, Guid.NewGuid().ToString("N"), "fighter", Vector2.Zero, 0, Vector2.Zero);
            Source.Spawn(record); Target.Spawn(record); Target.BindLocalPeer(2);
            TargetPlayer.Account = new CurrencyAccount(1, 1000);
            var station = new SpaceStationInstance(1, 0, 0, Vector2.Zero,
                GameplayDefinitions.Current.SpaceStations.GetById("trading_station"), 0);
            var docking = new StationDockingState(1, 1, 1, 0, StationDockingPhase.Docked, 3000, 0,
                Vector2.Zero, TargetPlayer.ControlGeneration);
            TargetPlayer.ControlledShip!.InstallDockingState(docking, station);
            Network = new NetworkManager { GameWorld = Target };
            typeof(NetworkManager).GetField("_tradingOpenGeneration", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Network, 1L);
            typeof(NetworkManager).GetField("_tradingOpenStation", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Network, 1L);
            var map = (Dictionary<int, string>)typeof(NetworkManager).GetField("_weaponEntityNames",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Network)!;
            map.Add(1, record.EntityId);
            for (var i = 0; i < GameplayDefinitions.Current.Items.All.Count; i++)
                if (GameplayDefinitions.Current.Items.All[i].Id == "iron_ore") { _definition = i; break; }
        }

        internal Array State(long token, long revision, long wallet, long walletRevision, long stock, long traderBalance)
        {
            var items = StationItemCodec.EncodeItems(SourcePlayer, 1);
            using var stacks = new Array();
            var limit = GameplayDefinitions.Current.Items.All[_definition].StackLimit;
            for (var index = 0; index < InventoryController.InitialCapacity; index++)
            {
                var count = (int)Math.Min(stock, limit);
                using var stack = count == 0 ? new Array() : new Array { (long)_stockIds[index].Value, _definition, count };
                stacks.Add(stack);
                stock -= count;
            }
            return new Array { 1L, token, revision, traderBalance, 100L, new Array { _definition },
                stacks, 1L, wallet, walletRevision, items, 1L };
        }

        internal Array Observer(long token, long revision, long stock, long balance)
        {
            var state = State(token, revision, 1000, 0, stock, balance);
            state.Resize(TradeStateCodec.ViewCount);
            return state;
        }

        internal void Observe(Array state) => typeof(NetworkManager).GetMethod("ApplyTraderView",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Network, [state]);

        internal void Apply(Array state, long request = 0) => typeof(NetworkManager).GetMethod("ApplyTradingState",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Network, [request, "", state, false]);

        public void Dispose()
        {
            Network.Free(); Source.Clear(); Target.Clear(); Source.Free(); Target.Free();
        }
    }
}
