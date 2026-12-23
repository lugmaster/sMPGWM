using System.Reflection;
using Godot;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Tests.Support;
using Array = Godot.Collections.Array;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class StationCommandTests
{
    [Test]
    public void WarningReachesCommunicationsAndReplayedPaymentCannotClearANewFine()
    {
        using var context = new TestSessionContext();
        var world = context.GameWorld;
        var network = context.GameSession.NetworkManager;
        world.EnrollPlayer(1, "offender");
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var owner = world.Players[1];
        var ship = owner.ControlledShip!;
        var station = world.SpaceStations[0];
        var wallet = owner.Account!;
        var balance = wallet.Balance;
        ship.GlobalPosition = station.Position;
        world.StepSpaceStations(new SimulationStep(0));
        context.UiCanvas.SetNavigationEnabled(true);
        var comms = context.UiCanvas.GetNode<StationCommunications>("%PlayerHud/RadarAnchor/StationCommunications");
        var results = new List<StationDockingResult>();
        network.StationRequestFinished += results.Add;
        Attack();
        context.UiCanvas._Process(.1);
        Assert.That(comms.Visible, Is.True);
        Assert.That(comms.StationId, Is.EqualTo(station.Id));
        Assert.That(comms.GetNode<Label>("%Dialogue").Text, Does.Contain("Cease fire"));
        comms.SelectFirst();
        Assert.That(comms.Visible, Is.False);
        Assert.That(ship.ShipRuntime.TryToggleWeaponSystems(ship.ShipRuntime.AuthoritativeTick), Is.True);
        Assert.That(network.RequestStationPermission(station.Id), Is.True);
        Assert.That(wallet.Balance, Is.EqualTo(balance));
        Assert.That(network.PayStationFine(station.Id), Is.True);
        Assert.That(wallet.Balance, Is.EqualTo(balance - station.Definition.LandingFine));
        Attack();
        using var replay = new Array { network.SynchronizationCoordinator!.SessionWireIdentity,
            network.GetNetworkEntityIndex(ship.EntityId), owner.ControlGeneration, 2L, 3, station.Id };
        Deliver(network, replay);
        Assert.That(network.RequestStationPermission(station.Id), Is.True);
        Assert.That(wallet.Revision, Is.EqualTo(1));
        Assert.That(results, Is.EqualTo(new[] { StationDockingResult.FineDue, StationDockingResult.FinePaid,
            StationDockingResult.FineDue }));

        void Attack()
        {
            for (var i = 0; i <= station.Definition.ToleratedHits; i++)
                world.DamageSpaceStation(station.Id, DamageRequest.Neutral(1), 0, wallet.RuntimeId);
        }
    }

    [Test]
    public void HostCommandsReportConfirmedStateAndExpiryOnlyOnce()
    {
        using var context = new TestSessionContext();
        var world = context.GameWorld;
        var network = context.GameSession.NetworkManager;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.Players[1].ControlledShip!;
        var station = world.SpaceStations[0];
        ship.GlobalPosition = station.Position;
        var results = new List<StationDockingResult>();
        network.StationRequestFinished += results.Add;
        var expired = 0;
        network.StationPermissionExpired += (id, reservation) =>
        {
            Assert.That(id, Is.EqualTo(station.Id));
            Assert.That(reservation, Is.EqualTo(ship.Docking.ReservationId));
            Assert.That(ship.Docking.HasPermission, Is.False);
            expired++;
        };
        Assert.That(network.RequestStationPermission(station.Id), Is.True);
        Assert.That(ship.Docking.HasPermission, Is.False);
        Assert.That(ship.ShipRuntime.TryToggleWeaponSystems(ship.ShipRuntime.AuthoritativeTick), Is.True);
        Assert.That(network.RequestStationPermission(station.Id), Is.True);
        Assert.That(network.StationRequestPending, Is.False);
        Assert.That(ship.Docking.HasPermission, Is.True);
        Assert.That(ship.Docking.PermissionExpiresTick,
            Is.EqualTo(network.SynchronizationCoordinator!.CompletedTick + StationDockingRules.PermissionDurationTicks));
        ship.GlobalPosition = station.GetHubPosition(ship.Docking.HubIndex);
        Assert.That(network.RequestStationLanding(), Is.True);
        Assert.That(ship.Docking.Phase, Is.EqualTo(StationDockingPhase.Landing));
        Assert.That(ship.Docking.LandingStartTick, Is.EqualTo(network.SynchronizationCoordinator.CompletedTick));
        world.StepStationDocking(new SimulationStep(ship.Docking.LandingStartTick + StationDockingRules.LandingDurationTicks));
        ship.ShipRuntime.SetShieldCurrent(1);
        Assert.That(network.RequestStationLiftoff(), Is.True);
        Assert.That(ship.Docking.HasPermission, Is.False);
        Assert.That(network.RequestStationPermission(station.Id), Is.True);
        var deadline = ship.Docking.PermissionExpiresTick;
        world.StepStationDocking(new SimulationStep(deadline));
        world.StepStationDocking(new SimulationStep(deadline + 1));
        Assert.That(expired, Is.EqualTo(1));
        Assert.That(results, Is.EqualTo(new[] { StationDockingResult.WeaponsActive, StationDockingResult.Granted, StationDockingResult.Landed,
            StationDockingResult.LiftedOff, StationDockingResult.Granted }));
        Assert.That(context.Failures, Is.Empty);
    }

    [Test]
    public void WireCommandsRejectWrongSessionOwnerGenerationAndMalformedValues()
    {
        using var context = new TestSessionContext();
        var world = context.GameWorld;
        var network = context.GameSession.NetworkManager;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        world.ApproveSpawn(2, PlayerStartupData.Create());
        var owner = world.Players[1];
        var ship = owner.ControlledShip!;
        var other = world.Players[2].ControlledShip!;
        var station = world.SpaceStations[0];
        ship.GlobalPosition = station.Position;
        other.GlobalPosition = station.Position;
        Assert.That(ship.ShipRuntime.TryToggleWeaponSystems(ship.ShipRuntime.AuthoritativeTick), Is.True);
        using var valid = new Array { network.SynchronizationCoordinator!.SessionWireIdentity,
            network.GetNetworkEntityIndex(ship.EntityId), owner.ControlGeneration, 1L, 0, station.Id };
        using var wrongSession = valid.Duplicate();
        wrongSession[0] = "wrong";
        Deliver(network, wrongSession);
        using var wrongOwner = valid.Duplicate();
        wrongOwner[1] = network.GetNetworkEntityIndex(other.EntityId);
        Deliver(network, wrongOwner);
        using var wrongGeneration = valid.Duplicate();
        wrongGeneration[2] = owner.ControlGeneration + 1;
        Deliver(network, wrongGeneration);
        using var malformed = valid.Duplicate();
        malformed[4] = "permission";
        Deliver(network, malformed);
        Assert.That(ship.Docking.HasPermission, Is.False);
        Assert.That(other.Docking.HasPermission, Is.False);
        Deliver(network, valid);
        var confirmed = ship.Docking;
        Assert.That(confirmed.HasPermission, Is.True);
        Deliver(network, valid);
        Assert.That(ship.Docking, Is.EqualTo(confirmed));
        Assert.That(context.Failures, Is.Empty);
    }

    private static void Deliver(NetworkManager network, Array payload) =>
        typeof(NetworkManager).GetMethod("HandleStationCommand", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(network, [1, payload]);
}
