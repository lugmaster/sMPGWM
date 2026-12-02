using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class CelestialAreaSimulationTests
{
    private static readonly Vector2 Centre = new(10000, 10000);

    [Test]
    public void HullEntryExitAndOverlappingSourcesAreIndependent()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        var ship = world.Players[1].ControlledShip!;
        SetHull(ship);
        ship.GlobalPosition = Centre + new Vector2(110, 0);
        ship.ShipRuntime.SetShieldCurrent(0);
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(world, abilities,
            [new(1, Centre, 100, "sunExposure"), new(2, Centre + new Vector2(100, 0), 100, "sunExposure")]);
        var entered = new List<int>();
        var exited = new List<int>();
        areas.ShipEntered += (id, _) => entered.Add(id);
        areas.ShipExited += (id, _) => exited.Add(id);
        var before = ship.ShipRuntime.Health.Current;
        areas.Step(new(1));
        Assert.That(entered, Is.EquivalentTo(new[] { 1, 2 }));
        Assert.That(ship.ShipRuntime.Health.Current, Is.LessThan(before));
        var after = ship.ShipRuntime.Health.Current;
        areas.Step(new(1));
        Assert.That(entered.Count, Is.EqualTo(2));
        Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(after));
        ship.GlobalPosition = Centre + new Vector2(150, 0);
        areas.Step(new(2));
        Assert.That(exited, Is.EqualTo(new[] { 1 }));
        Assert.That(ship.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(1));
        Assert.That(ship.ShipRuntime.ActiveBehaviours[0].Source.Index, Is.EqualTo(2));
        ship.GlobalPosition = Centre + new Vector2(400, 0);
        areas.Step(new(3));
        Assert.That(exited, Is.EquivalentTo(new[] { 1, 2 }));
        Assert.That(ship.ShipRuntime.ActiveBehaviours, Is.Empty);
    }

    [Test]
    public void NewlySpawnedRemoteShipsAndAiTakeDamageAndReleaseOccupancy()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(world, abilities, [new(1, Centre, 100, "sunExposure")]);
        world.ApproveSpawn(2, new("fighter"));
        var remote = world.Players[2].ControlledShip!;
        remote.GlobalPosition = Centre;
        var ai = world.AgentSpawner.Spawn(new HostileSpawnRequest("alien_fighter", Centre, 0, 2, new AlienFighterLoadout()));
        remote.ShipRuntime.SetShieldCurrent(0);
        ai.ShipRuntime.SetShieldCurrent(0);
        var entered = 0;
        var exited = 0;
        areas.ShipEntered += (_, _) => entered++;
        areas.ShipExited += (_, _) => exited++;
        var remoteHealth = remote.ShipRuntime.Health.Current;
        var aiHealth = ai.ShipRuntime.Health.Current;
        areas.Step(new(1));
        Assert.That(entered, Is.EqualTo(2));
        Assert.That(remote.ShipRuntime.Health.Current, Is.LessThan(remoteHealth));
        Assert.That(ai.ShipRuntime.Health.Current, Is.LessThan(aiHealth));
        world.Despawn(2);
        Assert.That(exited, Is.EqualTo(1));
        Assert.That(areas.IsOccupied(1), Is.True);
        ai.ShipRuntime.SetHealthCurrent(0);
        areas.Step(new(2));
        Assert.That(exited, Is.EqualTo(2));
        Assert.That(areas.IsOccupied(1), Is.False);
        areas.Step(new(3));
        Assert.That(exited, Is.EqualTo(2));
    }

    [Test]
    public void RecycledAiIsTrackedOnceAfterRepublishing()
    {
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(world, abilities, [new(1, Centre, 100, "sunExposure")]);
        var ai = world.AgentSpawner.Spawn(new HostileSpawnRequest("alien_fighter", Centre, 0, 2, new AlienFighterLoadout()));
        var entered = 0;
        var exited = 0;
        areas.ShipEntered += (_, _) => entered++;
        areas.ShipExited += (_, _) => exited++;
        areas.Step(new(1));
        ai.ShipRuntime.SetHealthCurrent(0);
        world.InactivateEntity(ai);
        areas.Step(new(2));
        ai.EntityId = Guid.NewGuid().ToString("N");
        ai.ShipRuntime.Recycle();
        world.PublishEntity(ai);
        areas.Step(new(3));
        Assert.That(entered, Is.EqualTo(2));
        Assert.That(exited, Is.EqualTo(1));
        Assert.That(ai.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(1));
        world.DestroyEntity(ai.EntityId);
        Assert.That(exited, Is.EqualTo(2));
        Assert.That(areas.IsOccupied(1), Is.False);
    }

    [Test]
    public void EntryCallbackCanDespawnItsShipWithoutCorruptingIteration()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        world.Players[1].ControlledShip!.GlobalPosition = Centre;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(world, abilities, [new(1, Centre, 100, "sunExposure")]);
        var entered = 0;
        var exited = 0;
        areas.ShipEntered += (_, ship) => { entered++; world.DestroyEntity(ship.EntityId); };
        areas.ShipExited += (_, _) => exited++;
        Assert.DoesNotThrow(() => areas.Step(new(1)));
        Assert.That(entered, Is.EqualTo(1));
        Assert.That(exited, Is.EqualTo(1));
        Assert.That(areas.IsOccupied(1), Is.False);
        Assert.That(world.Entities, Is.Empty);
    }

    [Test]
    public void ClientWorldDoesNotApplyAreaDamage()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        var ship = world.Players[1].ControlledShip!;
        ship.GlobalPosition = Centre;
        world.AuthoritativeItems = false;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(world, abilities, [new(1, Centre, 100, "sunExposure")]);
        var revision = ship.ShipRuntime.Revision;
        areas.Step(new(1));
        Assert.That(ship.ShipRuntime.Revision, Is.EqualTo(revision));
        Assert.That(ship.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(areas.IsOccupied(1), Is.False);
    }

    [Test]
    [TestCase(5)]
    [TestCase(10)]
    public void StableOccupiedAreasReuseBuffersAtSessionScale(int shipCount)
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        for (var peer = 1; peer <= shipCount; peer++)
        {
            world.ApproveSpawn(peer, new("fighter"));
            var ship = world.Players[peer].ControlledShip!;
            SetHull(ship);
            ship.GlobalPosition = Centre + new Vector2(10000, 0);
            ship.ShipRuntime.SetShieldCurrent(0);
        }
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(world, abilities, [new(1, Centre, 10000, "sunExposure")]);
        for (var tick = 1; tick <= 128; tick++) areas.Step(new(tick));
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var tick = 129; tick <= 384; tick++) areas.Step(new(tick));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started);
        TestContext.Out.WriteLine($"Area simulation: {shipCount} ships, 256 ticks, {allocated} managed bytes, {elapsed.TotalMilliseconds:F3} ms.");
        Assert.That(allocated, Is.Zero);
        Assert.That(areas.IsOccupied(1), Is.True);
    }

    [Test]
    public void CelestialWorldRestorationPreservesSourceAndReconcilesExit()
    {
        using var sourceContext = new TestWorldContext(new DevelopmentLoadout());
        using var targetContext = new TestWorldContext();
        var source = sourceContext.GameWorld;
        var target = targetContext.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var restoredAbilities = new AbilityRuntime(GameplayTestData.Load());
        var universe = UniverseGenerator.GenerateDefault();
        source.InstallUniverse(universe);
        source.ApproveSpawn(1, new("fighter"));
        var ship = source.Players[1].ControlledShip!;
        UniverseBody? sun = null;
        foreach (var body in universe.Bodies)
            if (body.Role == UniverseBodyRole.Sun) { sun = body; break; }
        Assert.That(sun, Is.Not.Null);
        ship.Teleport(sun!.Position, 0, Vector2.Zero);
        ship.AdvanceResources(new(1));
        source.StepCelestialAreas(abilities, new(1));
        Assert.That(ship.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(1));
        var saved = source.CaptureState(1, abilities.CaptureSequence());
        target.RestoreState(saved);
        restoredAbilities.RestoreSequence(saved.AbilitySequence);
        var restored = target.Players[1].ControlledShip!;
        var health = restored.ShipRuntime.Health.Current;
        var shield = restored.ShipRuntime.Shield.Current;
        target.StepCelestialAreas(restoredAbilities, new(1));
        Assert.That(restored.ShipRuntime.Health.Current, Is.EqualTo(health));
        Assert.That(restored.ShipRuntime.Shield.Current, Is.EqualTo(shield));
        var exited = 0;
        target.CelestialExited += (_, _) => exited++;
        restored.Teleport(new(-10000000, -10000000), 0, Vector2.Zero);
        target.StepCelestialAreas(restoredAbilities, new(2));
        Assert.That(restored.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(exited, Is.GreaterThanOrEqualTo(1));
    }

    private static void SetHull(ShipController ship) =>
        ship.GetNode<CollisionPolygon2D>("CollisionPolygon2D").Polygon = [new(-20, -10), new(20, -10), new(20, 10), new(-20, 10)];
}
