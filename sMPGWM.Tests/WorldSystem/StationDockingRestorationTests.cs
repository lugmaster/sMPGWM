using Godot;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class StationDockingRestorationTests
{
    [Test]
    public void RestoredFeeAndWalletAreIndependentOfLaterPayments()
    {
        var source = CreateSource(out var ship);
        var target = new GameWorld { AuthoritativeItems = true };
        try
        {
            source.Loadout = new StartLoadout();
            source.EnrollPlayer(1, "local-host");
            var wallet = source.Players[1].Account!;
            var balance = wallet.Balance;
            var station = source.SpaceStations[0];
            for (var i = 0; i <= station.Definition.ToleratedHits; i++)
                source.DamageSpaceStation(station.Id, DamageRequest.Neutral(1), 0, wallet.RuntimeId);
            var saved = source.CaptureState(1200, 0);
            Assert.That(source.PayLandingFine(ship, station.Id), Is.EqualTo(StationDockingResult.FinePaid));
            target.RestoreState(saved);
            target.EnrollPlayer(1, "local-host");
            var owner = target.Players[1];
            Assert.That(owner.Account!.Balance, Is.EqualTo(balance));
            Assert.That(target.RequestLandingPermission(owner.ControlledShip!, station.Id, 1200), Is.EqualTo(StationDockingResult.FineDue));
            Assert.That(target.PayLandingFine(owner.ControlledShip!, station.Id), Is.EqualTo(StationDockingResult.FinePaid));
            Assert.That(owner.Account.Balance, Is.EqualTo(balance - station.Definition.LandingFine));
        }
        finally { target.Clear(); target.Free(); source.Clear(); source.Free(); }
    }

    [Test]
    public void RestoredPermissionKeepsOriginalDeadlineAndIdentity()
    {
        var source = CreateSource(out var ship);
        var target = new GameWorld { AuthoritativeItems = true };
        try
        {
            var original = ship.Docking;
            target.RestoreState(source.CaptureState(1200, 0));
            var restored = target.Players[1].ControlledShip!;
            Assert.That(restored.Docking, Is.EqualTo(original));
            target.StepStationDocking(new SimulationStep(2999));
            Assert.That(restored.Docking.HasPermission, Is.True);
            target.StepStationDocking(new SimulationStep(3000));
            Assert.That(restored.Docking.HasPermission, Is.False);
            Assert.That(target.RequestLandingPermission(restored, original.StationId, 3000), Is.EqualTo(StationDockingResult.Granted));
            Assert.That(restored.Docking.ReservationId, Is.GreaterThan(original.ReservationId));
            Assert.That(restored.Docking.PermissionExpiresTick, Is.EqualTo(6000));
        }
        finally { target.Clear(); target.Free(); source.Clear(); source.Free(); }
    }

    [TestCase(6)]
    [TestCase(15)]
    public void LandingAndDockedShipsRestoreTheirHubAndControlLock(int captureTick)
    {
        var source = CreateSource(out var ship);
        var target = new GameWorld { AuthoritativeItems = true };
        try
        {
            var station = source.SpaceStations[0];
            var hub = station.GetHubPosition(ship.Docking.HubIndex);
            ship.GlobalPosition = hub + new Vector2(20, 0);
            Assert.That(source.TryLand(ship, 0), Is.EqualTo(StationDockingResult.Landed));
            source.StepStationDocking(new SimulationStep(captureTick));
            var capturedPosition = ship.GlobalPosition;
            target.RestoreState(source.CaptureState(captureTick, 0));
            var restored = target.Players[1].ControlledShip!;
            Assert.That(restored.Docking, Is.EqualTo(ship.Docking));
            Assert.That(restored.GlobalPosition, Is.EqualTo(capturedPosition));
            Assert.That(restored.ShipRuntime.DockingControlsLocked, Is.True);
            target.StepStationDocking(new SimulationStep(15));
            Assert.That(restored.Docking.IsDocked, Is.True);
            Assert.That(restored.GlobalPosition, Is.EqualTo(hub));
            Assert.That(restored.ShipRuntime.StationProtectionAvailable, Is.True);
            target.StepStationDocking(new SimulationStep(3001));
            Assert.That(restored.Docking.IsDocked, Is.True);
        }
        finally { target.Clear(); target.Free(); source.Clear(); source.Free(); }
    }

    [TestCase("station")]
    [TestCase("expired")]
    [TestCase("generation")]
    public void InvalidRestoredRelationshipReleasesShipWithoutResettingIdentity(string invalid)
    {
        var source = CreateSource(out var ship);
        var target = new GameWorld { AuthoritativeItems = true };
        try
        {
            var saved = source.CaptureState(1200, 0);
            var docking = ship.Docking;
            if (invalid == "station") docking = docking with { StationId = long.MaxValue - 1 };
            if (invalid == "expired") docking = docking with { PermissionExpiresTick = 1200 };
            if (invalid == "generation") docking = docking with { ControlGeneration = docking.ControlGeneration + 1 };
            var changed = new RestoredWorldState(saved.CompletedTick, saved.AbilitySequence, saved.NextSpawnIndex,
                [saved.Ships[0] with { Docking = docking }], saved.Players, spaceStations: saved.SpaceStations)
                { Universe = saved.Universe };
            target.RestoreState(changed);
            var restored = target.Players[1].ControlledShip!;
            Assert.That(restored.Docking.HasPermission, Is.False);
            Assert.That(restored.ShipRuntime.DockingControlsLocked, Is.False);
            Assert.That(restored.Docking.ReservationId, Is.EqualTo(docking.ReservationId));
        }
        finally { target.Clear(); target.Free(); source.Clear(); source.Free(); }
    }

    [Test]
    public void DuplicateRestoredHubIsReleasedBeforePublishingShips()
    {
        var source = CreateSource(out var ship);
        var target = new GameWorld { AuthoritativeItems = true };
        try
        {
            source.Spawn(new ShipSpawnRecord(2, Guid.NewGuid().ToString("N"), "fighter",
                ship.GlobalPosition + new Vector2(100, 0), 0, Vector2.Zero));
            var saved = source.CaptureState(1200, 0);
            var duplicate = ship.Docking with { ControlGeneration = source.Players[2].ControlGeneration };
            var changed = new RestoredWorldState(saved.CompletedTick, saved.AbilitySequence, saved.NextSpawnIndex,
                [saved.Ships[0], saved.Ships[1] with { Docking = duplicate }], saved.Players, spaceStations: saved.SpaceStations)
                { Universe = saved.Universe };
            target.EntitySpawned += _ => Assert.That(target.Players[2].ControlledShip!.Docking.HasPermission, Is.False);
            target.RestoreState(changed);
            Assert.That(target.Players[1].ControlledShip!.Docking.HasPermission, Is.True);
            Assert.That(target.Players[2].ControlledShip!.Docking.HasPermission, Is.False);
        }
        finally { target.Clear(); target.Free(); source.Clear(); source.Free(); }
    }

    private static GameWorld CreateSource(out ShipController ship)
    {
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            TestSessionContext.InstallStations(world);
            var station = world.SpaceStations[0];
            world.Spawn(new ShipSpawnRecord(1, Guid.NewGuid().ToString("N"), "fighter",
                station.Position + new Vector2(400, 0), 0, Vector2.Zero));
            world.StepSpaceStations(new SimulationStep(0));
            ship = world.Players[1].ControlledShip!;
            Assert.That(ship.ShipRuntime.TryToggleWeaponSystems(0), Is.True);
            Assert.That(world.RequestLandingPermission(ship, station.Id, 0), Is.EqualTo(StationDockingResult.Granted));
            return world;
        }
        catch { world.Clear(); world.Free(); throw; }
    }
}
