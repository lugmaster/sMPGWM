using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System.Diagnostics;
using System.Xml.Linq;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

// Run asynchronously after NUnit returns so the engine can advance real physics frames.
public static class CelestialAreaSimulationTests
{
    private static readonly Vector2 Centre = new(8192, 8192);

    public static async Task<XElement> Run()
    {
        var suite = new XElement("test-suite", new XAttribute("name", nameof(CelestialAreaSimulationTests)));
        var cases = new (string Name, Func<Task> Run)[]
        {
            (nameof(ActivationAndDeferredEventsRespectLogicalState), ActivationAndDeferredEventsRespectLogicalState),
            (nameof(HullContactAndLinearCentreFalloff), HullContactAndLinearCentreFalloff),
            (nameof(OverlappingSourcesRemoveIndependently), OverlappingSourcesRemoveIndependently),
            (nameof(YamlControlsUniformDamage), YamlControlsUniformDamage),
            (nameof(RemoteShipsAiDeathAndDespawn), RemoteShipsAiDeathAndDespawn),
            (nameof(PooledReuseAndRespawnInsideArea), PooledReuseAndRespawnInsideArea),
            (nameof(EntryCallbackCanDespawn), EntryCallbackCanDespawn),
            (nameof(ClientDoesNotApplyDamage), ClientDoesNotApplyDamage),
            (nameof(RemovalAndDisposeCallbacksCanDespawn), RemovalAndDisposeCallbacksCanDespawn),
            (nameof(ResidencyAndAiInterestControlNativeShapes), ResidencyAndAiInterestControlNativeShapes),
            (nameof(RestorationReconcilesThroughPhysics), RestorationReconcilesThroughPhysics),
            ("SteadyStateFiveShips", () => SteadyState(5)),
            ("SteadyStateTenShips", () => SteadyState(10)),
            (nameof(WorldTeardownReleasesNativeAreas), WorldTeardownReleasesNativeAreas)
        };
        var passed = 0;
        foreach (var test in cases)
        {
            var started = Stopwatch.GetTimestamp();
            var result = new XElement("test-case", new XAttribute("name", test.Name),
                new XAttribute("fullname", typeof(CelestialAreaSimulationTests).FullName + "." + test.Name));
            try
            {
                await test.Run();
                result.SetAttributeValue("result", "Passed");
                passed++;
            }
            catch (Exception exception)
            {
                result.SetAttributeValue("result", "Failed");
                result.Add(new XElement("failure", new XElement("message", exception.ToString())));
            }
            result.SetAttributeValue("duration", Stopwatch.GetElapsedTime(started).TotalSeconds);
            suite.Add(result);
            await Frames();
        }
        suite.SetAttributeValue("passed", passed);
        suite.SetAttributeValue("failed", cases.Length - passed);
        suite.SetAttributeValue("result", passed == cases.Length ? "Passed" : "Failed");
        return suite;
    }

    private static async Task ActivationAndDeferredEventsRespectLogicalState()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var ship = Spawn(context.GameWorld);
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(context.GameWorld, abilities, [new(1, Centre, 100, "sunExposure")]);
        var native = Native(context.GameWorld);
        var shape = native.GetChild<CollisionShape2D>(0);
        Assert.That(native.CollisionMask, Is.EqualTo(2));
        Assert.That(native.CollisionLayer, Is.Zero);
        Assert.That(((CircleShape2D)shape.Shape).Radius, Is.EqualTo(100));
        Assert.That(native.GetParent(), Is.SameAs(context.GameWorld));
        await Frames();
        Assert.That(native.Monitoring, Is.False);
        Assert.That(shape.Disabled, Is.True);
        areas.Step(new(1));
        Assert.That(ship.ShipRuntime.ActiveBehaviours, Is.Empty);
        areas.SetActive(1, true);
        areas.SetActive(1, false);
        await Frames();
        Assert.That(areas.IsOccupied(1), Is.False);
        Assert.That(native.Monitoring, Is.False);
        areas.SetActive(1, true);
        await Frames();
        Assert.That(native.Monitoring, Is.True);
        Assert.That(shape.Disabled, Is.False);
        Assert.That(areas.IsOccupied(1), Is.True, "Activation discovers a ship already inside.");
        areas.Step(new(2));
        Assert.That(ship.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(1));
        areas.SetActive(1, false);
        Assert.That(areas.IsOccupied(1), Is.False);
        Assert.That(ship.ShipRuntime.ActiveBehaviours, Is.Empty);
        var health = ship.ShipRuntime.Health.Current;
        areas.Step(new(3));
        Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(health));
        areas.SetActive(1, true);
        areas.Step(new(4));
        Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(health), "Deferred reactivation cannot reuse stale membership.");
        await Frames();
        areas.Step(new(5));
        Assert.That(ship.ShipRuntime.Health.Current, Is.LessThan(health));
        areas.SetActive(1, false);
        await Frames();
        Assert.That(native.Monitoring, Is.False);
        Assert.That(shape.Disabled, Is.True);
    }

    private static async Task HullContactAndLinearCentreFalloff()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var ship = Spawn(context.GameWorld);
        ship.GlobalPosition = Centre + new Vector2(110, 0);
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(context.GameWorld, abilities, [new(1, Centre, 100, "sunExposure")]);
        var entries = 0;
        areas.ShipEntered += (_, _) => entries++;
        areas.SetActive(1, true);
        await Frames();
        Assert.That(areas.IsOccupied(1), Is.True, "Hull contact registers before the centre crosses.");
        var health = ship.ShipRuntime.Health.Current;
        areas.Step(new(1));
        Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(health));
        ship.Teleport(Centre + new Vector2(50, 0), 0, Vector2.Zero);
        await Frames();
        areas.Step(new(2));
        Assert.That(health - ship.ShipRuntime.Health.Current, Is.EqualTo(1.25).Within(1e-8));
        health = ship.ShipRuntime.Health.Current;
        areas.Step(new(2));
        Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(health));
        ship.Teleport(Centre, 0, Vector2.Zero);
        await Frames();
        areas.Step(new(3));
        Assert.That(health - ship.ShipRuntime.Health.Current, Is.EqualTo(2.5).Within(1e-8));
        Assert.That(entries, Is.EqualTo(1));
        ship.Teleport(Centre + new Vector2(200, 0), 0, Vector2.Zero);
        await Frames();
        Assert.That(areas.IsOccupied(1), Is.False);
        Assert.That(ship.ShipRuntime.ActiveBehaviours, Is.Empty);
        ship.Teleport(Centre, 0, Vector2.Zero);
        await Frames();
        Assert.That(entries, Is.EqualTo(2));
    }

    private static async Task OverlappingSourcesRemoveIndependently()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var ship = Spawn(context.GameWorld);
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(context.GameWorld, abilities,
            [new(11, Centre, 100, "sunExposure"), new(29, Centre, 100, "sunExposure")]);
        areas.SetActive(11, true);
        areas.SetActive(29, true);
        await Frames();
        var health = ship.ShipRuntime.Health.Current;
        areas.Step(new(1));
        Assert.That(health - ship.ShipRuntime.Health.Current, Is.EqualTo(5).Within(1e-8));
        Assert.That(ship.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(2));
        areas.SetActive(11, false);
        Assert.That(ship.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(1));
        Assert.That(ship.ShipRuntime.ActiveBehaviours[0].Source, Is.EqualTo(BehaviourSource.Area(29)));
        areas.Step(new(2));
        Assert.That(health - ship.ShipRuntime.Health.Current, Is.EqualTo(7.5).Within(1e-8));
    }

    private static async Task YamlControlsUniformDamage()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var ship = Spawn(context.GameWorld);
        ship.GlobalPosition = Centre + new Vector2(110, 0);
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "behaviour_definitions.yml") return;
            var damage = GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "sunExposure")["ContinuousDamage"]!;
            damage["DamagePerSecond"] = 60;
            damage["DamageSourceId"] = "physical";
            damage["Falloff"] = "Uniform";
        });
        using var abilities = new AbilityRuntime(data);
        using var areas = new AreaEffectSimulation(context.GameWorld, abilities, [new(1, Centre, 100, "sunExposure")]);
        areas.SetActive(1, true);
        await Frames();
        var health = ship.ShipRuntime.Health.Current;
        areas.Step(new(1));
        Assert.That(health - ship.ShipRuntime.Health.Current, Is.EqualTo(1).Within(1e-8));
    }

    private static async Task RemoteShipsAiDeathAndDespawn()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(world, abilities, [new(1, Centre, 100, "sunExposure")]);
        areas.SetActive(1, true);
        await Frames();
        var remote = Spawn(world, 2);
        var ai = world.AgentSpawner.Spawn(new HostileSpawnRequest("alien_fighter", Centre, 0, 2, new AlienFighterLoadout()));
        ConfigureDamage(ai);
        var entered = 0;
        var exited = 0;
        areas.ShipEntered += (_, _) => entered++;
        areas.ShipExited += (_, _) => exited++;
        await Frames();
        areas.Step(new(1));
        Assert.That(entered, Is.EqualTo(2));
        Assert.That(remote.ShipRuntime.Health.Current, Is.EqualTo(997.5).Within(1e-8));
        Assert.That(ai.ShipRuntime.Health.Current, Is.EqualTo(997.5).Within(1e-8));
        world.Despawn(2);
        Assert.That(exited, Is.EqualTo(1));
        ai.ShipRuntime.SetHealthCurrent(1);
        areas.Step(new(2));
        Assert.That(ai.ShipRuntime.IsAlive, Is.False);
        Assert.That(exited, Is.EqualTo(2));
        Assert.That(areas.IsOccupied(1), Is.False);
        await Frames();
        areas.Step(new(3));
        Assert.That(exited, Is.EqualTo(2));
    }

    private static async Task PooledReuseAndRespawnInsideArea()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        var player = Spawn(world);
        var owner = world.Players[1];
        owner.SpawnOrigin = Centre;
        world.AgentSpawner.Request = new HostileSpawnRequest("alien_fighter", Centre, 0, 2, new AlienFighterLoadout());
        world.AgentSpawner.Radius = 0;
        world.AgentSpawner.SpawnInterval = 1;
        world.AgentSpawner.MaximumSpawnAmount = 1;
        world.AgentSpawner.Step(1);
        ShipController? ai = null;
        foreach (var candidate in world.Ships)
            if (candidate.ControllingPlayer == null) { ai = candidate; break; }
        Assert.That(ai, Is.Not.Null);
        ConfigureDamage(ai!);
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(world, abilities, [new(1, Centre, 100, "sunExposure")]);
        areas.SetActive(1, true);
        await Frames();
        areas.Step(new(1));
        var previousId = ai!.EntityId;
        ai.ShipRuntime.SetHealthCurrent(0);
        world.AgentSpawner.Step(1);
        Assert.That(ai.EntityId, Is.Not.EqualTo(previousId));
        Assert.That(world.Entities[ai.EntityId], Is.SameAs(ai));
        ConfigureDamage(ai!);
        player.ShipRuntime.SetHealthCurrent(0);
        areas.Step(new(2));
        Assert.That(world.RequestRespawn(1, player.EntityId, owner.ControlGeneration), Is.True);
        world.StepPlayerRespawns(3, _ => true);
        Assert.That(world.Players[1].ControlledShip, Is.SameAs(player));
        ConfigureDamage(player);
        await Frames();
        areas.Step(new(4));
        Assert.That(ai.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(1));
        Assert.That(player.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(1));
        Assert.That(ai.ShipRuntime.Health.Current, Is.EqualTo(997.5).Within(1e-8));
        Assert.That(player.ShipRuntime.Health.Current, Is.EqualTo(997.5).Within(1e-8));
        world.DestroyEntity(ai.EntityId);
        world.Despawn(1);
        Assert.That(areas.IsOccupied(1), Is.False);
    }

    private static async Task EntryCallbackCanDespawn()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        Spawn(world);
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(world, abilities, [new(1, Centre, 100, "sunExposure")]);
        var entered = 0;
        var exited = 0;
        areas.ShipEntered += (_, ship) => { entered++; world.DestroyEntity(ship.EntityId); };
        areas.ShipExited += (_, _) => exited++;
        areas.SetActive(1, true);
        await Frames();
        Assert.That(entered, Is.EqualTo(1));
        Assert.That(exited, Is.EqualTo(1));
        Assert.That(areas.IsOccupied(1), Is.False);
        Assert.That(world.Entities, Is.Empty);
        areas.Step(new(1));
    }

    private static async Task RemovalAndDisposeCallbacksCanDespawn()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        var first = Spawn(world);
        Spawn(world, 2);
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(world, abilities, [new(1, Centre, 100, "sunExposure")]);
        areas.SetActive(1, true);
        await Frames();
        areas.Step(new(1));
        var removedOther = false;
        void DespawnOther()
        {
            if (removedOther) return;
            removedOther = true;
            world.Despawn(2);
        }
        first.ShipRuntime.Changed += DespawnOther;
        areas.SetActive(1, false);
        first.ShipRuntime.Changed -= DespawnOther;
        Assert.That(removedOther, Is.True);
        Assert.That(areas.IsOccupied(1), Is.False);
        Assert.That(first.ShipRuntime.ActiveBehaviours, Is.Empty);
        areas.SetActive(1, true);
        await Frames();
        areas.Step(new(2));
        areas.ShipExited += (_, _) => world.Despawn(1);
        areas.Dispose();
        Assert.That(world.Entities, Is.Empty);
        Assert.That(areas.IsOccupied(1), Is.False);
    }

    private static async Task ClientDoesNotApplyDamage()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var ship = Spawn(context.GameWorld);
        context.GameWorld.AuthoritativeItems = false;
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(context.GameWorld, abilities, [new(1, Centre, 100, "sunExposure")]);
        areas.SetActive(1, true);
        await Frames();
        var revision = ship.ShipRuntime.Revision;
        areas.Step(new(1));
        Assert.That(ship.ShipRuntime.Revision, Is.EqualTo(revision));
        Assert.That(ship.ShipRuntime.ActiveBehaviours, Is.Empty);
    }

    private static async Task ResidencyAndAiInterestControlNativeShapes()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        var ship = Spawn(world);
        var manifest = UniverseGenerator.GenerateDefault();
        UniverseBody? sun = null;
        foreach (var body in manifest.Bodies)
            if (body.Role == UniverseBodyRole.Sun) { sun = body; break; }
        Assert.That(sun, Is.Not.Null);
        manifest = manifest with { Bodies = [sun! with { Id = 0, Position = Centre, Radius = 60 }], ParallaxFactor = .6f, SpawnBodyId = 0 };
        world.InstallUniverse(manifest);
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        long tick = 0;
        foreach (var state in new[] { CelestialResidency.Active, CelestialResidency.Resident, CelestialResidency.Cached, CelestialResidency.Unloaded })
        {
            var offset = state switch { CelestialResidency.Active => 0, CelestialResidency.Resident => 1, CelestialResidency.Cached => 2, _ => 4 };
            ship.Teleport(Centre + new Vector2(offset * UniverseStreamingConfig.ChunkSize, 0), 0, Vector2.Zero);
            world.StepCelestialAreas(abilities, new(++tick));
            await Frames();
            var native = Native(world);
            var shape = native.GetChild<CollisionShape2D>(0);
            Assert.That(world.Celestials[0].Residency, Is.EqualTo(state));
            Assert.That(native.Monitoring, Is.EqualTo(state == CelestialResidency.Active));
            Assert.That(shape.Disabled, Is.EqualTo(state != CelestialResidency.Active));
            Assert.That(((CircleShape2D)shape.Shape).Radius, Is.EqualTo(100).Within(.0001));
            Assert.That(manifest.Bodies[0].Radius, Is.EqualTo(60), "Gameplay projection must leave visual body radius unchanged.");
            var health = ship.ShipRuntime.Health.Current;
            world.StepCelestialAreas(abilities, new(++tick));
            Assert.That(ship.ShipRuntime.Health.Current < health, Is.EqualTo(state == CelestialResidency.Active));
            if (state != CelestialResidency.Active) Assert.That(ship.ShipRuntime.ActiveBehaviours, Is.Empty);
        }
        var ai = world.AgentSpawner.Spawn(new HostileSpawnRequest("alien_fighter", Centre, 0, 2, new AlienFighterLoadout()));
        ConfigureDamage(ai);
        world.StepCelestialAreas(abilities, new(++tick));
        Assert.That(world.Celestials[0].Residency, Is.EqualTo(CelestialResidency.Active));
        await Frames();
        world.StepCelestialAreas(abilities, new(++tick));
        Assert.That(ai.ShipRuntime.Health.Current, Is.LessThan(1000));
        world.DestroyEntity(ai.EntityId);
        world.StepCelestialAreas(abilities, new(++tick));
        Assert.That(world.Celestials[0].Residency, Is.EqualTo(CelestialResidency.Unloaded));
    }

    private static async Task RestorationReconcilesThroughPhysics()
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
        ship.ShipRuntime.SetShieldCurrent(0);
        UniverseBody? sun = null;
        foreach (var body in universe.Bodies)
            if (body.Role == UniverseBodyRole.Sun) { sun = body; break; }
        Assert.That(sun, Is.Not.Null);
        ship.Teleport(sun!.Position, 0, Vector2.Zero);
        ship.CommitConfiguration(new(1));
        source.StepCelestialAreas(abilities, new(1));
        await Frames();
        ship.AdvanceResources(new(2));
        source.StepCelestialAreas(abilities, new(2));
        Assert.That(ship.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(1));
        var originalBehaviour = ship.ShipRuntime.ActiveBehaviours[0];
        var saved = source.CaptureState(2, abilities.CaptureSequence());
        target.RestoreState(saved);
        restoredAbilities.RestoreSequence(saved.AbilitySequence);
        var restored = target.Players[1].ControlledShip!;
        var health = restored.ShipRuntime.Health.Current;
        target.StepCelestialAreas(restoredAbilities, new(2));
        await Frames();
        target.StepCelestialAreas(restoredAbilities, new(2));
        Assert.That(restored.ShipRuntime.Health.Current, Is.EqualTo(health), "Restore cannot repeat completed damage tick.");
        Assert.That(restored.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(1));
        Assert.That(restored.ShipRuntime.ActiveBehaviours[0].Source, Is.EqualTo(originalBehaviour.Source));
        Assert.That(restored.ShipRuntime.ActiveBehaviours[0].RuntimeId, Is.EqualTo(originalBehaviour.RuntimeId));
        target.StepCelestialAreas(restoredAbilities, new(3));
        Assert.That(restored.ShipRuntime.ActiveBehaviours.Count, Is.EqualTo(1));
        var exits = 0;
        target.CelestialExited += (_, _) => exits++;
        restored.Teleport(new(-10000000, -10000000), 0, Vector2.Zero);
        target.StepCelestialAreas(restoredAbilities, new(4));
        await Frames();
        Assert.That(restored.ShipRuntime.ActiveBehaviours, Is.Empty);
        Assert.That(exits, Is.GreaterThanOrEqualTo(1));
    }

    private static async Task SteadyState(int count)
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        for (var peer = 1; peer <= count; peer++)
        {
            var ship = Spawn(context.GameWorld, peer);
            ship.GlobalPosition = Centre + new Vector2(5000, 0);
        }
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        using var areas = new AreaEffectSimulation(context.GameWorld, abilities, [new(1, Centre, 10000, "sunExposure")]);
        areas.SetActive(1, true);
        await Frames();
        for (var tick = 1; tick <= 128; tick++) areas.Step(new(tick));
        var started = Stopwatch.GetTimestamp();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var tick = 129; tick <= 384; tick++) areas.Step(new(tick));
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        var elapsed = Stopwatch.GetElapsedTime(started);
        LogManager.Info($"Native area: {count} ships, 256 ticks, {allocated} managed bytes, {elapsed.TotalMilliseconds:F3} ms.", channel: "CelestialAreaSimulationTests");
        Assert.That(allocated, Is.Zero);
        Assert.That(areas.IsOccupied(1), Is.True);
        foreach (var ship in context.GameWorld.Ships)
            Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(520).Within(1e-8), "All measured ticks must execute continuous damage.");
    }

    private static async Task WorldTeardownReleasesNativeAreas()
    {
        var context = new TestWorldContext(new DevelopmentLoadout());
        Spawn(context.GameWorld);
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        var areas = new AreaEffectSimulation(context.GameWorld, abilities, [new(1, Centre, 100, "sunExposure")]);
        var native = Native(context.GameWorld);
        areas.SetActive(1, true);
        await Frames();
        areas.Step(new(1));
        areas.Dispose();
        context.Dispose();
        await Frames();
        Assert.That(GodotObject.IsInstanceValid(native), Is.False);
        areas.Dispose();
    }

    private static ShipController Spawn(GameWorld world, int peer = 1)
    {
        world.ApproveSpawn(peer, new("fighter"));
        var ship = world.Players[peer].ControlledShip!;
        ship.GlobalPosition = Centre;
        ship.GetNode<CollisionPolygon2D>("CollisionPolygon2D").Polygon = [new(-20, -10), new(20, -10), new(20, 10), new(-20, 10)];
        ConfigureDamage(ship);
        return ship;
    }

    private static void ConfigureDamage(ShipController ship)
    {
        ship.ShipRuntime.ApplyConfiguration(new ResolvedShipStats(0, 0, 0, 0, 0, 1, 0, 0, 1000, 1000, 120, 0, 100)
            { HealthCapacity = 1000 }, new(false, true, true, true, true, false, 1));
        ship.ShipRuntime.InitializeResources();
        ship.ShipRuntime.SetHealthCurrent(1000);
        ship.ShipRuntime.SetShieldCurrent(0);
    }

    private static NativeCircularArea Native(GameWorld world)
    {
        foreach (var child in world.GetChildren())
            if (child is NativeCircularArea area) return area;
        throw new AssertionException("Expected a native circular area in the ordinary world.");
    }

    private static async Task Frames(int count = 6)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        for (var i = 0; i < count; i++) await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
    }
}
