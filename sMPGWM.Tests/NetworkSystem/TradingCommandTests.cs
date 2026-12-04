using System.Reflection;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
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
        Assert.That(network.RequestTrade(resource, 2, true), Is.True);
        Assert.That(player.Account.Balance, Is.EqualTo(startingBalance));
        network.GameplaySimulation.Step(++tick, _ => true, (_, _, _) => { });
        Assert.That(network.TradePending, Is.False);
        Assert.That(network.TradeFeedback, Is.EqualTo("Trade completed."));
        Assert.That(player.Account.Balance, Is.LessThan(startingBalance));
        Assert.That(trader.Stock[0], Is.EqualTo(startingStock - 2));
        var afterBuy = player.Account.Balance;
        Assert.That(network.RequestTrade(resource, 1, false), Is.True);
        network.GameplaySimulation.Step(++tick, _ => true, (_, _, _) => { });
        Assert.That(player.Account.Balance, Is.GreaterThan(afterBuy));
        Assert.That(trader.Stock[0], Is.EqualTo(startingStock - 1));
        var view = network.CurrentTrader!;
        var command = new TradeCommand(network.SynchronizationCoordinator!.SessionWireIdentity,
            network.GetWeaponEntityIndex(ship.EntityId), player.ControlGeneration, view.Token, 3,
            true, station.Id, resource, 1, player.Account.Revision, ship.InventorySyncRevision, view.Revision);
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
        var command = new TradeCommand("epoch", 1, 1, 1, 1, true, 1, 0, 3, 0, 0, 0);
        using var encoded = TradeCommandCodec.Encode(command);
        Assert.That(TradeCommandCodec.TryDecode(encoded, out var decoded), Is.True);
        Assert.That(decoded, Is.EqualTo(command));
        foreach (var field in new[] { TradeCommandCodec.Quantity, TradeCommandCodec.Station, TradeCommandCodec.Request })
        {
            using var invalid = encoded.Duplicate(); invalid[field] = 0;
            Assert.That(TradeCommandCodec.TryDecode(invalid, out _), Is.False);
        }
        using var oversized = encoded.Duplicate(); oversized[TradeCommandCodec.Definition] = long.MaxValue;
        Assert.That(TradeCommandCodec.TryDecode(oversized, out _), Is.False);
    }

    private static void Deliver(NetworkManager network, Array payload) =>
        typeof(NetworkManager).GetMethod("HandleTrade", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(network, [1, payload]);
}
