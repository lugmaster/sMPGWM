using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class SpaceStationLifecycleTests
{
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
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            for (var tick = 60; tick < 660; tick++) world.StepSpaceStations(new SimulationStep(tick));
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            elapsed.Stop();
            TestContext.Out.WriteLine($"10 players, {world.SpaceStations.Count} stations, 600 steps: {elapsed.Elapsed.TotalMilliseconds:F3} ms; {allocated} managed bytes.");
            Assert.That(allocated, Is.Zero);
            Assert.That(elapsed.Elapsed.TotalSeconds, Is.LessThan(10));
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
            Assert.That(station.Runtime.Shield, Is.EqualTo(400).Within(.00001));
            world.StepSpaceStations(new SimulationStep(600));
            Assert.That(station.Runtime.Shield, Is.EqualTo(400).Within(.00001));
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
