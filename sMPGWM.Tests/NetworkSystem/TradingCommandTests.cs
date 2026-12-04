using System.Reflection;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Tests.Support;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class TradingCommandTests
{
    [Test]
    public void QueuedHostPurchaseSaleReplayAndLiftoffUseAuthoritativePath()
    {
        using var context = new TestSessionContext();
        var world = context.GameWorld;
        var network = context.GameSession.NetworkManager;
        world.EnrollPlayer(1, "test:trading-host");
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var player = world.Players[1];
        var ship = player.ControlledShip!;
        var station = world.SpaceStations[0];
        foreach (var candidate in world.SpaceStations)
            if (world.Traders[candidate.Id].Catalogue.Count > 0) { station = candidate; break; }
        var trader = world.Traders[station.Id];
        Assert.That(trader.Catalogue, Is.Not.Empty);
        ship.GlobalPosition = station.Position;
        Assert.That(network.RequestStationPermission(station.Id), Is.True);
        ship.GlobalPosition = station.Position + station.Definition.HubPoints[ship.Docking.HubIndex];
        Assert.That(network.RequestStationLanding(), Is.True);
        var tick = ship.Docking.LandingStartTick + StationDockingRules.LandingDurationTicks;
        world.StepStationDocking(new(tick));
        network.OpenTrading(station.Id);
        Assert.That(network.CurrentTrader, Is.Not.Null);
        var resource = trader.Catalogue[0];
        var startingBalance = player.Account!.Balance;
        var startingStock = trader.Stock[0];
        Assert.That(network.RequestTrade(resource, Find(trader.Inventory.InventorySnapshot, resource).Id, 2, true), Is.True);
        Assert.That(player.Account.Balance, Is.EqualTo(startingBalance));
        network.GameplaySimulation.Step(++tick, _ => true, (_, _, _) => { });
        Assert.That(network.TradePending, Is.False);
        Assert.That(network.TradeFeedback, Is.EqualTo("Trade completed."));
        Assert.That(player.Account.Balance, Is.LessThan(startingBalance));
        Assert.That(trader.Stock[0], Is.EqualTo(startingStock - 2));
        var afterBuy = player.Account.Balance;
        Assert.That(network.RequestTrade(resource, Find(ship.InventoryController.InventorySnapshot, resource).Id, 1, false), Is.True);
        network.GameplaySimulation.Step(++tick, _ => true, (_, _, _) => { });
        Assert.That(player.Account.Balance, Is.GreaterThan(afterBuy));
        Assert.That(trader.Stock[0], Is.EqualTo(startingStock - 1));
        var view = network.CurrentTrader!;
        var command = new TradeCommand(network.SynchronizationCoordinator!.SessionWireIdentity,
            network.GetWeaponEntityIndex(ship.EntityId), player.ControlGeneration, view.Token, 3,
            TradeAction.Purchase, station.Id, resource, (long)Find(trader.Inventory.InventorySnapshot, resource).Id.Value, 1,
            player.Account.Revision, ship.InventorySyncRevision, view.Revision, -1, 0);
        using var payload = TradeCommandCodec.Encode(command);
        Deliver(network, payload);
        network.GameplaySimulation.Step(++tick, _ => true, (_, _, _) => { });
        var balance = player.Account.Balance;
        var stock = trader.Stock[0];
        Deliver(network, payload);
        network.GameplaySimulation.Step(++tick, _ => true, (_, _, _) => { });
        Assert.That(player.Account.Balance, Is.EqualTo(balance));
        Assert.That(trader.Stock[0], Is.EqualTo(stock));
        using var changed = TradeCommandCodec.Encode(command with { Quantity = 2 });
        Deliver(network, changed);
        network.GameplaySimulation.Step(++tick, _ => true, (_, _, _) => { });
        Assert.That(player.Account.Balance, Is.EqualTo(balance));
        using var departure = TradeCommandCodec.Encode(command with { Request = 4, AccountRevision = player.Account.Revision,
            InventoryRevision = ship.InventorySyncRevision, TraderRevision = trader.Revision });
        Deliver(network, departure);
        Assert.That(network.RequestStationLiftoff(), Is.True);
        network.GameplaySimulation.Step(++tick, _ => true, (_, _, _) => { });
        Assert.That(player.Account.Balance, Is.EqualTo(balance));
        Assert.That(trader.Stock[0], Is.EqualTo(stock));
        Assert.That(context.Failures, Is.Empty);
    }

    [Test]
    public void CommandCodecRejectsMalformedBoundsAndRetainsExactIdentity()
    {
        var command = new TradeCommand("epoch", 1, 1, 1, 1, TradeAction.Purchase, 1, 0, 1, 3, 0, 0, 0, -1, 0);
        using var encoded = TradeCommandCodec.Encode(command);
        Assert.That(TradeCommandCodec.TryDecode(encoded, out var decoded), Is.True);
        Assert.That(decoded, Is.EqualTo(command));
        foreach (var field in new[] { TradeCommandCodec.Quantity, TradeCommandCodec.Station, TradeCommandCodec.Request, TradeCommandCodec.SourceItem })
        {
            using var invalid = encoded.Duplicate(); invalid[field] = 0;
            Assert.That(TradeCommandCodec.TryDecode(invalid, out _), Is.False);
        }
        using var oversized = encoded.Duplicate(); oversized[TradeCommandCodec.Definition] = long.MaxValue;
        Assert.That(TradeCommandCodec.TryDecode(oversized, out _), Is.False);
    }

    [TestCase(TradeCommandCodec.SourceItem, -1L)]
    [TestCase(TradeCommandCodec.SourceItem, long.MaxValue)]
    [TestCase(TradeCommandCodec.Action, 3L)]
    [TestCase(TradeCommandCodec.DestinationSlot, -2L)]
    [TestCase(TradeCommandCodec.DestinationSlot, 4096L)]
    [TestCase(TradeCommandCodec.Quantity, 2147483648L)]
    [TestCase(TradeCommandCodec.TargetItem, 1L)]
    public void CommandCodecRejectsMalformedStackTransferFields(int field, long value)
    {
        var command = new TradeCommand("epoch", 1, 1, 1, 1, TradeAction.Purchase, 1, 0, 1, 3, 0, 0, 0, -1, 0);
        using var encoded = TradeCommandCodec.Encode(command);
        encoded[field] = value;
        Assert.That(TradeCommandCodec.TryDecode(encoded, out _), Is.False);
    }

    [Test]
    public void QueuedVendorSplitMovesOnlySelectedQuantityWithoutCurrencyAndRejectsStaleReplay()
    {
        using var context = new TestSessionContext();
        var world = context.GameWorld;
        var network = context.GameSession.NetworkManager;
        world.EnrollPlayer(1, "test:trading-split");
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var player = world.Players[1];
        var ship = player.ControlledShip!;
        var station = world.SpaceStations[0];
        foreach (var candidate in world.SpaceStations)
            if (world.Traders[candidate.Id].Catalogue.Count > 0) { station = candidate; break; }
        var trader = world.Traders[station.Id];
        ship.GlobalPosition = station.Position;
        Assert.That(network.RequestStationPermission(station.Id), Is.True);
        ship.GlobalPosition = station.Position + station.Definition.HubPoints[ship.Docking.HubIndex];
        Assert.That(network.RequestStationLanding(), Is.True);
        var tick = ship.Docking.LandingStartTick + StationDockingRules.LandingDurationTicks;
        world.StepStationDocking(new(tick));
        network.OpenTrading(station.Id);
        var snapshot = trader.Inventory.InventorySnapshot;
        var source = snapshot.Occupied[0];
        var destination = snapshot.EmptyAddresses[0];
        var quantity = source.Entity.Count / 2;
        Assert.That(quantity, Is.GreaterThan(0));
        var balance = player.Account!.Balance;
        var traderBalance = trader.Account.Balance;
        var before = trader.Revision;
        Assert.That(network.RequestTraderTransfer(source.Entity.Id, destination, null, quantity), Is.True);
        network.GameplaySimulation.Step(++tick, _ => true, (_, _, _) => { });
        Assert.That(network.TradePending, Is.False);
        Assert.That(trader.Inventory.InventorySnapshot.Slots[source.Address]!.Count, Is.EqualTo(source.Entity.Count - quantity));
        Assert.That(trader.Inventory.InventorySnapshot.Slots[destination]!.Count, Is.EqualTo(quantity));
        Assert.That(trader.Inventory.InventorySnapshot.Slots[destination]!.Id, Is.Not.EqualTo(source.Entity.Id));
        Assert.That(player.Account.Balance, Is.EqualTo(balance));
        Assert.That(trader.Account.Balance, Is.EqualTo(traderBalance));
        Assert.That(trader.Revision, Is.EqualTo(before + 1));
        Assert.That(network.CurrentTrader!.InventorySnapshot.Slots[destination]!.Count, Is.EqualTo(quantity));
        var stale = new TradeCommand(network.SynchronizationCoordinator!.SessionWireIdentity,
            network.GetWeaponEntityIndex(ship.EntityId), player.ControlGeneration, network.CurrentTrader.Token, 2,
            TradeAction.RearrangeTrader, station.Id, trader.Catalogue[0], (long)source.Entity.Id.Value, quantity,
            player.Account.Revision, ship.InventorySyncRevision, before, destination, 0);
        using var payload = TradeCommandCodec.Encode(stale);
        Deliver(network, payload);
        network.GameplaySimulation.Step(++tick, _ => true, (_, _, _) => { });
        Assert.That(trader.Revision, Is.EqualTo(before + 1));
        Assert.That(network.TradeFeedback, Is.EqualTo("StaleState"));
        Assert.That(context.Failures, Is.Empty);
    }

    private static ItemEntity Find(InventorySnapshot snapshot, int definition)
    {
        var id = GameplayDefinitions.Current.Items.All[definition].Id;
        foreach (var entry in snapshot.Occupied) if (entry.Entity.DefinitionId == id) return entry.Entity;
        throw new AssertionException("Missing resource stack.");
    }

    private static void Deliver(NetworkManager network, Array payload) =>
        typeof(NetworkManager).GetMethod("HandleTrade", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(network, [1, payload]);
}
