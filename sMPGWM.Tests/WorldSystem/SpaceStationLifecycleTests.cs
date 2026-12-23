using Godot;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class SpaceStationLifecycleTests
{
    [Test]
    public void PirateStationRechargesWithoutIssuingLandingClearanceOrFines()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        try
        {
            TestWorldContext.InstallPirateStations(world, 1);
            var station = world.SpaceStations[0];
            var definition = station.Definition;
            Assert.That(station.Runtime.TrySpendEnergy(definition.EnergyStorage), Is.True);
            var revision = station.Revision;
            world.EnrollPlayer(1, "attacker");
            world.Spawn(new ShipSpawnRecord(1, Guid.NewGuid().ToString("N"), "fighter",
                station.Position + new Vector2(400, 0), 0, Vector2.Zero));
            var player = world.Players[1];
            var ship = player.ControlledShip!;
            var account = player.Account!;
            world.StepSpaceStations(new SimulationStep(60));
            Assert.That(station.Active, Is.True);
            Assert.That(station.Runtime.Energy, Is.Positive);
            Assert.That(station.Revision, Is.GreaterThan(revision));
            var warned = false;
            world.StationCeaseFire += (_, _) => warned = true;
            for (var hit = 0; hit <= definition.ToleratedHits; hit++)
                world.DamageSpaceStation(station.Id, DamageRequest.Neutral(1), 1, account.RuntimeId);
            Assert.That(station.Runtime.Shield, Is.LessThan(definition.ShieldCapacity));
            Assert.That(warned, Is.False);
            Assert.That(world.RequestLandingPermission(ship, station.Id, 60), Is.EqualTo(StationDockingResult.InvalidState));
            Assert.That(world.PayLandingFine(ship, station.Id), Is.EqualTo(StationDockingResult.InvalidState));
            Assert.That(ship.Docking.HasPermission, Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void TenPlayerStationSteppingDoesNotAllocateRecurringManagedMemory()
    {
        SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            world.InstallUniverse(UniverseGenerator.GenerateDefault());
            world.GenerateSpaceStations();
            var origin = world.SpaceStations[0].Position + new Vector2(400, 0);
            for (var peer = 1; peer <= 10; peer++)
                world.Spawn(new ShipSpawnRecord(peer, Guid.NewGuid().ToString("N"), "fighter",
                    origin + new Vector2(peer * 150, 0), 0, Vector2.Zero));
            for (var tick = 0; tick < 60; tick++) world.StepSpaceStations(new SimulationStep(tick));
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            for (var tick = 60; tick < 660; tick++) world.StepSpaceStations(new SimulationStep(tick));
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Assert.That(allocated, Is.Zero);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void AnyPlayersCacheKeepsStationActiveAndReactivationCatchesUpOnce()
    {
        SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            world.InstallUniverse(UniverseGenerator.GenerateDefault());
            world.GenerateSpaceStations();
            Assert.That(world.SpaceStations, Is.Not.Empty);
            foreach (var generated in world.SpaceStations)
                Assert.That(generated.Runtime.Energy, Is.EqualTo(generated.Definition.EnergyStorage).And.Positive);
            var station = world.SpaceStations[0];
            var nearby = station.Position + new Vector2(400, 0);
            world.Spawn(new ShipSpawnRecord(1, Guid.NewGuid().ToString("N"), "fighter", nearby, 0, Vector2.Zero));
            world.Spawn(new ShipSpawnRecord(2, Guid.NewGuid().ToString("N"), "fighter", nearby + new Vector2(200, 0), 0, Vector2.Zero));
            world.StepSpaceStations(new SimulationStep(0));
            Assert.That(station.Active, Is.True);
            world.DamageSpaceStation(station.Id, 1200, 0);
            world.Players[1].ControlledShip!.Position = station.Position + new Vector2(100000, 0);
            world.StepSpaceStations(new SimulationStep(1));
            Assert.That(station.Active, Is.True);
            world.Players[2].ControlledShip!.Position = station.Position + new Vector2(100000, 1000);
            world.StepSpaceStations(new SimulationStep(2));
            Assert.That(station.Active, Is.False);
            var frozenHealth = station.Runtime.Health;
            world.StepSpaceStations(new SimulationStep(300));
            Assert.That(station.Runtime.Health, Is.EqualTo(frozenHealth));
            world.Players[1].ControlledShip!.Position = nearby;
            world.StepSpaceStations(new SimulationStep(600));
            Assert.That(station.Active, Is.True);
            Assert.That(station.Runtime.Health, Is.EqualTo(1500));
            var recovered = 121 * SimulationTiming.DeltaSeconds * station.Definition.ShieldRecoveryPerSecond;
            Assert.That(station.Runtime.Shield, Is.EqualTo(recovered).Within(.00001));
            Assert.That(station.Runtime.ShieldRecoveryRestored, Is.EqualTo(recovered).Within(.00001));
            world.StepSpaceStations(new SimulationStep(600));
            Assert.That(station.Runtime.Shield, Is.EqualTo(recovered).Within(.00001));
            world.DamageSpaceStation(station.Id, 2500, 10);
            Assert.That(station.Runtime.Destroyed, Is.True);
            Assert.That(station.Active, Is.False);
            world.StepSpaceStations(new SimulationStep(6000));
            Assert.That(station.Active, Is.False);
            Assert.That(station.Runtime.Health, Is.Zero);
            Assert.That(world.SpaceStations[0], Is.SameAs(station));
        }
        finally { world.Clear(); world.Free(); }
    }
}
